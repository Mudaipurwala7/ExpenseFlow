using System.Text.Json;
using System.Text.Json.Serialization;
using ExpenseFlow.Application.BackgroundWork;
using ExpenseFlow.Domain.Enums;
using ExpenseFlow.Domain.Events;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ExpenseFlow.Infrastructure.Outbox;

/// <summary>
/// An event waiting to be delivered, saved in the same transaction as the change it describes.
/// It is pending while both <see cref="ProcessedAtUtc"/> and <see cref="DeadLetteredAtUtc"/> are null.
/// </summary>
public sealed class OutboxMessage
{
    public const int MaxErrorLength = 2000;

    private static readonly JsonSerializerOptions PayloadJson = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false) },
    };

    public Guid Id { get; init; }
    public required string EventType { get; init; }
    public Guid AggregateId { get; init; }
    public required string Payload { get; init; }
    public DateTime OccurredAtUtc { get; init; }
    public DateTime? ProcessedAtUtc { get; init; }

    /// <summary>Delivery attempts started. Counted when claimed, so attempts that crash count too.</summary>
    public int AttemptCount { get; init; }

    /// <summary>When the message is due. While an attempt is running, the end of its lease.</summary>
    public DateTime NextAttemptAtUtc { get; init; }
    public DateTime? DeadLetteredAtUtc { get; init; }
    public string? LastError { get; init; }

    public static OutboxMessage From(ExpenseClaimStatusChanged domainEvent) => new()
    {
        Id = Guid.CreateVersion7(),
        EventType = EventTypeFor(domainEvent.Status),
        AggregateId = domainEvent.ClaimId,
        Payload = JsonSerializer.Serialize(domainEvent, PayloadJson),
        OccurredAtUtc = domainEvent.OccurredAtUtc,
        NextAttemptAtUtc = domainEvent.OccurredAtUtc,
    };

    private static string EventTypeFor(ExpenseStatus status) => status switch
    {
        ExpenseStatus.Submitted => OutboxEventTypes.ExpenseClaimSubmitted,
        ExpenseStatus.ManagerApproved => OutboxEventTypes.ExpenseClaimManagerApproved,
        ExpenseStatus.FinanceApproved => OutboxEventTypes.ExpenseClaimFinanceApproved,
        ExpenseStatus.Rejected => OutboxEventTypes.ExpenseClaimRejected,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "No outbox event exists for this status."),
    };
}

internal sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.ToTable("OutboxMessages");

        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).ValueGeneratedNever();
        builder.Property(m => m.EventType).HasMaxLength(100).IsRequired();
        builder.Property(m => m.Payload).IsRequired();
        builder.Property(m => m.AttemptCount).HasDefaultValue(0).ValueGeneratedNever();
        builder.Property(m => m.LastError).HasMaxLength(OutboxMessage.MaxErrorLength);

        // No foreign key on AggregateId: the outbox may carry events of other aggregates later.
        builder.HasIndex(m => m.AggregateId).HasDatabaseName("IX_OutboxMessages_AggregateId");

        // Polling: holds only pending rows, so it stays small however long the history gets.
        builder.HasIndex(m => new { m.NextAttemptAtUtc, m.OccurredAtUtc })
            .HasFilter("[ProcessedAtUtc] IS NULL AND [DeadLetteredAtUtc] IS NULL")
            .HasDatabaseName("IX_OutboxMessages_Pending");

        // Cleanup of delivered messages.
        builder.HasIndex(m => m.ProcessedAtUtc)
            .HasFilter("[ProcessedAtUtc] IS NOT NULL")
            .HasDatabaseName("IX_OutboxMessages_ProcessedAtUtc");
    }
}
