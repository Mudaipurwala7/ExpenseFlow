using System.ComponentModel.DataAnnotations;

namespace ExpenseFlow.Infrastructure.BackgroundWork;

/// <summary>Settings of the <c>BackgroundWorkers</c> configuration section.</summary>
public sealed class BackgroundWorkerOptions : IValidatableObject
{
    public const string SectionName = "BackgroundWorkers";

    // SQL Server starts trading row locks for a table lock at about 5,000 locks per statement.
    private const int MaxDeleteBatchSize = 4000;

    /// <summary>Turns both workers off when false. Requests still write to the outbox.</summary>
    public bool Enabled { get; init; } = true;
    public OutboxOptions Outbox { get; init; } = new();
    public CleanupOptions Cleanup { get; init; } = new();

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Outbox.BatchSize is < 1 or > 1000) yield return Invalid("Outbox:BatchSize must be between 1 and 1000.");
        if (Outbox.MaxAttempts < 1) yield return Invalid("Outbox:MaxAttempts must be at least 1.");
        if (Cleanup.BatchSize is < 1 or > MaxDeleteBatchSize)
            yield return Invalid($"Cleanup:BatchSize must be between 1 and {MaxDeleteBatchSize}.");

        (string Name, TimeSpan Value)[] durations =
        [
            ("Outbox:PollingInterval", Outbox.PollingInterval),
            ("Outbox:BaseRetryDelay", Outbox.BaseRetryDelay),
            ("Outbox:DispatchTimeout", Outbox.DispatchTimeout),
            ("Outbox:LeaseDuration", Outbox.LeaseDuration),
            ("Cleanup:Interval", Cleanup.Interval),
            ("Cleanup:RefreshTokenRetention", Cleanup.RefreshTokenRetention),
            ("Cleanup:OutboxRetention", Cleanup.OutboxRetention),
        ];
        foreach (var (name, value) in durations)
        {
            if (value <= TimeSpan.Zero) yield return Invalid($"{name} must be greater than zero.");
        }

        // Messages of a batch are delivered one after another. If the lease could run out before
        // the last one, another instance would deliver it a second time.
        if (Outbox.DispatchTimeout * Outbox.BatchSize >= Outbox.LeaseDuration)
            yield return Invalid("Outbox:LeaseDuration must be longer than BatchSize x DispatchTimeout.");
    }

    private static ValidationResult Invalid(string message) => new($"{SectionName}:{message}");
}

public sealed class OutboxOptions
{
    public TimeSpan PollingInterval { get; init; } = TimeSpan.FromSeconds(5);
    public int BatchSize { get; init; } = 20;
    public int MaxAttempts { get; init; } = 5;

    /// <summary>Wait after the first failure. Doubles with each further one.</summary>
    public TimeSpan BaseRetryDelay { get; init; } = TimeSpan.FromSeconds(30);
    public TimeSpan DispatchTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>How long a claimed message stays reserved if the instance dies.</summary>
    public TimeSpan LeaseDuration { get; init; } = TimeSpan.FromMinutes(2);
}

public sealed class CleanupOptions
{
    public TimeSpan Interval { get; init; } = TimeSpan.FromHours(1);
    public int BatchSize { get; init; } = 1000;

    /// <summary>
    /// How long expired or revoked refresh tokens are kept. The default equals the token lifetime:
    /// a rotated token is then still recognised as reused for as long as it could have been valid.
    /// </summary>
    public TimeSpan RefreshTokenRetention { get; init; } = TimeSpan.FromDays(7);

    /// <summary>How long delivered messages are kept. Dead-lettered ones are never deleted.</summary>
    public TimeSpan OutboxRetention { get; init; } = TimeSpan.FromDays(30);
}
