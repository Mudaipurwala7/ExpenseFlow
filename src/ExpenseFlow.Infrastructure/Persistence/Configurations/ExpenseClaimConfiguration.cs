using ExpenseFlow.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ExpenseFlow.Infrastructure.Persistence.Configurations;

internal sealed class ExpenseClaimConfiguration : IEntityTypeConfiguration<ExpenseClaim>
{
    public void Configure(EntityTypeBuilder<ExpenseClaim> builder)
    {
        builder.ToTable("ExpenseClaims", t =>
            t.HasCheckConstraint("CK_ExpenseClaims_TotalAmount_NonNegative", "[TotalAmount] >= 0"));

        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.Property(c => c.ReferenceNumber).HasMaxLength(20).IsRequired();
        builder.Property(c => c.Title).HasMaxLength(200).IsRequired();
        builder.Property(c => c.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(c => c.TotalAmount).HasPrecision(18, 2);
        builder.Property(c => c.Currency).HasColumnType("char(3)").IsRequired();
        builder.Property(c => c.RowVersion).IsRowVersion();
        builder.Ignore(c => c.DomainEvents);

        builder.HasIndex(c => c.ReferenceNumber).IsUnique().HasDatabaseName("UX_ExpenseClaims_ReferenceNumber");

        // Serves the list endpoint: filter by department and/or status, newest first.
        builder.HasIndex(c => new { c.DepartmentId, c.Status, c.CreatedAtUtc })
            .HasDatabaseName("IX_ExpenseClaims_DepartmentId_Status_CreatedAtUtc");

        builder.HasIndex(c => c.SubmittedByUserId).HasDatabaseName("IX_ExpenseClaims_SubmittedByUserId");

        // Restrict on both: SQL Server rejects multiple cascade paths, and users or
        // departments with claims must not be deletable anyway.
        builder.HasOne(c => c.SubmittedByUser)
            .WithMany()
            .HasForeignKey(c => c.SubmittedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(c => c.Department)
            .WithMany()
            .HasForeignKey(c => c.DepartmentId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(c => c.LineItems)
            .WithOne()
            .HasForeignKey(i => i.ExpenseClaimId)
            .OnDelete(DeleteBehavior.Cascade);

        // Audit rows are evidence: a claim that has them cannot be deleted.
        builder.HasMany(c => c.AuditLogs)
            .WithOne()
            .HasForeignKey(a => a.ExpenseClaimId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Navigation(c => c.LineItems).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.Navigation(c => c.AuditLogs).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}
