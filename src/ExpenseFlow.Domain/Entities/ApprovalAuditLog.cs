using ExpenseFlow.Domain.Enums;

namespace ExpenseFlow.Domain.Entities;

/// <summary>Immutable record of one status transition on a claim.</summary>
public sealed class ApprovalAuditLog
{
    private ApprovalAuditLog() { } // EF Core

    internal ApprovalAuditLog(
        Guid expenseClaimId,
        Guid actorUserId,
        ExpenseStatus fromStatus,
        ExpenseStatus toStatus,
        string? comment,
        DateTime createdAtUtc)
    {
        Id = Guid.CreateVersion7();
        ExpenseClaimId = expenseClaimId;
        ActorUserId = actorUserId;
        FromStatus = fromStatus;
        ToStatus = toStatus;
        Comment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
        CreatedAtUtc = createdAtUtc;
    }

    public Guid Id { get; private set; }
    public Guid ExpenseClaimId { get; private set; }
    public Guid ActorUserId { get; private set; }
    public User ActorUser { get; private set; } = null!;
    public ExpenseStatus FromStatus { get; private set; }
    public ExpenseStatus ToStatus { get; private set; }
    public string? Comment { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
}
