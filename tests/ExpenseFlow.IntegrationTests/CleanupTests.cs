using ExpenseFlow.Application.BackgroundWork;
using ExpenseFlow.Domain.Entities;
using ExpenseFlow.Domain.Enums;
using ExpenseFlow.Infrastructure.Idempotency;
using ExpenseFlow.Infrastructure.Outbox;
using ExpenseFlow.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace ExpenseFlow.IntegrationTests;

/// <summary>The fixture sets the batch size to 10, so more rows than that need several batches.</summary>
public sealed class CleanupTests(ApiFixture api) : IntegrationTest(api)
{
    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    public override async ValueTask InitializeAsync()
    {
        await base.InitializeAsync();
        await ExecuteSqlAsync($"DELETE FROM OutboxMessages; DELETE FROM IdempotencyRecords; DELETE FROM RefreshTokens;");
        Clock.Freeze();
    }

    private Task<CleanupResult> CleanAsync() => Api.InScopeAsync<IExpiredDataCleaner, CleanupResult>(c => c.CleanupOnceAsync(Ct));

    private static string NewHash() => Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");

    [Fact]
    public async Task Expired_idempotency_records_are_deleted_in_batches_and_active_ones_kept()
    {
        var user = (await CreateTeamAsync()).Employee;
        var active = NewRecord(Clock.UtcNow + Second);
        await SaveAsync(db =>
        {
            db.Add(active);
            for (var i = 0; i < 25; i++) db.Add(NewRecord(Clock.UtcNow - i * Second));
        });

        Assert.Equal(new CleanupResult(25, 0, 0), await CleanAsync());

        Assert.Equal([active.Id], await Api.QueryAsync(db => db.IdempotencyRecords.Select(r => r.Id).ToListAsync(Ct)));

        IdempotencyRecord NewRecord(DateTime expiresAtUtc) => new()
        {
            Id = Guid.CreateVersion7(),
            UserId = user.Id,
            RouteKey = "POST /api/expenses",
            IdempotencyKey = Unique("cleanup"),
            RequestHash = NewHash(),
            Status = IdempotencyStatus.Completed,
            CreatedAtUtc = expiresAtUtc.AddDays(-1),
            ExpiresAtUtc = expiresAtUtc,
        };
    }

    [Fact]
    public async Task Refresh_tokens_are_deleted_only_after_the_retention()
    {
        var user = (await CreateTeamAsync()).Employee;
        var now = Clock.UtcNow;
        var retention = TimeSpan.FromDays(7);

        var active = RefreshToken.StartFamily(user.Id, NewHash(), now);
        var recentlyExpired = RefreshToken.StartFamily(user.Id, NewHash(), now - RefreshToken.Lifetime - retention);
        var longExpired = RefreshToken.StartFamily(user.Id, NewHash(), now - RefreshToken.Lifetime - retention - Second);
        var recentlyRevoked = RefreshToken.StartFamily(user.Id, NewHash(), now - retention);
        recentlyRevoked.Revoke(RefreshTokenRevocationReason.LoggedOut, now - retention);
        var longRevoked = RefreshToken.StartFamily(user.Id, NewHash(), now - retention - Second);
        longRevoked.Revoke(RefreshTokenRevocationReason.LoggedOut, now - retention - Second);
        await SaveAsync(db => db.AddRange(active, recentlyExpired, longExpired, recentlyRevoked, longRevoked));

        Assert.Equal(new CleanupResult(0, 2, 0), await CleanAsync());

        Assert.Equal(
            new[] { active.Id, recentlyExpired.Id, recentlyRevoked.Id }.ToHashSet(),
            await Api.QueryAsync(async db => (await db.RefreshTokens.Select(t => t.Id).ToListAsync(Ct)).ToHashSet()));
    }

    [Fact]
    public async Task Old_part_of_a_rotation_chain_is_deleted_from_the_oldest_token_on()
    {
        var user = (await CreateTeamAsync()).Employee;

        // One rotation a day for 30 days; the last token is still active.
        var chain = new List<RefreshToken> { RefreshToken.StartFamily(user.Id, NewHash(), Clock.UtcNow.AddDays(-30)) };
        for (var day = 29; day >= 0; day--) chain.Add(chain[^1].Rotate(NewHash(), Clock.UtcNow.AddDays(-day)));
        await SaveAsync(db => db.AddRange(chain));

        // Token n was rotated on day n - 29, so tokens 0 to 21 were revoked more than 7 days ago.
        Assert.Equal(new CleanupResult(0, 22, 0), await CleanAsync());

        var left = await Api.QueryAsync(db => db.RefreshTokens.OrderBy(t => t.CreatedAtUtc).Select(t => t.Id).ToListAsync(Ct));
        Assert.Equal(chain.Skip(22).Select(t => t.Id), left);
    }

    [Fact]
    public async Task Successor_that_looks_older_than_its_predecessor_is_deleted_after_it()
    {
        var user = (await CreateTeamAsync()).Employee;

        // Two servers with different clocks: the successor sorts first and the predecessor last,
        // with more than a batch of other tokens in between.
        var predecessor = RefreshToken.StartFamily(user.Id, NewHash(), Clock.UtcNow.AddDays(-20));
        var successor = predecessor.Rotate(NewHash(), Clock.UtcNow.AddDays(-40));
        await SaveAsync(db =>
        {
            db.AddRange(predecessor, successor);
            for (var i = 0; i < 15; i++) db.Add(RefreshToken.StartFamily(user.Id, NewHash(), Clock.UtcNow.AddDays(-30)));
        });

        Assert.Equal(new CleanupResult(0, 17, 0), await CleanAsync());
    }

    [Fact]
    public async Task Delivered_messages_are_deleted_after_30_days_but_dead_letters_never()
    {
        var limit = Clock.UtcNow.AddDays(-30);
        var kept = new[]
        {
            NewMessage(processedAtUtc: limit),
            NewMessage(),
            NewMessage(deadLetteredAtUtc: limit.AddYears(-1)),
        };
        await SaveAsync(db =>
        {
            db.AddRange(kept);
            for (var i = 0; i < 25; i++) db.Add(NewMessage(processedAtUtc: limit - Second));
        });

        Assert.Equal(new CleanupResult(0, 0, 25), await CleanAsync());

        Assert.Equal(
            kept.Select(m => m.Id).ToHashSet(),
            await Api.QueryAsync(async db => (await db.OutboxMessages.Select(m => m.Id).ToListAsync(Ct)).ToHashSet()));

        static OutboxMessage NewMessage(DateTime? processedAtUtc = null, DateTime? deadLetteredAtUtc = null) => new()
        {
            Id = Guid.CreateVersion7(),
            EventType = OutboxEventTypes.ExpenseClaimSubmitted,
            AggregateId = Guid.CreateVersion7(),
            Payload = "{}",
            OccurredAtUtc = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            NextAttemptAtUtc = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            ProcessedAtUtc = processedAtUtc,
            DeadLetteredAtUtc = deadLetteredAtUtc,
        };
    }
}
