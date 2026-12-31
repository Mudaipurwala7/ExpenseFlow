using System.Net;
using System.Text.Json.Nodes;
using ExpenseFlow.Application.BackgroundWork;
using ExpenseFlow.Domain.Entities;
using ExpenseFlow.Infrastructure.Outbox;
using ExpenseFlow.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;

namespace ExpenseFlow.IntegrationTests;

public sealed class OutboxTests(ApiFixture api) : IntegrationTest(api)
{
    private const int MaxAttempts = 5;

    public override async ValueTask InitializeAsync()
    {
        await base.InitializeAsync();
        await ExecuteSqlAsync($"DELETE FROM OutboxMessages");
    }

    private Task<int> ProcessAsync(CancellationToken? cancellationToken = null) =>
        Api.InScopeAsync<IOutboxBatchProcessor, int>(p => p.ProcessNextBatchAsync(cancellationToken ?? Ct));

    private Task<OutboxMessage> ReloadAsync(Guid id) =>
        Api.QueryAsync(db => db.OutboxMessages.AsNoTracking().SingleAsync(m => m.Id == id, Ct));

    private async Task<OutboxMessage> AddMessageAsync(int attemptCount = 0, string? lastError = null)
    {
        var message = new OutboxMessage
        {
            Id = Guid.CreateVersion7(),
            EventType = OutboxEventTypes.ExpenseClaimSubmitted,
            AggregateId = Guid.CreateVersion7(),
            Payload = "{}",
            OccurredAtUtc = Clock.UtcNow,
            NextAttemptAtUtc = Clock.UtcNow,
            AttemptCount = attemptCount,
            LastError = lastError,
        };
        await SaveAsync(db => db.Add(message));
        return message;
    }

    // Writing

    [Fact]
    public async Task Every_transition_writes_one_event_with_its_details()
    {
        var team = await CreateTeamAsync();
        var finance = await CreateFinanceAdminAsync();
        var submitted = await SubmitClaimAsync(team.Employee);
        var approved = await Api.ClientFor(team.Manager)
            .PostAsync($"{ExpensesPath}/{submitted.Id}/manager-approve", Decision(submitted.RowVersion));
        (await Api.ClientFor(finance).PostAsync($"{ExpensesPath}/{submitted.Id}/finance-approve", Decision(approved.RowVersion)))
            .Expect(HttpStatusCode.OK);
        var other = await SubmitClaimAsync(team.Employee);
        (await Api.ClientFor(team.Manager).PostAsync($"{ExpensesPath}/{other.Id}/reject", Decision(other.RowVersion, "No")))
            .Expect(HttpStatusCode.OK);

        var events = await OutboxOfAsync(submitted.Id);
        Assert.Equal(["ExpenseClaimSubmitted", "ExpenseClaimManagerApproved", "ExpenseClaimFinanceApproved"], events.Select(e => e.EventType));
        Assert.Equal(["ExpenseClaimSubmitted", "ExpenseClaimRejected"], (await OutboxOfAsync(other.Id)).Select(e => e.EventType));
        Assert.All(events, e =>
        {
            Assert.Equal(0, e.AttemptCount);
            Assert.Null(e.ProcessedAtUtc);
            Assert.Null(e.DeadLetteredAtUtc);
        });

        var payload = JsonNode.Parse(events[1].Payload)!;
        Assert.Equal(submitted.Id, payload["claimId"]!.GetValue<Guid>());
        Assert.Equal(submitted.Text("referenceNumber"), payload["referenceNumber"]!.GetValue<string>());
        Assert.Equal("Submitted", payload["fromStatus"]!.GetValue<string>());
        Assert.Equal("ManagerApproved", payload["status"]!.GetValue<string>());
        Assert.Equal(team.Manager.Id, payload["actorUserId"]!.GetValue<Guid>());
        Assert.Equal(team.Employee.Id, payload["submittedByUserId"]!.GetValue<Guid>());
        Assert.Equal(team.Id, payload["departmentId"]!.GetValue<Guid>());
        Assert.Equal(100.50m, payload["totalAmount"]!.GetValue<decimal>());
        Assert.Equal("USD", payload["currency"]!.GetValue<string>());
        Assert.EndsWith("Z", payload["occurredAtUtc"]!.GetValue<string>());
    }

