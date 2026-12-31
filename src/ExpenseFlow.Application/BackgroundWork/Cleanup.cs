namespace ExpenseFlow.Application.BackgroundWork;

/// <summary>Number of rows deleted per table.</summary>
public sealed record CleanupResult(int IdempotencyRecords, int RefreshTokens, int OutboxMessages)
{
    public int Total => IdempotencyRecords + RefreshTokens + OutboxMessages;
}

public interface IExpiredDataCleaner
{
    /// <summary>Deletes everything that is past its retention, in small batches.</summary>
    Task<CleanupResult> CleanupOnceAsync(CancellationToken cancellationToken);
}
