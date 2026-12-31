using System.Net;
using System.Text.RegularExpressions;
using ExpenseFlow.Application.Idempotency;
using ExpenseFlow.Domain.Entities;
using ExpenseFlow.Infrastructure.Idempotency;
using ExpenseFlow.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace ExpenseFlow.IntegrationTests;

public sealed partial class IdempotencyTests(ApiFixture api) : IntegrationTest(api)
{
    private Task<ApiResponse> PostAsync(User user, object body, params string[] keys) =>
        Api.ClientFor(user).PostAsync(ExpensesPath, body, keys);

    private Task<int> CountRecordsAsync(string key) =>
        Api.QueryAsync(db => db.IdempotencyRecords.CountAsync(r => r.IdempotencyKey == key, Ct));

    [Fact]
    public async Task Replay_returns_the_original_response_even_after_approval()
    {
        var team = await CreateTeamAsync();
        var key = Unique("replay");

        var first = (await PostAsync(team.Employee, ClaimBody(), key)).Expect(HttpStatusCode.Created);
        (await Api.ClientFor(team.Manager).PostAsync($"{ExpensesPath}/{first.Id}/manager-approve", Decision(first.RowVersion)))
            .Expect(HttpStatusCode.OK);
        var replay = (await PostAsync(team.Employee, ClaimBody(), key)).Expect(HttpStatusCode.Created);

        Assert.Null(first.Replayed);
        Assert.Equal("true", replay.Replayed);
        Assert.Equal(first with { Replayed = "true" }, replay with { }, ResponseComparer);
        Assert.Equal(1, await CountClaimsAsync(team.Employee));
    }

    [Fact]
    public async Task Keyed_and_unkeyed_responses_have_the_same_json()
    {
        var team = await CreateTeamAsync();
        const string title = "Café – déjeuner <b>&\"quoted\"";

        var unkeyed = await PostAsync(team.Employee, ClaimBody(title));
        var keyed = await PostAsync(team.Employee, ClaimBody(title), Unique("json"));

        Assert.Contains("Café – déjeuner", keyed.Body);
        Assert.Equal(unkeyed.ContentType, keyed.ContentType);
        Assert.Equal(GeneratedValues().Replace(unkeyed.Body, "#"), GeneratedValues().Replace(keyed.Body, "#"));
    }

    [Fact]
    public async Task Equivalent_json_is_a_replay()
    {
        var team = await CreateTeamAsync();
        var key = Unique("canonical");
        var first = await PostAsync(team.Employee, ClaimBody("Train", 100.5m, "USD"), key);

        var replay = await PostAsync(team.Employee, """
            { "lineItems": [ { "expenseDate": "2025-01-15", "amount": 100.50, "description": " Ticket ", "category": "Travel" } ],
              "totalAmount": 9, "currency": "usd", "title": "Train " }
            """, key);

        Assert.Equal("true", replay.Expect(HttpStatusCode.Created).Replayed);
        Assert.Equal(first.Body, replay.Body);
    }

    [Fact]
    public async Task Different_content_under_the_same_key_is_refused()
    {
        var team = await CreateTeamAsync();
        var key = Unique("mismatch");
        (await PostAsync(team.Employee, ClaimBody(amount: 100m), key)).Expect(HttpStatusCode.Created);

        (await PostAsync(team.Employee, ClaimBody(amount: 100.01m), key))
            .ExpectProblem(HttpStatusCode.UnprocessableEntity, "idempotency_key_payload_mismatch");

        Assert.Equal(1, await CountClaimsAsync(team.Employee));
    }

    [Fact]
    public async Task Keys_are_private_to_each_user_and_case_sensitive()
    {
        var team = await CreateTeamAsync();
        var key = Unique("case");

        ApiResponse[] responses =
        [
            await PostAsync(team.Employee, ClaimBody(), key),
            await PostAsync(team.Employee, ClaimBody(), key.ToUpperInvariant()),
            await PostAsync(team.Manager, ClaimBody(), key),
        ];

        Assert.All(responses, r => Assert.Null(r.Expect(HttpStatusCode.Created).Replayed));
        Assert.Equal(3, responses.Select(r => r.Id).Distinct().Count());
    }

