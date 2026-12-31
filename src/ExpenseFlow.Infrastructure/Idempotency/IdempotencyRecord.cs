using ExpenseFlow.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ExpenseFlow.Infrastructure.Idempotency;

public enum IdempotencyStatus
{
    InProgress = 0,
    Completed = 1,
}

/// <summary>One use of an idempotency key and, once completed, the response to replay.</summary>
public sealed class IdempotencyRecord
{
    public Guid Id { get; init; }
    public Guid UserId { get; init; }
    public required string RouteKey { get; init; }
    public required string IdempotencyKey { get; init; }
    public required string RequestHash { get; init; }
    public IdempotencyStatus Status { get; init; }
    public int? ResponseStatusCode { get; init; }
    public string? ResponseLocation { get; init; }
    public string? ResponseBody { get; init; }
    public DateTime CreatedAtUtc { get; init; }

    /// <summary>End of the lease while in progress; end of the replay window once completed.</summary>
    public DateTime ExpiresAtUtc { get; init; }
}

internal sealed class IdempotencyRecordConfiguration : IEntityTypeConfiguration<IdempotencyRecord>
{
    public void Configure(EntityTypeBuilder<IdempotencyRecord> builder)
    {
        builder.ToTable("IdempotencyRecords");

        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.RouteKey).HasMaxLength(100).IsRequired();

        // The database collation ignores case; keys are opaque and must match exactly.
        builder.Property(r => r.IdempotencyKey).HasMaxLength(128).UseCollation("Latin1_General_100_BIN2").IsRequired();
        builder.Property(r => r.RequestHash).HasColumnType("char(64)").IsRequired();
        builder.Property(r => r.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(r => r.ResponseLocation).HasMaxLength(500);

        builder.HasIndex(r => new { r.UserId, r.RouteKey, r.IdempotencyKey })
            .IsUnique()
            .HasDatabaseName("UX_IdempotencyRecords_UserId_RouteKey_IdempotencyKey");
        builder.HasIndex(r => r.ExpiresAtUtc).HasDatabaseName("IX_IdempotencyRecords_ExpiresAtUtc");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(r => r.UserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
