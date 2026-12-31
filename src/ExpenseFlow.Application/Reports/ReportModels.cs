using ExpenseFlow.Domain.Enums;

namespace ExpenseFlow.Application.Reports;

/// <summary>Parameters of the department spend report.</summary>
public sealed record DepartmentSpendQuery
{
    /// <summary>Calendar year (UTC), 2000 to 2100. Required.</summary>
    public int? Year { get; init; }

    /// <summary>Calendar month (UTC), 1 to 12. Required.</summary>
    public int? Month { get; init; }

    /// <summary>Limits the report to one department. Managers can only use their own.</summary>
    public Guid? DepartmentId { get; init; }

    /// <summary>Limits the report to one 3-letter currency, e.g. <c>USD</c>.</summary>
    public string? Currency { get; init; }
}

/// <summary>Parameters of the aging approval queue.</summary>
public sealed record AgingQueueQuery
{
    /// <summary>Limits the queue to one department. Managers can only use their own.</summary>
    public Guid? DepartmentId { get; init; }

    /// <summary>Only <c>Submitted</c> or <c>ManagerApproved</c>. Omit for both.</summary>
    public ExpenseStatus? Status { get; init; }
}

/// <summary>Spend per department and currency for one month.</summary>
public sealed record DepartmentSpendReport(int Year, int Month, IReadOnlyList<DepartmentSpendRow> Departments);

/// <summary>
/// Totals of one department in one currency. A department has one row per currency used that
/// month, plus one in its budget currency even without claims. Currencies are never added up.
/// </summary>
public sealed record DepartmentSpendRow
{
    public Guid DepartmentId { get; init; }
    public required string DepartmentCode { get; init; }
    public required string DepartmentName { get; init; }
    public decimal MonthlyBudget { get; init; }

    /// <summary>Currency of <c>monthlyBudget</c>.</summary>
    public required string BudgetCurrency { get; init; }

    /// <summary>Currency of the spend figures in this row.</summary>
    public required string Currency { get; init; }

    /// <summary>Finance-approved claims.</summary>
    public decimal ApprovedSpend { get; init; }

    /// <summary>Submitted and manager-approved claims.</summary>
    public decimal PendingSpend { get; init; }
    public decimal RejectedSpend { get; init; }

    /// <summary>Budget minus approved spend. Null when the row is not in the budget currency.</summary>
    public decimal? RemainingBudget { get; init; }

    /// <summary>Approved spend as a percentage of the budget. Null when not comparable.</summary>
    public decimal? BudgetUtilizationPct { get; init; }
    public int ApprovedCount { get; init; }
    public int PendingCount { get; init; }
    public int RejectedCount { get; init; }
}

/// <summary>Claims waiting for approval, oldest first.</summary>
public sealed record AgingQueueReport(DateTime AsOfUtc, int TotalCount, IReadOnlyList<AgingQueueRow> Claims);

/// <summary>One waiting claim.</summary>
public sealed record AgingQueueRow
{
    public Guid ClaimId { get; init; }
    public required string ReferenceNumber { get; init; }
    public required string Title { get; init; }
    public ExpenseStatus Status { get; init; }
    public decimal TotalAmount { get; init; }
    public required string Currency { get; init; }
    public Guid DepartmentId { get; init; }
    public required string DepartmentCode { get; init; }
    public required string DepartmentName { get; init; }
    public required string SubmittedByName { get; init; }
    public DateTime CreatedAtUtc { get; init; }

    /// <summary>Position within the department's queue; 1 has waited longest.</summary>
    public long DepartmentQueuePosition { get; init; }

    /// <summary>Total waiting in the same department and currency.</summary>
    public decimal DepartmentCurrencyTotal { get; init; }

    /// <summary>Number of claims in the whole report.</summary>
    public int TotalQueueCount { get; init; }

    /// <summary>Full hours since the claim was created.</summary>
    public int AgeHours { get; init; }

    /// <summary>Full days since the claim was created.</summary>
    public int AgeDays { get; init; }

    /// <summary><c>0-24h</c>, <c>1-3d</c>, <c>3-7d</c> or <c>7d+</c>.</summary>
    public required string AgingBucket { get; init; }
}
