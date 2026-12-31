using System.Collections.Concurrent;
using ExpenseFlow.Application.BackgroundWork;

namespace ExpenseFlow.IntegrationTests.Infrastructure;

/// <summary>
/// The application's clock. Runs normally until a test freezes or moves it. Access tokens are
/// validated against the real clock, so get a client before moving this one.
/// </summary>
public sealed class TestClock : TimeProvider
{
    private DateTimeOffset? _frozenAt;

    public override DateTimeOffset GetUtcNow() => _frozenAt ?? base.GetUtcNow();

    public DateTime UtcNow => GetUtcNow().UtcDateTime;

    /// <summary>Stops the clock at the current second.</summary>
    public DateTime Freeze()
    {
        var now = base.GetUtcNow();
        _frozenAt = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));
        return UtcNow;
    }

    public void Advance(TimeSpan by) => _frozenAt = GetUtcNow() + by;

    public void Reset() => _frozenAt = null;
}

/// <summary>Records deliveries. A test can replace the behaviour to fail or hang.</summary>
public sealed class FakeDispatcher : IOutboxMessageDispatcher
{
    private readonly ConcurrentQueue<OutboxDelivery> _attempts = new();

    public Func<OutboxDelivery, CancellationToken, Task> Behavior { get; set; } = Succeed;

    /// <summary>Every attempt, including failed ones.</summary>
    public IReadOnlyList<OutboxDelivery> Attempts => [.. _attempts];

    public Task DispatchAsync(OutboxDelivery message, CancellationToken cancellationToken)
    {
        _attempts.Enqueue(message);
        return Behavior(message, cancellationToken);
    }

    public void Reset()
    {
        _attempts.Clear();
        Behavior = Succeed;
    }

    private static Task Succeed(OutboxDelivery message, CancellationToken cancellationToken) => Task.CompletedTask;
}
