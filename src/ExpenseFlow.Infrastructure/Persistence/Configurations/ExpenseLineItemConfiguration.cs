using ExpenseFlow.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ExpenseFlow.Infrastructure.Persistence.Configurations;

internal sealed class ExpenseLineItemConfiguration : IEntityTypeConfiguration<ExpenseLineItem>
{
    public void Configure(EntityTypeBuilder<ExpenseLineItem> builder)
    {
        builder.ToTable("ExpenseLineItems", t =>
            t.HasCheckConstraint("CK_ExpenseLineItems_Amount_Positive", "[Amount] > 0"));

        builder.HasKey(i => i.Id);
        builder.Property(i => i.Id).ValueGeneratedNever();
        builder.Property(i => i.Category).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(i => i.Description).HasMaxLength(500).IsRequired();
        builder.Property(i => i.Amount).HasPrecision(18, 2);
        builder.Property(i => i.ExpenseDate).HasColumnType("date");

        builder.HasIndex(i => i.ExpenseClaimId).HasDatabaseName("IX_ExpenseLineItems_ExpenseClaimId");
    }
}
