using System.Data;
using Dapper;
using ExpenseFlow.Application.BackgroundWork;
using ExpenseFlow.Infrastructure.BackgroundWork;
using ExpenseFlow.Infrastructure.Persistence;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ExpenseFlow.Infrastructure.Outbox;

/// <summary>
/// Claims due messages with a lease and delivers them. No lock or transaction is held during
/// delivery, so a slow receiver never blocks the requests that write to the outbox.
/// </summary>
internal sealed class OutboxBatchProcessor(
    IDbConnectionFactory connections,
    IOutboxMessageDispatcher dispatcher,
    IOptions<BackgroundWorkerOptions> options,
    TimeProvider timeProvider,
    ILogger<OutboxBatchProcessor> logger) : IOutboxBatchProcessor
{
    // A row whose lease ran out on its last attempt belongs to a process that died while
    // delivering it. Claiming it again would exceed the limit.
    private const string DeadLetterAbandonedSql = """
        UPDATE dbo.OutboxMessages WITH (READPAST, ROWLOCK)
        SET DeadLetteredAtUtc = @Now, LastError = COALESCE(LastError, N'Lease expired on final attempt')
        WHERE ProcessedAtUtc IS NULL AND DeadLetteredAtUtc IS NULL
          AND NextAttemptAtUtc <= @Now AND AttemptCount >= @MaxAttempts;
        """;

    // READPAST skips rows another instance is claiming right now; the lease in NextAttemptAtUtc
    // keeps them hidden after that instance's statement has committed.
    private const string ClaimSql = """
        WITH Pending AS (
            SELECT TOP (@BatchSize) *
            FROM dbo.OutboxMessages WITH (UPDLOCK, READPAST, ROWLOCK)
            WHERE ProcessedAtUtc IS NULL AND DeadLetteredAtUtc IS NULL
              AND NextAttemptAtUtc <= @Now AND AttemptCount < @MaxAttempts
            ORDER BY NextAttemptAtUtc, OccurredAtUtc
        )
        UPDATE Pending
        SET AttemptCount = AttemptCount + 1, NextAttemptAtUtc = @LeaseUntil
        OUTPUT inserted.Id, inserted.EventType, inserted.AggregateId,
               inserted.Payload, inserted.OccurredAtUtc, inserted.AttemptCount;
        """;

    // Matching AttemptCount is the guard: if the lease ran out and another instance claimed the
    // message, the count has moved on and this result is ignored.
    private const string StillOurs = """
        WHERE Id = @Id AND AttemptCount = @AttemptCount
          AND ProcessedAtUtc IS NULL AND DeadLetteredAtUtc IS NULL;
        """;

    private const string DeliveredSql = $"UPDATE dbo.OutboxMessages SET ProcessedAtUtc = @Now {StillOurs}";
    private const string RetrySql = $"UPDATE dbo.OutboxMessages SET LastError = @Error, NextAttemptAtUtc = @RetryAt {StillOurs}";
    private const string DeadLetterSql = $"UPDATE dbo.OutboxMessages SET LastError = @Error, DeadLetteredAtUtc = @Now {StillOurs}";
    private const string ReturnSql = $"UPDATE dbo.OutboxMessages SET AttemptCount = AttemptCount - 1, NextAttemptAtUtc = @Now {StillOurs}";

    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromHours(1);
    private static readonly TimeSpan SaveTimeout = TimeSpan.FromSeconds(5);

    private readonly OutboxOptions _options = options.Value.Outbox;

    private DateTime UtcNow => timeProvider.GetUtcNow().UtcDateTime;

    public async Task<int> ProcessNextBatchAsync(CancellationToken cancellationToken)
    {
        await DeadLetterAbandonedAsync(cancellationToken);
        var batch = await ClaimAsync(cancellationToken);

        for (var i = 0; i < batch.Count; i++)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                await ReturnUnstartedAsync(batch.Skip(i));
                cancellationToken.ThrowIfCancellationRequested();
            }

            await DeliverAsync(batch[i], cancellationToken);
        }

        return batch.Count;
    }

    private async Task DeadLetterAbandonedAsync(CancellationToken cancellationToken)
    {
        var parameters = new DynamicParameters();
        parameters.Add("@Now", UtcNow, DbType.DateTime2);
        parameters.Add("@MaxAttempts", _options.MaxAttempts, DbType.Int32);

        await using var connection = connections.Create();
        var count = await connection.ExecuteAsync(
            new CommandDefinition(DeadLetterAbandonedSql, parameters, cancellationToken: cancellationToken));

        if (count > 0)
        {
            logger.LogError("Dead-lettered {Count} outbox message(s) abandoned during their final attempt.", count);
        }
    }

    private async Task<List<OutboxDelivery>> ClaimAsync(CancellationToken cancellationToken)
    {
        var now = UtcNow;
        var parameters = new DynamicParameters();
        parameters.Add("@BatchSize", _options.BatchSize, DbType.Int32);
        parameters.Add("@MaxAttempts", _options.MaxAttempts, DbType.Int32);
        parameters.Add("@Now", now, DbType.DateTime2);
        parameters.Add("@LeaseUntil", now + _options.LeaseDuration, DbType.DateTime2);

        await using var connection = connections.Create();
        var rows = await connection.QueryAsync<OutboxDelivery>(
            new CommandDefinition(ClaimSql, parameters, cancellationToken: cancellationToken));

        // OUTPUT promises no order. Times come back without a kind; they are UTC.
        return rows
            .Select(m => m with { OccurredAtUtc = DateTime.SpecifyKind(m.OccurredAtUtc, DateTimeKind.Utc) })
            .OrderBy(m => m.OccurredAtUtc)
            .ToList();
    }

    private async Task DeliverAsync(OutboxDelivery message, CancellationToken cancellationToken)
    {
        try
        {
            await DispatchWithTimeoutAsync(message, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Shutting down mid-delivery. It may or may not have arrived, so the attempt counts
            // and the message is retried when its lease ends. The caller handles the rest.
            return;
        }
        catch (Exception exception)
        {
            await SaveFailureAsync(message, exception);
            return;
        }

        await SaveAsync(DeliveredSql, message, new DynamicParameters());
    }

    private async Task DispatchWithTimeoutAsync(OutboxDelivery message, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_options.DispatchTimeout);

        try
        {
            // WaitAsync also covers a dispatcher that ignores its token.
            await dispatcher.DispatchAsync(message, timeout.Token).WaitAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"Delivery did not finish within {_options.DispatchTimeout}.");
        }
    }

    private async Task SaveFailureAsync(OutboxDelivery message, Exception exception)
    {
        var error = $"{exception.GetType().Name}: {exception.Message}";
        if (error.Length > OutboxMessage.MaxErrorLength) error = error[..OutboxMessage.MaxErrorLength];

        var parameters = new DynamicParameters();
        parameters.Add("@Error", error, DbType.String, size: OutboxMessage.MaxErrorLength);

        if (message.AttemptCount >= _options.MaxAttempts)
        {
            logger.LogError(exception,
                "Outbox message {MessageId} ({EventType}) failed attempt {AttemptCount} and was dead-lettered.",
                message.Id, message.EventType, message.AttemptCount);
            await SaveAsync(DeadLetterSql, message, parameters);
            return;
        }

        var delay = RetryDelay(message.AttemptCount);
        logger.LogWarning(exception,
            "Outbox message {MessageId} ({EventType}) failed attempt {AttemptCount}; retrying in {Delay}.",
            message.Id, message.EventType, message.AttemptCount, delay);

        parameters.Add("@RetryAt", UtcNow + delay, DbType.DateTime2);
        await SaveAsync(RetrySql, message, parameters);
    }

    /// <summary>Doubles with every failed attempt, up to <see cref="MaxRetryDelay"/>.</summary>
    private TimeSpan RetryDelay(int attemptCount)
    {
        var seconds = _options.BaseRetryDelay.TotalSeconds * Math.Pow(2, attemptCount - 1);
        return TimeSpan.FromSeconds(Math.Min(seconds, MaxRetryDelay.TotalSeconds));
    }

    /// <summary>Gives back messages that were claimed but not attempted, without using up an attempt.</summary>
    private async Task ReturnUnstartedAsync(IEnumerable<OutboxDelivery> messages)
    {
        foreach (var message in messages)
        {
            await SaveAsync(ReturnSql, message, new DynamicParameters());
        }
    }

    /// <summary>
    /// Records the outcome of one message. Uses its own timeout instead of the caller's token,
    /// so a shutdown right after a delivery does not cause the message to be sent again.
    /// </summary>
    private async Task SaveAsync(string sql, OutboxDelivery message, DynamicParameters parameters)
    {
        parameters.Add("@Id", message.Id, DbType.Guid);
        parameters.Add("@AttemptCount", message.AttemptCount, DbType.Int32);
        parameters.Add("@Now", UtcNow, DbType.DateTime2);

        using var timeout = new CancellationTokenSource(SaveTimeout);
        await using var connection = connections.Create();
        var updated = await connection.ExecuteAsync(new CommandDefinition(sql, parameters, cancellationToken: timeout.Token));

        if (updated == 0)
        {
            logger.LogWarning(
                "Lost the lease on outbox message {MessageId} during attempt {AttemptCount}; its result was ignored.",
                message.Id, message.AttemptCount);
        }
    }
}