    [Fact]
    public async Task Malformed_keys_are_rejected()
    {
        var client = Api.ClientFor((await CreateTeamAsync()).Employee);

        // The in-memory test server drops empty headers, so that case is checked on the parser.
        Assert.False(IdempotencyKey.Parse([""]).IsSuccess);
        (await client.PostAsync(ExpensesPath, ClaimBody(), "   ")).ExpectInvalid("Idempotency-Key");
        (await client.PostAsync(ExpensesPath, ClaimBody(), new string('a', 129))).ExpectInvalid("Idempotency-Key");
        (await client.PostAsync(ExpensesPath, ClaimBody(), "one", "two")).ExpectInvalid("Idempotency-Key");
        (await client.PostAsync(ExpensesPath, ClaimBody(), new string('a', 128))).Expect(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Invalid_body_does_not_use_up_the_key()
    {
        var team = await CreateTeamAsync();
        var key = Unique("invalid");

        (await PostAsync(team.Employee, ClaimBody(title: ""), key)).ExpectInvalid("title");
        Assert.Equal(0, await CountRecordsAsync(key));

        Assert.Null((await PostAsync(team.Employee, ClaimBody(), key)).Expect(HttpStatusCode.Created).Replayed);
    }

    [Fact]
    public async Task Parallel_requests_create_exactly_one_claim()
    {
        var team = await CreateTeamAsync();
        var key = Unique("parallel");

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => PostAsync(team.Employee, ClaimBody(), key)));

        Assert.Single(responses, r => r.Status == HttpStatusCode.Created && r.Replayed is null);
        Assert.All(responses.Where(r => r.Status != HttpStatusCode.Created),
            r => r.ExpectProblem(HttpStatusCode.Conflict, "idempotency_in_progress"));
        Assert.Equal(1, await CountClaimsAsync(team.Employee));
        Assert.Equal(1, await CountOutboxAsync(team));
    }

    [Fact]
    public async Task Abandoned_key_is_blocked_until_its_lease_ends()
    {
        var team = await CreateTeamAsync();
        var client = Api.ClientFor(team.Employee);
        var key = Unique("abandoned");
        var now = Clock.Freeze();

        // What a server that died in the middle of a request leaves behind.
        await SaveAsync(db => db.Add(new IdempotencyRecord
        {
            Id = Guid.CreateVersion7(),
            UserId = team.Employee.Id,
            RouteKey = "POST /api/expenses",
            IdempotencyKey = key,
            RequestHash = new string('0', 64),
            Status = IdempotencyStatus.InProgress,
            CreatedAtUtc = now,
            ExpiresAtUtc = now.AddMinutes(2),
        }));

        (await client.PostAsync(ExpensesPath, ClaimBody(), key)).ExpectProblem(HttpStatusCode.Conflict, "idempotency_in_progress");
        Clock.Advance(TimeSpan.FromMinutes(2));
        (await client.PostAsync(ExpensesPath, ClaimBody(), key)).Expect(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Replay_ends_after_24_hours()
    {
        var team = await CreateTeamAsync();
        var client = Api.ClientFor(team.Employee);
        var key = Unique("expiry");
        Clock.Freeze();
        var first = await client.PostAsync(ExpensesPath, ClaimBody(), key);

        Clock.Advance(TimeSpan.FromHours(24) - TimeSpan.FromSeconds(1));
        Assert.Equal("true", (await client.PostAsync(ExpensesPath, ClaimBody(), key)).Replayed);

        Clock.Advance(TimeSpan.FromSeconds(1));
        var later = (await client.PostAsync(ExpensesPath, ClaimBody(), key)).Expect(HttpStatusCode.Created);
        Assert.Null(later.Replayed);
        Assert.NotEqual(first.Id, later.Id);
    }

    private static readonly IEqualityComparer<ApiResponse> ResponseComparer = EqualityComparer<ApiResponse>.Create(
        (a, b) => (a!.Status, a.ContentType, a.Location, a.Replayed, a.Body) == (b!.Status, b.ContentType, b.Location, b.Replayed, b.Body));

    [GeneratedRegex("""[0-9a-f]{8}-[0-9a-f-]{27}|EXP-\d+-\d+|"rowVersion":"[^"]+"|\d{4}-\d\d-\d\dT[^"]+""")]
    private static partial Regex GeneratedValues();
}
