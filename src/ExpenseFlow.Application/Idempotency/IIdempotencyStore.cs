namespace ExpenseFlow.Application.Idempotency;

/// <summary>An HTTP response as it was first sent, kept so it can be sent again unchanged.</summary>
public sealed record StoredResponse(int StatusCode, string? Location, string Body);

/// <summary>A response produced under an idempotency key.</summary>
public sealed record IdempotentResponse(StoredResponse Response, bool IsReplay);

/// <summary>Identifies one use of a key: keys are separate per user and per route.</summary>
public sealed record IdempotencyScope(Guid UserId, string RouteKey, string Key);

/// <summary>What happened when a request tried to claim a key.</summary>
public abstract record IdempotencySlot
{
    private IdempotencySlot() { }

    /// <summary>The caller owns the key and must complete or release it.</summary>
    public sealed record Acquired : IdempotencySlot;

    /// <summary>Another request with this key is still running.</summary>
    public sealed record InProgress : IdempotencySlot;

    /// <summary>An earlier request with this key finished.</summary>
    public sealed record Completed(string RequestHash, StoredResponse Response) : IdempotencySlot;
}

public interface IIdempotencyStore
{
    /// <summary>
    /// Claims the key under <paramref name="recordId"/> with a short lease, or reports who holds
    /// it. The claim is committed immediately so parallel requests can see it.
    /// </summary>
    Task<IdempotencySlot> AcquireAsync(
        Guid recordId, IdempotencyScope scope, string requestHash, CancellationToken cancellationToken);

    /// <summary>
    /// Stores the response as part of the current transaction. Returns false when this record no
    /// longer holds the key because its lease ran out and another request took over.
    /// </summary>
    Task<bool> CompleteAsync(Guid recordId, StoredResponse response, CancellationToken cancellationToken);

    /// <summary>Frees the key if the record is still in progress. Never throws.</summary>
    Task ReleaseAsync(Guid recordId);
}
