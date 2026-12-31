using ExpenseFlow.Application.BackgroundWork;
using Microsoft.Extensions.Logging;

namespace ExpenseFlow.Infrastructure.Outbox;

/// <summary>
/// Stands in for real delivery by writing a log entry. Register another
/// <see cref="IOutboxMessageDispatcher"/> to send email, call a webhook or use a message broker.
/// </summary>
internal sealed class LoggingOutboxDispatcher(ILogger<LoggingOutboxDispatcher> logger) : IOutboxMessageDispatcher
{
    public Task DispatchAsync(OutboxDelivery message, CancellationToken cancellationToken)
    {
        logger.LogInformation(
            "Delivered {EventType} {MessageId} for claim {AggregateId} (attempt {AttemptCount}): {Payload}",
            message.EventType, message.Id, message.AggregateId, message.AttemptCount, message.Payload);

        return Task.CompletedTask;
    }
}
