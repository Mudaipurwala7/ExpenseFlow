using ExpenseFlow.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ExpenseFlow.Infrastructure.Persistence.Configurations;

internal sealed class DepartmentConfiguration : IEntityTypeConfiguration<Department>
{
    public void Configure(EntityTypeBuilder<Department> builder)
    {
        builder.ToTable("Departments", t =>
            t.HasCheckConstraint("CK_Departments_MonthlyBudget_NonNegative", "[MonthlyBudget] >= 0"));

        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).ValueGeneratedNever();
        builder.Property(d => d.Name).HasMaxLength(100).IsRequired();
        builder.Property(d => d.Code).HasMaxLength(20).IsRequired();
        builder.Property(d => d.MonthlyBudget).HasPrecision(18, 2);
        builder.Property(d => d.BudgetCurrency).HasColumnType("char(3)").HasDefaultValue("USD").IsRequired();

        builder.HasIndex(d => d.Code).IsUnique().HasDatabaseName("UX_Departments_Code");
    }
}
