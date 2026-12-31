using System.Net;
using ExpenseFlow.Application.Abstractions;
using ExpenseFlow.Domain.Entities;
using ExpenseFlow.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace ExpenseFlow.IntegrationTests;

public sealed class ExpenseAccessTests(ApiFixture api) : IntegrationTest(api)
{
    [Fact]
    public async Task Requests_without_a_valid_token_are_rejected()
    {
        var team = await CreateTeamAsync();
        var token = Api.Services.GetRequiredService<IAccessTokenIssuer>().Issue(team.Employee).Value;
        var parts = token.Split('.');
        var otherSignature = (parts[2][0] == 'A' ? 'B' : 'A') + parts[2][1..];
        var tampered = new ApiClient(Api.CreateClient(), $"{parts[0]}.{parts[1]}.{otherSignature}");

        (await Api.AnonymousClient().GetAsync(ExpensesPath)).ExpectProblem(HttpStatusCode.Unauthorized, "unauthenticated");
        (await Api.AnonymousClient().PostAsync(ExpensesPath, ClaimBody())).ExpectProblem(HttpStatusCode.Unauthorized, "unauthenticated");
        (await tampered.GetAsync(ExpensesPath)).ExpectProblem(HttpStatusCode.Unauthorized, "unauthenticated");
    }

    [Fact]
    public async Task Create_ignores_submitter_total_and_status_sent_by_the_client()
    {
        var team = await CreateTeamAsync();

        var response = await Api.ClientFor(team.Employee).PostAsync(ExpensesPath, new
        {
            title = " Conference ",
            currency = "usd",
            submittedByUserId = team.Manager.Id,
            departmentId = Guid.NewGuid(),
            totalAmount = 1m,
            status = "FinanceApproved",
            lineItems = new[]
            {
                new { category = "Travel", description = "Flight", amount = 420.50m, expenseDate = "2025-01-15" },
                new { category = "Meals", description = "Dinner", amount = 30.25m, expenseDate = "2025-01-16" },
            },
        });

        response.Expect(HttpStatusCode.Created);
        Assert.EndsWith($"/api/expenses/{response.Id}", response.Location, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Conference", response.Text("title"));
        Assert.Equal("USD", response.Text("currency"));
        Assert.Equal("Submitted", response.Text("status"));
        Assert.Equal(450.75m, response.Json["totalAmount"]!.GetValue<decimal>());
        Assert.Equal(team.Employee.Id, response.Json["submittedBy"]!["id"]!.GetValue<Guid>());
        Assert.Equal(team.Id, response.Json["department"]!["id"]!.GetValue<Guid>());
        Assert.Matches(@"^EXP-\d{4}-\d{4,}$", response.Text("referenceNumber"));
    }

    [Fact]
    public async Task Create_reports_every_invalid_field()
    {
        var team = await CreateTeamAsync();

        var response = await Api.ClientFor(team.Employee).PostAsync(ExpensesPath, new
        {
            title = "",
            currency = "DOLLAR",
            lineItems = new object[]
            {
                new { category = "Travel", description = "", amount = 1, expenseDate = "2025-01-15" },
                new { category = "Travel", description = "x", amount = -1, expenseDate = "2025-01-15" },
            },
        });

        response.ExpectInvalid("title", "currency", "lineItems[0].description", "lineItems[1].amount");
    }

    [Fact]
    public async Task Lists_and_details_are_limited_to_what_each_role_may_see()
    {
        var team = await CreateTeamAsync();
        var otherTeam = await CreateTeamAsync();
        var own = (await SubmitClaimAsync(team.Employee)).Id;
        var colleague = (await SubmitClaimAsync(team.Manager)).Id;
        var foreign = (await SubmitClaimAsync(otherTeam.Employee)).Id;

        await AssertCanSee(team.Employee, visible: [own], hidden: [colleague, foreign]);
        await AssertCanSee(team.Manager, visible: [own, colleague], hidden: [foreign]);
        await AssertCanSee(await CreateFinanceAdminAsync(), visible: [own, colleague, foreign], hidden: []);

        async Task AssertCanSee(User user, Guid[] visible, Guid[] hidden)
        {
            var client = Api.ClientFor(user);

            // Newest first, so claims made by this test are on the first page even for finance.
            var page = (await client.GetAsync($"{ExpensesPath}?pageSize=100")).Expect(HttpStatusCode.OK);
            var listed = page.Json["items"]!.AsArray().Select(c => c!["id"]!.GetValue<Guid>()).ToHashSet();
            Assert.Superset(visible.ToHashSet(), listed);
            Assert.Empty(listed.Intersect(hidden));

            foreach (var id in visible) (await client.GetAsync($"{ExpensesPath}/{id}")).Expect(HttpStatusCode.OK);
            foreach (var id in hidden)
                (await client.GetAsync($"{ExpensesPath}/{id}")).ExpectProblem(HttpStatusCode.Forbidden, "claim_out_of_scope");
        }
    }

    [Fact]
    public async Task Filtering_by_another_department_does_not_widen_access()
    {
        var team = await CreateTeamAsync();
        var otherTeam = await CreateTeamAsync();
        await SubmitClaimAsync(otherTeam.Employee);

        var response = await Api.ClientFor(team.Manager).GetAsync($"{ExpensesPath}?departmentId={otherTeam.Id}");

        Assert.Empty(response.Expect(HttpStatusCode.OK).Json["items"]!.AsArray());
    }

    [Fact]
    public async Task Unknown_claim_is_not_found()
    {
        var team = await CreateTeamAsync();

        (await Api.ClientFor(team.Employee).GetAsync($"{ExpensesPath}/{Guid.NewGuid()}"))
            .ExpectProblem(HttpStatusCode.NotFound, "expense_claim_not_found");
    }

    [Fact]
    public async Task Approving_needs_the_right_role_department_and_distance()
    {
        var team = await CreateTeamAsync();
        var otherTeam = await CreateTeamAsync();
        var claim = await SubmitClaimAsync(team.Employee);
        var managersClaim = await SubmitClaimAsync(team.Manager);

        await AssertForbidden(team.Employee, claim, "insufficient_role");
        await AssertForbidden(await CreateFinanceAdminAsync(), claim, "insufficient_role");
        await AssertForbidden(otherTeam.Manager, claim, "action_not_allowed");
        await AssertForbidden(team.Manager, managersClaim, "action_not_allowed");

        async Task AssertForbidden(User user, ApiResponse target, string code)
        {
            (await Api.ClientFor(user).PostAsync($"{ExpensesPath}/{target.Id}/manager-approve", Decision(target.RowVersion)))
                .ExpectProblem(HttpStatusCode.Forbidden, code);
            Assert.Single(await OutboxOfAsync(target.Id));
        }
    }

    [Fact]
    public async Task Finance_admin_cannot_approve_their_own_claim()
    {
        var finance = await CreateFinanceAdminAsync();
        var claim = await SubmitClaimAsync(finance);

        (await Api.ClientFor(finance).PostAsync($"{ExpensesPath}/{claim.Id}/finance-approve", Decision(claim.RowVersion)))
            .ExpectProblem(HttpStatusCode.Forbidden, "action_not_allowed");
    }
}
