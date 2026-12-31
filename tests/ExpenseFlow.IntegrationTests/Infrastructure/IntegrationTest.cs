using System.Net;
using ExpenseFlow.Domain.Entities;
using ExpenseFlow.Domain.Enums;
using ExpenseFlow.Infrastructure.Outbox;
using ExpenseFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ExpenseFlow.IntegrationTests.Infrastructure;

/// <summary>A department of its own for one test, with an employee and two managers.</summary>
public sealed record Team(Department Department, User Employee, User Manager, User SecondManager)
{
    public Guid Id => Department.Id;
}

/// <summary>Base class: shared data builders, and a clean clock and dispatcher for every test.</summary>
public abstract class IntegrationTest(ApiFixture api) : IAsyncLifetime
{
    protected const string ExpensesPath = "/api/expenses";

    protected ApiFixture Api { get; } = api;
    protected TestClock Clock => Api.Clock;
    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    public virtual ValueTask InitializeAsync()
    {
        Clock.Reset();
        Api.Dispatcher.Reset();
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        Clock.Reset();
        GC.SuppressFinalize(this);
        return ValueTask.CompletedTask;
    }

    protected static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}";

    protected async Task<Team> CreateTeamAsync(decimal budget = 10_000m, string budgetCurrency = "USD")
    {
        var code = Guid.NewGuid().ToString("N")[..12];
        var department = new Department(Guid.CreateVersion7(), $"Team {code}", code, budget, budgetCurrency);
        var team = new Team(
            department,
            NewUser("employee", UserRole.Employee, department.Id),
            NewUser("manager", UserRole.Manager, department.Id),
            NewUser("manager2", UserRole.Manager, department.Id));

        await SaveAsync(db => db.AddRange(department, team.Employee, team.Manager, team.SecondManager));
        return team;
    }

    protected async Task<User> CreateFinanceAdminAsync()
    {
        var department = new Department(Guid.CreateVersion7(), "Finance", Guid.NewGuid().ToString("N")[..12], 0m);
        var user = NewUser("finance", UserRole.FinanceAdmin, department.Id);
        await SaveAsync(db => db.AddRange(department, user));
        return user;
    }

    private static User NewUser(string name, UserRole role, Guid departmentId) =>
        new(Guid.CreateVersion7(), name, $"{Unique(name)}@tests.local", role, departmentId);

    protected static object ClaimBody(string title = "Train", decimal amount = 100.50m, string currency = "USD") => new
    {
        title,
        currency,
        lineItems = new[] { new { category = "Travel", description = "Ticket", amount, expenseDate = "2025-01-15" } },
    };

    protected async Task<ApiResponse> SubmitClaimAsync(User submitter, string title = "Train") =>
        (await Api.ClientFor(submitter).PostAsync(ExpensesPath, ClaimBody(title))).Expect(HttpStatusCode.Created);

    protected static object Decision(string rowVersion, string? comment = null) => new { rowVersion, comment };

    /// <summary>Stores a claim directly, for tests that need a certain age or status. Writes no outbox row.</summary>
    protected async Task<Guid> InsertClaimAsync(
        Team team,
        DateTime createdAtUtc,
        decimal amount = 10m,
        string currency = "USD",
        ExpenseStatus status = ExpenseStatus.Submitted)
    {
        var claim = ExpenseClaim.Submit(
            Guid.NewGuid().ToString("N")[..20], team.Employee.Id, team.Id, "Inserted", currency,
            [new NewLineItem(ExpenseCategory.Other, "Item", amount, DateOnly.FromDateTime(createdAtUtc))], createdAtUtc);

        var manager = new Actor(team.Manager.Id, UserRole.Manager, team.Id);
        var finance = new Actor(team.SecondManager.Id, UserRole.FinanceAdmin, team.Id);
        if (status is ExpenseStatus.ManagerApproved or ExpenseStatus.FinanceApproved) claim.ManagerApprove(manager, null, createdAtUtc);
        if (status is ExpenseStatus.FinanceApproved) claim.FinanceApprove(finance, null, createdAtUtc);
        if (status is ExpenseStatus.Rejected) claim.Reject(manager, "No", createdAtUtc);
        claim.ClearDomainEvents();

        await SaveAsync(db => db.Add(claim));
        return claim.Id;
    }

    protected Task SaveAsync(Action<AppDbContext> change) => Api.QueryAsync(async db =>
    {
        change(db);
        return await db.SaveChangesAsync(Ct);
    });

    protected Task<int> ExecuteSqlAsync(FormattableString sql) =>
        Api.QueryAsync(db => db.Database.ExecuteSqlAsync(sql, Ct));

    /// <summary>For DDL, which cannot take parameters.</summary>
    protected Task<int> ExecuteDdlAsync(string sql) => Api.QueryAsync(db => db.Database.ExecuteSqlRawAsync(sql, Ct));

    protected Task<List<OutboxMessage>> OutboxOfAsync(Guid claimId) => Api.QueryAsync(db => db.OutboxMessages
        .AsNoTracking().Where(m => m.AggregateId == claimId).OrderBy(m => m.OccurredAtUtc).ToListAsync(Ct));

    protected Task<int> CountClaimsAsync(User submitter) =>
        Api.QueryAsync(db => db.ExpenseClaims.CountAsync(c => c.SubmittedByUserId == submitter.Id, Ct));

    /// <summary>Counts outbox rows of claims in a department, including claims that were never saved.</summary>
    protected Task<int> CountOutboxAsync(Team team) =>
        Api.QueryAsync(db => db.OutboxMessages.CountAsync(m => m.Payload.Contains(team.Id.ToString()), Ct));
}