    [Fact]
    public async Task Idempotent_submission_saves_twice_but_writes_one_event()
    {
        var team = await CreateTeamAsync();
        var key = Unique("outbox");

        var claim = (await Api.ClientFor(team.Employee).PostAsync(ExpensesPath, ClaimBody(), key)).Expect(HttpStatusCode.Created);
        (await Api.ClientFor(team.Employee).PostAsync(ExpensesPath, ClaimBody(), key)).Expect(HttpStatusCode.Created);

        Assert.Equal(OutboxEventTypes.ExpenseClaimSubmitted, Assert.Single(await OutboxOfAsync(claim.Id)).EventType);
        Assert.Equal(1, await CountOutboxAsync(team));
    }

    [Fact]
    public async Task Saving_the_same_claim_again_does_not_repeat_its_event()
    {
        var team = await CreateTeamAsync();
        var claim = ExpenseClaim.Submit(
            Unique("")[..20], team.Employee.Id, team.Id, "Twice", "USD",
            [new NewLineItem(Domain.Enums.ExpenseCategory.Other, "Item", 1m, new DateOnly(2025, 1, 15))], Clock.UtcNow);

        await Api.QueryAsync(async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(Ct);
            db.Add(claim);
            await db.SaveChangesAsync(Ct);
            await db.SaveChangesAsync(Ct);
            await transaction.CommitAsync(Ct);
            return 0;
        });

