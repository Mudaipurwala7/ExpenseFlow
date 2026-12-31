using ExpenseFlow.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ExpenseFlow.Infrastructure.Persistence.Configurations;

internal sealed class ApprovalAuditLogConfiguration : IEntityTypeConfiguration<ApprovalAuditLog>
{
    public void Configure(EntityTypeBuilder<ApprovalAuditLog> builder)
    {
        builder.ToTable("ApprovalAuditLogs");

        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.FromStatus).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(a => a.ToStatus).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(a => a.Comment).HasMaxLength(1000);

        builder.HasIndex(a => new { a.ExpenseClaimId, a.CreatedAtUtc })
            .HasDatabaseName("IX_ApprovalAuditLogs_ExpenseClaimId_CreatedAtUtc");
        builder.HasIndex(a => a.ActorUserId).HasDatabaseName("IX_ApprovalAuditLogs_ActorUserId");

        builder.HasOne(a => a.ActorUser)
            .WithMany()
            .HasForeignKey(a => a.ActorUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
