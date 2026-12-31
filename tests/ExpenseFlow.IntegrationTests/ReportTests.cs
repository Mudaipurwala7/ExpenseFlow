using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using ExpenseFlow.Domain.Enums;
using ExpenseFlow.IntegrationTests.Infrastructure;

namespace ExpenseFlow.IntegrationTests;

public sealed class ReportTests(ApiFixture api) : IntegrationTest(api)
{
    private const string Spend = "/api/reports/department-spend";
    private const string Aging = "/api/reports/aging-queue";

    private static readonly DateTime March = new(2025, 3, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task Spend_keeps_currencies_apart_and_respects_month_boundaries()
    {
        var team = await CreateTeamAsync(budget: 25_000m);
        var lastInstant = March.AddMonths(1).AddTicks(-1);
        await InsertClaimAsync(team, March, 5000m, "USD", ExpenseStatus.FinanceApproved);
        await InsertClaimAsync(team, lastInstant, 1250.50m, "USD", ExpenseStatus.FinanceApproved);
        await InsertClaimAsync(team, March.AddTicks(-1), 9999m, "USD", ExpenseStatus.FinanceApproved);
        await InsertClaimAsync(team, March.AddMonths(1), 8888m, "USD", ExpenseStatus.FinanceApproved);
        await InsertClaimAsync(team, March.AddDays(9), 100m, "USD", ExpenseStatus.Submitted);
        await InsertClaimAsync(team, March.AddDays(9), 200m, "USD", ExpenseStatus.ManagerApproved);
        await InsertClaimAsync(team, March.AddDays(9), 50m, "USD", ExpenseStatus.Rejected);
        await InsertClaimAsync(team, March.AddDays(9), 700m, "EUR", ExpenseStatus.FinanceApproved);

        var rows = await SpendRowsAsync($"departmentId={team.Id}");

        Assert.Equal(
            [
                "USD approved 6250.50 (2) pending 300.00 (2) rejected 50.00 (1) left 18749.50 used 25.00",
                "EUR approved 700.00 (1) pending 0.00 (0) rejected 0.00 (0) left - used -",
            ],
            rows);
        Assert.Equal([rows[1]], await SpendRowsAsync($"departmentId={team.Id}&currency=eur"));
    }

    [Fact]
    public async Task Spend_includes_departments_without_claims()
    {
        var idle = await CreateTeamAsync(budget: 500m, budgetCurrency: "EUR");
        var noBudget = await CreateTeamAsync(budget: 0m);

        Assert.Equal(
            ["EUR approved 0.00 (0) pending 0.00 (0) rejected 0.00 (0) left 500.00 used 0.00"],
            await SpendRowsAsync($"departmentId={idle.Id}"));
        Assert.Equal(
            ["USD approved 0.00 (0) pending 0.00 (0) rejected 0.00 (0) left 0.00 used -"],
            await SpendRowsAsync($"departmentId={noBudget.Id}"));
    }

    [Fact]
    public async Task Aging_queue_has_exact_buckets_positions_and_totals()
    {
        var team = await CreateTeamAsync();
        var finance = Api.ClientFor(await CreateFinanceAdminAsync());
        var now = Clock.Freeze();
        int[] ages = [86_399, 604_800, 259_199, 86_400, 604_799, 259_200];
        foreach (var seconds in ages) await InsertClaimAsync(team, now.AddSeconds(-seconds), 10m);
        await InsertClaimAsync(team, now.AddHours(-1), 7m, "EUR", ExpenseStatus.ManagerApproved);
        await InsertClaimAsync(team, now.AddDays(-9), 10m, "USD", ExpenseStatus.Rejected);

        var report = (await finance.GetAsync($"{Aging}?departmentId={team.Id}")).Expect(HttpStatusCode.OK).Json;

        Assert.Equal(7, report["totalCount"]!.GetValue<int>());
        Assert.Equal(
            [
                "1 7d+ 168h 7d total 60 USD",
                "2 3-7d 167h 6d total 60 USD",
                "3 3-7d 72h 3d total 60 USD",
                "4 1-3d 71h 2d total 60 USD",
                "5 1-3d 24h 1d total 60 USD",
                "6 0-24h 23h 0d total 60 USD",
                "7 0-24h 1h 0d total 7 EUR",
            ],
            report["claims"]!.AsArray().Select(c =>
                $"{c!["departmentQueuePosition"]} {c["agingBucket"]} {c["ageHours"]}h {c["ageDays"]}d " +
                $"total {c["departmentCurrencyTotal"]!.GetValue<decimal>():0.##} {c["currency"]}"));

        var approved = await finance.GetAsync($"{Aging}?departmentId={team.Id}&status=ManagerApproved");
        Assert.Equal("ManagerApproved", Assert.Single(approved.Json["claims"]!.AsArray())!["status"]!.GetValue<string>());
    }

    [Fact]
    public async Task Queue_positions_are_counted_per_department()
    {
        var first = await CreateTeamAsync();
        var second = await CreateTeamAsync();
        var finance = Api.ClientFor(await CreateFinanceAdminAsync());
        await InsertClaimAsync(first, Clock.UtcNow.AddDays(-20));
        await InsertClaimAsync(second, Clock.UtcNow.AddDays(-19));

        var claims = (await finance.GetAsync(Aging)).Expect(HttpStatusCode.OK).Json["claims"]!.AsArray();

        foreach (var team in new[] { first, second })
        {
            var row = Assert.Single(claims, c => c!["departmentId"]!.GetValue<Guid>() == team.Id)!;
            Assert.Equal(1, row["departmentQueuePosition"]!.GetValue<int>());
        }
    }

    [Theory]
    [InlineData(Spend + "?year=2025&month=3", "departments")]
    [InlineData(Aging + "?", "claims")]
    public async Task Reports_are_limited_by_role_and_department(string path, string rowsProperty)
    {
        var team = await CreateTeamAsync();
        var otherTeam = await CreateTeamAsync();
        await InsertClaimAsync(team, March);
        await InsertClaimAsync(otherTeam, March);
        var manager = Api.ClientFor(team.Manager);
        var finance = Api.ClientFor(await CreateFinanceAdminAsync());

        (await Api.AnonymousClient().GetAsync(path)).ExpectProblem(HttpStatusCode.Unauthorized, "unauthenticated");
        (await Api.ClientFor(team.Employee).GetAsync(path)).ExpectProblem(HttpStatusCode.Forbidden, "insufficient_role");
        (await manager.GetAsync($"{path}&departmentId={otherTeam.Id}")).ExpectProblem(HttpStatusCode.Forbidden, "department_out_of_scope");

        Assert.Equal([team.Id], await DepartmentsAsync(manager, path));
        Assert.Equal([team.Id], await DepartmentsAsync(manager, $"{path}&departmentId={team.Id}"));
        Assert.Equal([otherTeam.Id], await DepartmentsAsync(finance, $"{path}&departmentId={otherTeam.Id}"));
        Assert.Superset(new HashSet<Guid> { team.Id, otherTeam.Id }, await DepartmentsAsync(finance, path));

        async Task<HashSet<Guid>> DepartmentsAsync(ApiClient client, string url) =>
            (await client.GetAsync(url)).Expect(HttpStatusCode.OK).Json[rowsProperty]!.AsArray()
                .Select(r => r!["departmentId"]!.GetValue<Guid>()).ToHashSet();
    }

    [Theory]
    [InlineData(Spend, "year,month")]
    [InlineData(Spend + "?year=1999&month=13&currency=US1", "year,month,currency")]
    [InlineData(Spend + "?year=abc&month=3", "year")]
    [InlineData(Spend + "?year=2025&month=3&departmentId=nope", "departmentId")]
    [InlineData(Aging + "?status=Rejected", "status")]
    [InlineData(Aging + "?status=Bogus", "status")]
    public async Task Invalid_parameters_are_reported_by_name(string path, string fields)
    {
        var finance = Api.ClientFor(await CreateFinanceAdminAsync());

        (await finance.GetAsync(path)).ExpectInvalid(fields.Split(','));
    }

    private async Task<string[]> SpendRowsAsync(string filter)
    {
        var client = Api.ClientFor(await CreateFinanceAdminAsync());
        var response = (await client.GetAsync($"{Spend}?year=2025&month=3&{filter}")).Expect(HttpStatusCode.OK);

        return response.Json["departments"]!.AsArray().Select(row => Describe(row!)).ToArray();
    }

    private static string Describe(JsonNode row)
    {
        return $"{row["currency"]} approved {Money("approvedSpend")} ({row["approvedCount"]}) " +
            $"pending {Money("pendingSpend")} ({row["pendingCount"]}) " +
            $"rejected {Money("rejectedSpend")} ({row["rejectedCount"]}) " +
            $"left {Money("remainingBudget")} used {Money("budgetUtilizationPct")}";

        // Invariant, so the tests also pass on machines that write decimals with a comma.
        string Money(string name) => row[name]?.GetValue<decimal>().ToString("0.00", CultureInfo.InvariantCulture) ?? "-";
    }
}
