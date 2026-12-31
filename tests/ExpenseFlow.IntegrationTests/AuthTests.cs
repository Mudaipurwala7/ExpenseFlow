using System.Net;
using ExpenseFlow.Infrastructure.Persistence;
using ExpenseFlow.Infrastructure.Seeding;
using ExpenseFlow.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;

namespace ExpenseFlow.IntegrationTests;

public sealed class AuthTests(ApiFixture api) : IntegrationTest(api)
{
    private const string Employee = "emma.employee@expenseflow.local";
    private const string Manager = "marcus.manager@expenseflow.local";

    private Task<ApiResponse> LoginAsync(string email, string password = DevDataSeeder.DevPassword) =>
        Api.AnonymousClient().PostAsync("/api/auth/login", new { email, password });

    private Task<ApiResponse> RefreshAsync(string refreshToken) =>
        Api.AnonymousClient().PostAsync("/api/auth/refresh", new { refreshToken });

    private async Task<string> StartSessionAsync(string email = Employee) =>
        (await LoginAsync(email)).Expect(HttpStatusCode.OK).Text("refreshToken");

    [Fact]
    public async Task Login_returns_a_working_token_with_the_expected_claims()
    {
        var response = (await LoginAsync("  EMMA.Employee@expenseflow.local ")).Expect(HttpStatusCode.OK);

        Assert.Equal("Bearer", response.Text("tokenType"));
        Assert.Equal(900, response.Json["expiresInSeconds"]!.GetValue<int>());

        var token = new JsonWebToken(response.Text("accessToken"));
        Assert.Equal(DevDataSeeder.EmployeeId.ToString(), token.Subject);
        Assert.Equal(Employee, token.GetClaim("email").Value);
        Assert.Equal("Employee", token.GetClaim("role").Value);
        Assert.Equal(DevDataSeeder.EngineeringId.ToString(), token.GetClaim("department_id").Value);

        var client = new ApiClient(Api.CreateClient(), response.Text("accessToken"));
        (await client.GetAsync(ExpensesPath)).Expect(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Wrong_password_and_unknown_email_look_the_same()
    {
        var wrongPassword = (await LoginAsync(Employee, "wrong")).ExpectProblem(HttpStatusCode.Unauthorized, "invalid_credentials");
        var unknownEmail = (await LoginAsync("nobody@expenseflow.local")).ExpectProblem(HttpStatusCode.Unauthorized, "invalid_credentials");

        // Only the trace id may differ.
        wrongPassword.Json.AsObject().Remove("traceId");
        unknownEmail.Json.AsObject().Remove("traceId");
        Assert.Equal(wrongPassword.Json.ToJsonString(), unknownEmail.Json.ToJsonString());
    }

    [Fact]
    public async Task Login_requires_email_and_password() =>
        (await Api.AnonymousClient().PostAsync("/api/auth/login", new { })).ExpectInvalid("email", "password");

    [Fact]
    public async Task Refresh_replaces_the_token_and_stores_only_its_hash()
    {
        var first = await StartSessionAsync();

        var second = (await RefreshAsync(first)).Expect(HttpStatusCode.OK).Text("refreshToken");
        var third = (await RefreshAsync(second)).Expect(HttpStatusCode.OK).Text("refreshToken");

        Assert.Equal(3, new[] { first, second, third }.Distinct().Count());
        Assert.False(await Api.QueryAsync(db => db.RefreshTokens.AnyAsync(t => t.TokenHash == third, Ct)));
    }

    [Fact]
    public async Task Reusing_a_token_ends_the_whole_session_but_no_other()
    {
        var otherSession = await StartSessionAsync();
        var first = await StartSessionAsync();
        var second = (await RefreshAsync(first)).Expect(HttpStatusCode.OK).Text("refreshToken");

        (await RefreshAsync(first)).ExpectProblem(HttpStatusCode.Unauthorized, "invalid_refresh_token");

        (await RefreshAsync(second)).ExpectProblem(HttpStatusCode.Unauthorized, "invalid_refresh_token");
        (await RefreshAsync(otherSession)).Expect(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Parallel_refreshes_have_at_most_one_winner_and_leave_no_active_token()
    {
        var token = await StartSessionAsync();
        var family = await Api.QueryAsync(db =>
            db.RefreshTokens.OrderByDescending(t => t.CreatedAtUtc).Select(t => t.TokenFamilyId).FirstAsync(Ct));

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => RefreshAsync(token)));

        Assert.True(responses.Count(r => r.Status == HttpStatusCode.OK) <= 1);
        Assert.All(responses, r => Assert.True(r.Status is HttpStatusCode.OK or HttpStatusCode.Unauthorized, r.Body));
        Assert.Equal(0, await Api.QueryAsync(db =>
            db.RefreshTokens.CountAsync(t => t.TokenFamilyId == family && t.RevokedAtUtc == null, Ct)));
    }

    [Fact]
    public async Task Expired_refresh_token_is_rejected()
    {
        var token = await StartSessionAsync();

        Clock.Advance(TimeSpan.FromDays(7));

        (await RefreshAsync(token)).ExpectProblem(HttpStatusCode.Unauthorized, "invalid_refresh_token");
    }

    [Fact]
    public async Task Logout_ends_only_the_given_session_of_the_caller()
    {
        var login = (await LoginAsync(Employee)).Expect(HttpStatusCode.OK);
        var client = new ApiClient(Api.CreateClient(), login.Text("accessToken"));
        var otherDevice = await StartSessionAsync();
        var otherUser = await StartSessionAsync(Manager);

        foreach (var token in new[] { login.Text("refreshToken"), otherUser, "unknown" })
        {
            (await client.PostAsync("/api/auth/logout", new { refreshToken = token })).Expect(HttpStatusCode.NoContent);
        }

        (await RefreshAsync(login.Text("refreshToken"))).ExpectProblem(HttpStatusCode.Unauthorized);
        (await RefreshAsync(otherDevice)).Expect(HttpStatusCode.OK);
        (await RefreshAsync(otherUser)).Expect(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Logout_requires_a_token() =>
        (await Api.AnonymousClient().PostAsync("/api/auth/logout", new { refreshToken = "x" }))
            .ExpectProblem(HttpStatusCode.Unauthorized, "unauthenticated");
}