        Assert.Single(await OutboxOfAsync(claim.Id));
    }

    [Fact]
    public async Task Claim_is_not_saved_when_its_event_cannot_be()
    {
        var team = await CreateTeamAsync();
        var key = Unique("atomic");
        await ExecuteDdlAsync($"ALTER TABLE OutboxMessages ADD CONSTRAINT CK_Test CHECK (Payload NOT LIKE '%{team.Id}%')");
        try
        {
            (await Api.ClientFor(team.Employee).PostAsync(ExpensesPath, ClaimBody(), key)).ExpectProblem(HttpStatusCode.InternalServerError);
        }
        finally
        {
            await ExecuteDdlAsync("ALTER TABLE OutboxMessages DROP CONSTRAINT CK_Test");
        }

        await AssertNothingSavedAsync(team, key);
        (await Api.ClientFor(team.Employee).PostAsync(ExpensesPath, ClaimBody(), key)).Expect(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Event_is_not_saved_when_the_idempotent_request_fails_later()
    {
        var team = await CreateTeamAsync();
        var key = Unique("late");
        await ExecuteDdlAsync(
            $"ALTER TABLE IdempotencyRecords ADD CONSTRAINT CK_Test CHECK (IdempotencyKey <> '{key}' OR Status <> 'Completed')");
        try
        {
            (await Api.ClientFor(team.Employee).PostAsync(ExpensesPath, ClaimBody(), key)).ExpectProblem(HttpStatusCode.InternalServerError);
        }
        finally
        {
            await ExecuteDdlAsync("ALTER TABLE IdempotencyRecords DROP CONSTRAINT CK_Test");
        }

        await AssertNothingSavedAsync(team, key);
    }

    [Fact]
    public async Task Seeded_claims_have_no_events()
    {
        // The table is emptied before each test, so look at a database that was only seeded.
        await using var seeded = new ApiFixture();
        await seeded.InitializeAsync();

        Assert.Equal(3, await seeded.QueryAsync(db => db.ExpenseClaims.CountAsync(Ct)));
        Assert.Equal(0, await seeded.QueryAsync(db => db.OutboxMessages.CountAsync(Ct)));
    }

    private async Task AssertNothingSavedAsync(Team team, string key)
    {
        Assert.Equal(0, await CountClaimsAsync(team.Employee));
        Assert.Equal(0, await CountOutboxAsync(team));
        Assert.Equal(0, await Api.QueryAsync(db => db.ApprovalAuditLogs.CountAsync(a => a.ActorUserId == team.Employee.Id, Ct)));
        Assert.Equal(0, await Api.QueryAsync(db => db.IdempotencyRecords.CountAsync(r => r.IdempotencyKey == key, Ct)));
    }

    // Processing

    [Fact]
    public async Task Due_messages_are_delivered_once_and_marked_processed()
    {
        var team = await CreateTeamAsync();
        var claim = await SubmitClaimAsync(team.Employee);
        var message = Assert.Single(await OutboxOfAsync(claim.Id));
        var now = Clock.Freeze();
        Clock.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(1, await ProcessAsync());
        Assert.Equal(0, await ProcessAsync());

        var delivery = Assert.Single(Api.Dispatcher.Attempts);
        Assert.Equal(
            new OutboxDelivery(message.Id, message.EventType, claim.Id, message.Payload, message.OccurredAtUtc, AttemptCount: 1), delivery);
        Assert.Equal(DateTimeKind.Utc, delivery.OccurredAtUtc.Kind);

        var saved = await ReloadAsync(message.Id);
        Assert.Equal(now.AddSeconds(1), saved.ProcessedAtUtc);
        Assert.Equal(1, saved.AttemptCount);
        Assert.Null(saved.LastError);
    }

    [Fact]
    public async Task Failures_back_off_exponentially_and_end_in_a_dead_letter()
    {
        Clock.Freeze();
        var message = await AddMessageAsync();
        Api.Dispatcher.Behavior = (_, _) => throw new InvalidOperationException(new string('x', 3000));

        foreach (var (attempt, delay) in new[] { (1, 30), (2, 60), (3, 120), (4, 240) })
        {
            Assert.Equal(1, await ProcessAsync());

            var failed = await ReloadAsync(message.Id);
            Assert.Equal(attempt, failed.AttemptCount);
            Assert.Equal(Clock.UtcNow.AddSeconds(delay), failed.NextAttemptAtUtc);
            Assert.StartsWith("InvalidOperationException: xxx", failed.LastError);
            Assert.Equal(2000, failed.LastError!.Length);
            Assert.Null(failed.DeadLetteredAtUtc);

            Clock.Advance(TimeSpan.FromSeconds(delay - 1));
            Assert.Equal(0, await ProcessAsync());
            Clock.Advance(TimeSpan.FromSeconds(1));
        }

        Assert.Equal(1, await ProcessAsync());
        var dead = await ReloadAsync(message.Id);
        Assert.Equal(MaxAttempts, dead.AttemptCount);
        Assert.Equal(Clock.UtcNow, dead.DeadLetteredAtUtc);
        Assert.Null(dead.ProcessedAtUtc);

        Clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(0, await ProcessAsync());
        Assert.Equal(MaxAttempts, Api.Dispatcher.Attempts.Count);
    }

    [Fact]
    public async Task One_failing_message_does_not_hold_up_the_others()
    {
        var bad = await AddMessageAsync();
        var good = await AddMessageAsync();
        Api.Dispatcher.Behavior = (m, _) => m.Id == bad.Id ? throw new InvalidOperationException("Down") : Task.CompletedTask;

        Assert.Equal(2, await ProcessAsync());

        Assert.Null((await ReloadAsync(bad.Id)).ProcessedAtUtc);
        Assert.NotNull((await ReloadAsync(good.Id)).ProcessedAtUtc);
    }

    [Fact]
    public async Task Delivery_that_hangs_is_abandoned_and_retried()
    {
        var message = await AddMessageAsync();
        var never = new TaskCompletionSource();
        Api.Dispatcher.Behavior = (_, _) => never.Task; // Ignores its cancellation token.

        await ProcessAsync();

        var saved = await ReloadAsync(message.Id);
        Assert.StartsWith("TimeoutException", saved.LastError);
        Assert.Null(saved.ProcessedAtUtc);
    }

    [Theory]
    [InlineData(null, "Lease expired on final attempt")]
    [InlineData("Earlier error", "Earlier error")]
    public async Task Crash_on_the_final_attempt_is_dead_lettered_without_a_sixth_delivery(string? lastError, string expected)
    {
        Clock.Freeze();
        var message = await AddMessageAsync(attemptCount: MaxAttempts - 1, lastError);

        // The process dies mid-delivery: the message has been claimed, but no outcome is saved.
        await ExecuteSqlAsync($"""
            UPDATE OutboxMessages SET AttemptCount = AttemptCount + 1, NextAttemptAtUtc = {Clock.UtcNow.AddMinutes(2)}
            WHERE Id = {message.Id}
            """);

        Assert.Equal(0, await ProcessAsync());
        Assert.Null((await ReloadAsync(message.Id)).DeadLetteredAtUtc);

        Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(0, await ProcessAsync());

        var dead = await ReloadAsync(message.Id);
        Assert.Equal(Clock.UtcNow, dead.DeadLetteredAtUtc);
        Assert.Equal(MaxAttempts, dead.AttemptCount);
        Assert.Equal(expected, dead.LastError);
        Assert.Empty(Api.Dispatcher.Attempts);
    }

    [Fact]
    public async Task Rows_locked_by_another_instance_are_skipped_without_waiting()
    {
        var locked = await AddMessageAsync();
        var free = await AddMessageAsync();

        await Api.QueryAsync(async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(Ct);
            var earlier = Clock.UtcNow.AddMinutes(-1);
            await db.Database.ExecuteSqlAsync($"UPDATE OutboxMessages SET NextAttemptAtUtc = {earlier} WHERE Id = {locked.Id}", Ct);

            return await ProcessAsync();
        });

        Assert.Equal(free.Id, Assert.Single(Api.Dispatcher.Attempts).Id);
    }

    [Fact]
    public async Task Parallel_processors_deliver_every_message_once()
    {
        for (var i = 0; i < 60; i++) await AddMessageAsync();

        await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
        {
            while (await ProcessAsync() > 0) { }
        }));

        Assert.Equal(60, Api.Dispatcher.Attempts.Count);
        Assert.Equal(60, Api.Dispatcher.Attempts.Select(a => a.Id).Distinct().Count());
        Assert.Equal(60, await Api.QueryAsync(db => db.OutboxMessages.CountAsync(m => m.ProcessedAtUtc != null, Ct)));
    }

    [Fact]
    public async Task Result_is_ignored_after_another_instance_took_over()
    {
        var message = await AddMessageAsync();
        Api.Dispatcher.Behavior = (_, _) =>
            ExecuteSqlAsync($"UPDATE OutboxMessages SET AttemptCount = AttemptCount + 1 WHERE Id = {message.Id}");

        await ProcessAsync();

        var saved = await ReloadAsync(message.Id);
        Assert.Null(saved.ProcessedAtUtc);
        Assert.Equal(2, saved.AttemptCount);
    }

    [Fact]
    public async Task Shutdown_returns_messages_that_were_not_started()
    {
        Clock.Freeze();
        var first = await AddMessageAsync();
        Clock.Advance(TimeSpan.FromSeconds(1));
        var second = await AddMessageAsync();
        using var shutdown = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        Api.Dispatcher.Behavior = async (_, token) =>
        {
            await shutdown.CancelAsync();
            token.ThrowIfCancellationRequested();
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ProcessAsync(shutdown.Token));

        Assert.Equal(first.Id, Assert.Single(Api.Dispatcher.Attempts).Id);
        Assert.Equal(1, (await ReloadAsync(first.Id)).AttemptCount);
        var returned = await ReloadAsync(second.Id);
        Assert.Equal(0, returned.AttemptCount);
        Assert.Equal(Clock.UtcNow, returned.NextAttemptAtUtc);
    }

    [Fact]
    public async Task Hosted_worker_delivers_messages_when_enabled()
    {
        var message = await AddMessageAsync();
        var delivered = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        Api.Dispatcher.Behavior = (m, _) =>
        {
            delivered.TrySetResult(m.Id);
            return Task.CompletedTask;
        };

        await using var host = Api.WithWebHostBuilder(b => b.UseSetting("BackgroundWorkers:Enabled", "true"));
        host.CreateClient();

        Assert.Equal(message.Id, await delivered.Task.WaitAsync(TimeSpan.FromSeconds(15), Ct));
    }
}
