using ExpenseFlow.Domain.Enums;

namespace ExpenseFlow.Application.Expenses;

/// <summary>Payload for submitting a new expense claim. Totals are computed by the server.</summary>
public sealed record CreateExpenseClaimRequest
{
    /// <summary>User submitting the claim. The claim is filed under this user's department.</summary>
    public Guid SubmittedByUserId { get; init; }

    /// <summary>Short description of the claim (max 200 characters).</summary>
    public string? Title { get; init; }

    /// <summary>ISO 4217 currency code, e.g. <c>USD</c>. Case-insensitive; stored upper-case.</summary>
    public string? Currency { get; init; }

    /// <summary>Individual expenses. At least one is required.</summary>
    public IReadOnlyList<CreateExpenseLineItemRequest>? LineItems { get; init; }
}

/// <summary>One expense within a claim.</summary>
public sealed record CreateExpenseLineItemRequest
{
    /// <summary>Spending category.</summary>
    public ExpenseCategory? Category { get; init; }

    /// <summary>What was bought (max 500 characters).</summary>
    public string? Description { get; init; }

    /// <summary>Amount in the claim currency. Must be positive with at most 2 decimal places.</summary>
    public decimal Amount { get; init; }

    /// <summary>Date the expense was incurred (yyyy-MM-dd). Cannot be in the future.</summary>
    public DateOnly? ExpenseDate { get; init; }
}

/// <summary>Filters and paging for the claim list.</summary>
public sealed record ExpenseListQuery
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    /// <summary>Only return claims in this status.</summary>
    public ExpenseStatus? Status { get; init; }

    /// <summary>Only return claims filed under this department.</summary>
    public Guid? DepartmentId { get; init; }

    /// <summary>1-based page number. Defaults to 1.</summary>
    public int Page { get; init; } = 1;

    /// <summary>Items per page. Defaults to 20, capped at 100.</summary>
    public int PageSize { get; init; } = DefaultPageSize;
}
