using ExpenseFlow.Domain.Enums;
using ExpenseFlow.Domain.Exceptions;

namespace ExpenseFlow.Domain.Entities;

/// <summary>Input for a line item when creating a claim.</summary>
public readonly record struct NewLineItem(
    ExpenseCategory Category,
    string Description,
    decimal Amount,
    DateOnly ExpenseDate);

public sealed class ExpenseLineItem
{
    private ExpenseLineItem() { } // EF Core

    internal ExpenseLineItem(Guid expenseClaimId, NewLineItem item)
    {
        if (item.Amount <= 0) throw new DomainException("Line item amount must be greater than zero.");
        if (string.IsNullOrWhiteSpace(item.Description)) throw new DomainException("Line item description is required.");
        if (!Enum.IsDefined(item.Category)) throw new DomainException("Line item category is not recognised.");

        Id = Guid.CreateVersion7();
        ExpenseClaimId = expenseClaimId;
        Category = item.Category;
        Description = item.Description.Trim();
        Amount = item.Amount;
        ExpenseDate = item.ExpenseDate;
    }

    public Guid Id { get; private set; }
    public Guid ExpenseClaimId { get; private set; }
    public ExpenseCategory Category { get; private set; }
    public string Description { get; private set; } = null!;
    public decimal Amount { get; private set; }
    public DateOnly ExpenseDate { get; private set; }
}
