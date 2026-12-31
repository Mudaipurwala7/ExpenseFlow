namespace ExpenseFlow.Domain.Enums;

/// <summary>Lifecycle state of an expense claim.</summary>
public enum ExpenseStatus
{
    Draft = 0,
    Submitted = 1,
    ManagerApproved = 2,
    FinanceApproved = 3,
    Rejected = 4,
}
