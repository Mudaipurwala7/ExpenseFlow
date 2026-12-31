using ExpenseFlow.Domain.Exceptions;

namespace ExpenseFlow.Domain.Entities;

public sealed class Department
{
    private Department() { } // EF Core

    public Department(Guid id, string name, string code, decimal monthlyBudget)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new DomainException("Department name is required.");
        if (string.IsNullOrWhiteSpace(code)) throw new DomainException("Department code is required.");
        if (monthlyBudget < 0) throw new DomainException("Monthly budget cannot be negative.");

        Id = id;
        Name = name.Trim();
        Code = code.Trim().ToUpperInvariant();
        MonthlyBudget = monthlyBudget;
    }

    public Guid Id { get; private set; }
    public string Name { get; private set; } = null!;
    public string Code { get; private set; } = null!;
    public decimal MonthlyBudget { get; private set; }
}
