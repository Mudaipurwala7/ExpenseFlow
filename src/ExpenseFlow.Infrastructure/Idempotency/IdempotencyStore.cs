using ExpenseFlow.Application.Idempotency;
using ExpenseFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ExpenseFlow.Infrastructure.Idempotency;

internal sealed class IdempotencyStore(
    AppDbContext db,
    TimeProvider timeProvider,
    ILogger<IdempotencyStore> logger) : IIdempotencyStore
{
    /// <summary>
    /// How long a running request holds its key. Only matters if the server dies and cannot
    /// release it: after this, a retry may take over.
    /// </summary>
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(2);

    private static readonly TimeSpan ReplayWindow = TimeSpan.FromHours(24);
    private static readonly TimeSpan ReleaseTimeout = TimeSpan.FromSeconds(5);

    private const int MaxAttempts = 3;

    private DateTime UtcNow => timeProvider.GetUtcNow().UtcDateTime;

    public async Task<IdempotencySlot> AcquireAsync(
        Guid recordId,
        IdempotencyScope scope,
        string requestHash,
        CancellationToken cancellationToken)
    {
        // A further attempt is needed only when the row found was expired, or vanished between
        // losing the insert and reading the winner.
        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            var existing = await FindAsync(scope, cancellationToken);

            if (existing is null)
            {
                if (await TryInsertAsync(recordId, scope, requestHash, cancellationToken))
                    return new IdempotencySlot.Acquired();

                existing = await FindAsync(scope, cancellationToken);
                if (existing is null) continue;
            }

            if (existing.ExpiresAtUtc <= UtcNow)
            {
                await DeleteIfExpiredAsync(existing.Id, cancellationToken);
                continue;
            }

            return existing.Status == IdempotencyStatus.Completed
                ? new IdempotencySlot.Completed(
                    existing.RequestHash,
                    new StoredResponse(existing.ResponseStatusCode!.Value, existing.ResponseLocation, existing.ResponseBody!))
                : new IdempotencySlot.InProgress();
        }

        // Other requests kept winning the key, so one of them is working on it.
        return new IdempotencySlot.InProgress();
    }

    public async Task<bool> CompleteAsync(Guid recordId, StoredResponse response, CancellationToken cancellationToken)
    {
        var expiresAtUtc = UtcNow + ReplayWindow;

        // Matching on our own id is the guard: after a takeover the key belongs to a new row.
        var updated = await db.IdempotencyRecords
            .Where(r => r.Id == recordId && r.Status == IdempotencyStatus.InProgress)
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(r => r.Status, IdempotencyStatus.Completed)
                    .SetProperty(r => r.ResponseStatusCode, response.StatusCode)
                    .SetProperty(r => r.ResponseLocation, response.Location)
                    .SetProperty(r => r.ResponseBody, response.Body)
                    .SetProperty(r => r.ExpiresAtUtc, expiresAtUtc),
                cancellationToken);

        return updated == 1;
    }

    public async Task ReleaseAsync(Guid recordId)
    {
        // Not the request's token: after a client disconnect it is already cancelled, and the
        // key would stay blocked until the lease runs out.
        using var timeout = new CancellationTokenSource(ReleaseTimeout);

        try
        {
            await db.IdempotencyRecords
                .Where(r => r.Id == recordId && r.Status == IdempotencyStatus.InProgress)
                .ExecuteDeleteAsync(timeout.Token);
        }
        catch (Exception exception)
        {
            // Swallowed so the original failure reaches the client; the lease frees the key.
            logger.LogWarning(exception, "Could not release idempotency record {RecordId}; its lease will expire.", recordId);
        }
    }

    private Task<IdempotencyRecord?> FindAsync(IdempotencyScope scope, CancellationToken cancellationToken) =>
        db.IdempotencyRecords.AsNoTracking().FirstOrDefaultAsync(
            r => r.UserId == scope.UserId && r.RouteKey == scope.RouteKey && r.IdempotencyKey == scope.Key,
            cancellationToken);

    /// <summary>Returns false when a parallel request inserted the same key first.</summary>
    private async Task<bool> TryInsertAsync(
        Guid recordId,
        IdempotencyScope scope,
        string requestHash,
        CancellationToken cancellationToken)
    {
        var now = UtcNow;
        var entry = db.IdempotencyRecords.Add(new IdempotencyRecord
        {
            Id = recordId,
            UserId = scope.UserId,
            RouteKey = scope.RouteKey,
            IdempotencyKey = scope.Key,
            RequestHash = requestHash,
            Status = IdempotencyStatus.InProgress,
            CreatedAtUtc = now,
            ExpiresAtUtc = now + Lease,
        });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            return false;
        }
        finally
        {
            // Later changes go through set-based statements, and a failed insert must not be
            // retried by the next SaveChanges.
            entry.State = EntityState.Detached;
        }
    }

    private Task DeleteIfExpiredAsync(Guid recordId, CancellationToken cancellationToken)
    {
        var now = UtcNow;
        return db.IdempotencyRecords
            .Where(r => r.Id == recordId && r.ExpiresAtUtc <= now)
            .ExecuteDeleteAsync(cancellationToken);
    }
}
