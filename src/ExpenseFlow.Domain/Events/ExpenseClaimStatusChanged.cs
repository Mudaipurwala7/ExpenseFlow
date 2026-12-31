using ExpenseFlow.Domain.Enums;

namespace ExpenseFlow.Domain.Events;

/// <summary>A claim moved to a new status, including its first move from Draft to Submitted.</summary>
public sealed record ExpenseClaimStatusChanged(
    Guid ClaimId,
    string ReferenceNumber,
    ExpenseStatus FromStatus,
    ExpenseStatus Status,
    Guid ActorUserId,
    Guid SubmittedByUserId,
    Guid DepartmentId,
    decimal TotalAmount,
    string Currency,
    DateTime OccurredAtUtc);
