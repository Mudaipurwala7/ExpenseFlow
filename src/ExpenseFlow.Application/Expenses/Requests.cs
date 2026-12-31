using ExpenseFlow.Domain.Enums;

namespace ExpenseFlow.Application.Expenses;

/// <summary>
/// Payload for submitting a new expense claim. The submitter and department come from the
/// authenticated user, and the total is computed by the server.
/// </summary>
public sealed record CreateExpenseClaimRequest
{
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

/// <summary>Payload for approving a claim.</summary>
public sealed record ApproveClaimRequest
{
    /// <summary>The <c>rowVersion</c> last read with the claim. A stale value returns 409.</summary>
    public string? RowVersion { get; init; }

    /// <summary>Optional note for the audit trail (max 1000 characters).</summary>
    public string? Comment { get; init; }
}

/// <summary>Payload for rejecting a claim.</summary>
public sealed record RejectClaimRequest
{
    /// <summary>The <c>rowVersion</c> last read with the claim. A stale value returns 409.</summary>
    public string? RowVersion { get; init; }

    /// <summary>Reason for the rejection. Required (max 1000 characters).</summary>
    public string? Comment { get; init; }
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
