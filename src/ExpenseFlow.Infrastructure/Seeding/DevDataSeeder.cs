using ExpenseFlow.Application.Abstractions;
using ExpenseFlow.Domain.Entities;
using ExpenseFlow.Domain.Enums;
using ExpenseFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ExpenseFlow.Infrastructure.Seeding;

/// <summary>
/// Development-only sample data. Every row has a fixed id and is inserted only when that id
/// is missing, and passwords are set only on seeded users that have none, so running this on
/// each start-up is a no-op once the data exists.
/// </summary>
public sealed class DevDataSeeder(
    AppDbContext db,
    IReferenceNumberGenerator referenceNumbers,
    IPasswordService passwords,
    TimeProvider timeProvider,
    ILogger<DevDataSeeder> logger)
{
    /// <summary>Shared password of all seeded users. Never used outside Development.</summary>
    public const string DevPassword = "Dev_Passw0rd!";

    public static readonly Guid EngineeringId = new("11111111-1111-4111-8111-111111111111");
    public static readonly Guid FinanceId = new("22222222-2222-4222-8222-222222222222");

    public static readonly Guid EmployeeId = new("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaa1");
    public static readonly Guid ManagerId = new("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaa2");
    public static readonly Guid FinanceAdminId = new("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaa3");
    public static readonly Guid FinanceManagerId = new("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaa4");

    private static readonly Guid Claim1Id = new("cccccccc-cccc-4ccc-8ccc-ccccccccccc1");
    private static readonly Guid Claim2Id = new("cccccccc-cccc-4ccc-8ccc-ccccccccccc2");
    private static readonly Guid Claim3Id = new("cccccccc-cccc-4ccc-8ccc-ccccccccccc3");

    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        var added = 0;
        var passwordsSet = 0;

        var departmentIds = await db.Departments.Select(d => d.Id).ToListAsync(cancellationToken);
        Department[] departments =
        [
            new(EngineeringId, "Engineering", "ENG", 25_000m),
            new(FinanceId, "Finance", "FIN", 12_000m),
        ];
        foreach (var department in departments.Where(d => !departmentIds.Contains(d.Id)))
        {
            db.Departments.Add(department);
            added++;
        }

        User[] users =
        [
            new(EmployeeId, "Emma Employee", "emma.employee@expenseflow.local", UserRole.Employee, EngineeringId),
            new(ManagerId, "Marcus Manager", "marcus.manager@expenseflow.local", UserRole.Manager, EngineeringId),
            new(FinanceAdminId, "Fiona Finance", "fiona.finance@expenseflow.local", UserRole.FinanceAdmin, FinanceId),
            new(FinanceManagerId, "Frank Manager", "frank.manager@expenseflow.local", UserRole.Manager, FinanceId),
        ];
        var seedUserIds = users.Select(u => u.Id).ToArray();
        var existingUsers = await db.Users
            .Where(u => seedUserIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, cancellationToken);
        foreach (var seed in users)
        {
            if (!existingUsers.TryGetValue(seed.Id, out var user))
            {
                user = seed;
                db.Users.Add(user);
                added++;
            }

            if (user.PasswordHash is null)
            {
                user.SetPasswordHash(passwords.Hash(user, DevPassword));
                passwordsSet++;
            }
        }

        var engineeringManager = new Actor(ManagerId, UserRole.Manager, EngineeringId);
        var financeAdmin = new Actor(FinanceAdminId, UserRole.FinanceAdmin, FinanceId);

        var seedClaimIds = new[] { Claim1Id, Claim2Id, Claim3Id };
        var existingClaimIds = await db.ExpenseClaims
            .Where(c => seedClaimIds.Contains(c.Id))
            .Select(c => c.Id)
            .ToListAsync(cancellationToken);

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(now);

        if (!existingClaimIds.Contains(Claim1Id))
        {
            // Waiting for a manager.
            db.ExpenseClaims.Add(ExpenseClaim.Submit(
                await NextReferenceAsync(), EmployeeId, EngineeringId, "Developer conference travel", "USD",
                [
                    new NewLineItem(ExpenseCategory.Travel, "Return flight", 420.50m, today.AddDays(-12)),
                    new NewLineItem(ExpenseCategory.Accommodation, "Hotel, 2 nights", 310.00m, today.AddDays(-11)),
                    new NewLineItem(ExpenseCategory.Meals, "Meals during conference", 64.75m, today.AddDays(-10)),
                ],
                now.AddDays(-3), Claim1Id));
            added++;
        }

        if (!existingClaimIds.Contains(Claim2Id))
        {
            // Approved by the manager, waiting for finance.
            var claim = ExpenseClaim.Submit(
                await NextReferenceAsync(), EmployeeId, EngineeringId, "IDE licence renewal", "USD",
                [new NewLineItem(ExpenseCategory.Software, "Annual IDE subscription", 249.00m, today.AddDays(-8))],
                now.AddDays(-7), Claim2Id);
            claim.ManagerApprove(engineeringManager, "Approved, within team budget.", now.AddDays(-6));
            db.ExpenseClaims.Add(claim);
            added++;
        }

        if (!existingClaimIds.Contains(Claim3Id))
        {
            // Submitted by the finance manager and rejected by the finance admin.
            var claim = ExpenseClaim.Submit(
                await NextReferenceAsync(), FinanceManagerId, FinanceId, "Team offsite dinner", "USD",
                [
                    new NewLineItem(ExpenseCategory.Meals, "Dinner for 8", 612.40m, today.AddDays(-15)),
                    new NewLineItem(ExpenseCategory.Travel, "Taxis", 48.00m, today.AddDays(-15)),
                ],
                now.AddDays(-14), Claim3Id);
            claim.Reject(financeAdmin, "Itemised receipt missing.", now.AddDays(-12));
            db.ExpenseClaims.Add(claim);
            added++;
        }

        if (added == 0 && passwordsSet == 0)
        {
            logger.LogInformation("Development seed data already present; nothing to do.");
            return;
        }

        // Sample claims are backdated and fictional; nobody should be notified about them.
        foreach (var entry in db.ChangeTracker.Entries<ExpenseClaim>())
        {
            entry.Entity.ClearDomainEvents();
        }

        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Seeded {Count} development rows (departments, users, claims) and set {Passwords} passwords.", added, passwordsSet);

        // Reference numbers come from the same sequence the API uses, so a seeded claim can
        // never take a number that a later POST would be given.
        Task<string> NextReferenceAsync() => referenceNumbers.NextAsync(cancellationToken);
    }
}
