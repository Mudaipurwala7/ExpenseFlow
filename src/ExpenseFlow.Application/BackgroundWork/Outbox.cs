namespace ExpenseFlow.Application.BackgroundWork;

/// <summary>Event types written to the outbox. Consumers depend on these exact names.</summary>
public static class OutboxEventTypes
{
    public const string ExpenseClaimSubmitted = nameof(ExpenseClaimSubmitted);
    public const string ExpenseClaimManagerApproved = nameof(ExpenseClaimManagerApproved);
    public const string ExpenseClaimFinanceApproved = nameof(ExpenseClaimFinanceApproved);
    public const string ExpenseClaimRejected = nameof(ExpenseClaimRejected);
}

/// <summary>One delivery attempt of an outbox message.</summary>
/// <param name="Id">Stays the same across retries, so consumers can use it to drop duplicates.</param>
/// <param name="EventType">One of <see cref="OutboxEventTypes"/>.</param>
/// <param name="AggregateId">The claim the event is about.</param>
/// <param name="Payload">JSON.</param>
/// <param name="OccurredAtUtc">When the event happened, not when it is delivered.</param>
/// <param name="AttemptCount">1 for the first attempt.</param>
public sealed record OutboxDelivery(
    Guid Id,
    string EventType,
    Guid AggregateId,
    string Payload,
    DateTime OccurredAtUtc,
    int AttemptCount);

/// <summary>
/// Delivers one message to the outside world. Returning means delivered; throwing means retry.
/// Delivery is at least once: the same message can arrive again after a crash or a timeout.
/// </summary>
public interface IOutboxMessageDispatcher
{
    Task DispatchAsync(OutboxDelivery message, CancellationToken cancellationToken);
}

public interface IOutboxBatchProcessor
{
    /// <summary>Claims and delivers one batch of due messages.</summary>
    /// <returns>The number of messages claimed, whether or not their delivery succeeded.</returns>
    Task<int> ProcessNextBatchAsync(CancellationToken cancellationToken);
}
