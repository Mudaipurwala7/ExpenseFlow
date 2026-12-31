using System.Data;
using Dapper;
using ExpenseFlow.Application.BackgroundWork;
using ExpenseFlow.Infrastructure.BackgroundWork;
using ExpenseFlow.Infrastructure.Persistence;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ExpenseFlow.Infrastructure.Cleanup;

/// <summary>
/// Deletes expired rows with set-based statements. Each batch commits on its own, so locks are
/// short and stay below the size at which SQL Server would lock the whole table.
/// </summary>
internal sealed class ExpiredDataCleaner(
    IDbConnectionFactory connections,
    IOptions<BackgroundWorkerOptions> options,
    TimeProvider timeProvider,
    ILogger<ExpiredDataCleaner> logger) : IExpiredDataCleaner
{
    private const string IdempotencyRecordsSql = """
        DELETE TOP (@BatchSize) FROM dbo.IdempotencyRecords
        WHERE ExpiresAtUtc <= @Cutoff;
        """;

    // ReplacedByTokenId points from a token to its successor, so a token can only go once no
    // older token points at it. Each pass therefore removes the oldest token of every chain.
    private const string RefreshTokensSql = """
        WITH Old AS (
            SELECT TOP (@BatchSize) rt.*
            FROM dbo.RefreshTokens AS rt
            WHERE (rt.ExpiresAtUtc < @Cutoff OR rt.RevokedAtUtc < @Cutoff)
              AND NOT EXISTS (SELECT 1 FROM dbo.RefreshTokens AS prev WHERE prev.ReplacedByTokenId = rt.Id)
            ORDER BY rt.CreatedAtUtc ASC, rt.Id ASC
        )
        DELETE FROM Old;
        """;

    // Dead-lettered messages were never delivered. They stay until someone deals with them.
    private const string OutboxMessagesSql = """
        DELETE TOP (@BatchSize) FROM dbo.OutboxMessages
        WHERE ProcessedAtUtc < @Cutoff AND DeadLetteredAtUtc IS NULL;
        """;

    private readonly CleanupOptions _options = options.Value.Cleanup;

    public async Task<CleanupResult> CleanupOnceAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;

        var result = new CleanupResult(
            await DeleteAsync(IdempotencyRecordsSql, now, cancellationToken),
            await DeleteAsync(RefreshTokensSql, now - _options.RefreshTokenRetention, cancellationToken),
            await DeleteAsync(OutboxMessagesSql, now - _options.OutboxRetention, cancellationToken));

        if (result.Total > 0)
        {
            logger.LogInformation(
                "Deleted {IdempotencyRecords} idempotency records, {RefreshTokens} refresh tokens and {OutboxMessages} outbox messages.",
                result.IdempotencyRecords, result.RefreshTokens, result.OutboxMessages);
        }

        return result;
    }

    /// <summary>
    /// Repeats until a pass deletes nothing. A batch that is not full does not mean the work is
    /// done: with refresh tokens, each pass makes the next token of a chain deletable.
    /// </summary>
    private async Task<int> DeleteAsync(string sql, DateTime cutoff, CancellationToken cancellationToken)
    {
        var parameters = new DynamicParameters();
        parameters.Add("@BatchSize", _options.BatchSize, DbType.Int32);
        parameters.Add("@Cutoff", cutoff, DbType.DateTime2);

        await using var connection = connections.Create();
        await connection.OpenAsync(cancellationToken);

        var total = 0;
        int deleted;
        do
        {
            deleted = await connection.ExecuteAsync(new CommandDefinition(sql, parameters, cancellationToken: cancellationToken));
            total += deleted;
        }
        while (deleted > 0);

        return total;
    }
}
