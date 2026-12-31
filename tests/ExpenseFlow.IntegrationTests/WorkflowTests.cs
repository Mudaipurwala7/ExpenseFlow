using System.Net;
using ExpenseFlow.Domain.Enums;
using ExpenseFlow.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace ExpenseFlow.IntegrationTests;

public sealed class WorkflowTests(ApiFixture api) : IntegrationTest(api)
{
    [Fact]
    public async Task Claim_goes_from_submitted_to_finance_approved_with_a_full_audit_trail()
    {
        var team = await CreateTeamAsync();
        var finance = await CreateFinanceAdminAsync();
        var submitted = await SubmitClaimAsync(team.Employee);

        var managerApproved = (await Api.ClientFor(team.Manager)
            .PostAsync($"{ExpensesPath}/{submitted.Id}/manager-approve", Decision(submitted.RowVersion, "Fine"))).Expect(HttpStatusCode.OK);
        var financeApproved = (await Api.ClientFor(finance)
            .PostAsync($"{ExpensesPath}/{submitted.Id}/finance-approve", Decision(managerApproved.RowVersion))).Expect(HttpStatusCode.OK);

        Assert.Equal("ManagerApproved", managerApproved.Text("status"));
        Assert.Equal("FinanceApproved", financeApproved.Text("status"));
        Assert.Equal(3, new[] { submitted, managerApproved, financeApproved }.Select(r => r.RowVersion).Distinct().Count());
        Assert.Equal(
            [
                $"Draft>Submitted {team.Employee.Id} Claim submitted.",
                $"Submitted>ManagerApproved {team.Manager.Id} Fine",
                $"ManagerApproved>FinanceApproved {finance.Id} ",
            ],
            financeApproved.Json["auditTrail"]!.AsArray().Select(a =>
                $"{a!["fromStatus"]}>{a["toStatus"]} {a["actorUserId"]} {a["comment"]}"));
    }

    [Fact]
    public async Task Stale_row_version_conflicts_and_changes_nothing()
    {
        var team = await CreateTeamAsync();
        var claim = await SubmitClaimAsync(team.Employee);

        // Changes the row version but not the status, so only the concurrency check can object.
        await ExecuteSqlAsync($"UPDATE ExpenseClaims SET Title = N'Edited' WHERE Id = {claim.Id}");

        (await Api.ClientFor(team.Manager).PostAsync($"{ExpensesPath}/{claim.Id}/manager-approve", Decision(claim.RowVersion)))
            .ExpectProblem(HttpStatusCode.Conflict, "concurrency_conflict");

        await AssertUntouchedAsync(claim.Id);
    }

    [Fact]
    public async Task Parallel_approvals_have_exactly_one_winner()
    {
        var team = await CreateTeamAsync();
        var claim = await SubmitClaimAsync(team.Employee);

        var responses = await Task.WhenAll(new[] { team.Manager, team.SecondManager, team.Manager, team.SecondManager }
            .Select(m => Api.ClientFor(m).PostAsync($"{ExpensesPath}/{claim.Id}/manager-approve", Decision(claim.RowVersion))));

        Assert.Single(responses, r => r.Status == HttpStatusCode.OK);
        Assert.Equal(3, responses.Count(r => r.Status == HttpStatusCode.Conflict));
        Assert.Equal(2, (await OutboxOfAsync(claim.Id)).Count);
    }

    [Fact]
    public async Task Skipping_a_step_is_an_invalid_transition()
    {
        var team = await CreateTeamAsync();
        var claim = await SubmitClaimAsync(team.Employee);

        (await Api.ClientFor(await CreateFinanceAdminAsync())
            .PostAsync($"{ExpensesPath}/{claim.Id}/finance-approve", Decision(claim.RowVersion)))
            .ExpectProblem(HttpStatusCode.Conflict, "invalid_state_transition");

        await AssertUntouchedAsync(claim.Id);
    }

    [Fact]
    public async Task Rejecting_needs_a_comment_and_is_final()
    {
        var team = await CreateTeamAsync();
        var claim = await SubmitClaimAsync(team.Employee);
        var manager = Api.ClientFor(team.Manager);

        (await manager.PostAsync($"{ExpensesPath}/{claim.Id}/reject", Decision(claim.RowVersion, "  "))).ExpectInvalid("comment");
        await AssertUntouchedAsync(claim.Id);

        var rejected = (await manager.PostAsync($"{ExpensesPath}/{claim.Id}/reject", Decision(claim.RowVersion, "No receipt")))
            .Expect(HttpStatusCode.OK);
        Assert.Equal("Rejected", rejected.Text("status"));

        (await manager.PostAsync($"{ExpensesPath}/{claim.Id}/manager-approve", Decision(rejected.RowVersion)))
            .ExpectProblem(HttpStatusCode.Conflict, "invalid_state_transition");
    }

    private async Task AssertUntouchedAsync(Guid claimId)
    {
        var claim = await Api.QueryAsync(db =>
            db.ExpenseClaims.AsNoTracking().Include(c => c.AuditLogs).SingleAsync(c => c.Id == claimId, Ct));
        Assert.Equal(ExpenseStatus.Submitted, claim.Status);
        Assert.Single(claim.AuditLogs);
        Assert.Single(await OutboxOfAsync(claimId));
    }
}
