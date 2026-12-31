using ExpenseFlow.Domain.Enums;
using ExpenseFlow.Domain.Exceptions;

namespace ExpenseFlow.Domain.Entities;

/// <summary>
/// Aggregate root for an expense claim. Owns its line items and audit trail and is the
/// only place where the total and the status are allowed to change.
/// </summary>
public sealed class ExpenseClaim
{
    private static readonly Dictionary<ExpenseStatus, ExpenseStatus[]> AllowedTransitions = new()
    {
        [ExpenseStatus.Draft] = [ExpenseStatus.Submitted],
        [ExpenseStatus.Submitted] = [ExpenseStatus.ManagerApproved, ExpenseStatus.Rejected],
        [ExpenseStatus.ManagerApproved] = [ExpenseStatus.FinanceApproved, ExpenseStatus.Rejected],
        [ExpenseStatus.FinanceApproved] = [],
        [ExpenseStatus.Rejected] = [],
    };

    private readonly List<ExpenseLineItem> _lineItems = [];
    private readonly List<ApprovalAuditLog> _auditLogs = [];

    private ExpenseClaim() { } // EF Core

    public Guid Id { get; private set; }
    public string ReferenceNumber { get; private set; } = null!;
    public Guid SubmittedByUserId { get; private set; }
    public User SubmittedByUser { get; private set; } = null!;
    public Guid DepartmentId { get; private set; }
    public Department Department { get; private set; } = null!;
    public string Title { get; private set; } = null!;
    public ExpenseStatus Status { get; private set; }
    public decimal TotalAmount { get; private set; }
    public string Currency { get; private set; } = null!;
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    public IReadOnlyCollection<ExpenseLineItem> LineItems => _lineItems;
    public IReadOnlyCollection<ApprovalAuditLog> AuditLogs => _auditLogs;

    /// <summary>
    /// Creates a claim in <see cref="ExpenseStatus.Submitted"/> with its line items and the
    /// initial Draft → Submitted audit entry. The total is always computed here.
    /// A fixed <c>id</c> is only passed by the development seeder.
    /// </summary>
    public static ExpenseClaim Submit(
        string referenceNumber,
        Guid submittedByUserId,
        Guid departmentId,
        string title,
        string currency,
        IReadOnlyCollection<NewLineItem> lineItems,
        DateTime utcNow,
        Guid? id = null)
    {
        if (string.IsNullOrWhiteSpace(referenceNumber)) throw new DomainException("Reference number is required.");
        if (string.IsNullOrWhiteSpace(title)) throw new DomainException("Title is required.");
        if (currency is null || currency.Trim().Length != 3) throw new DomainException("Currency must be a 3-letter ISO code.");
        if (lineItems is null || lineItems.Count == 0) throw new DomainException("A claim needs at least one line item.");

        var claim = new ExpenseClaim
        {
            Id = id ?? Guid.CreateVersion7(),
            ReferenceNumber = referenceNumber,
            SubmittedByUserId = submittedByUserId,
            DepartmentId = departmentId,
            Title = title.Trim(),
            Currency = currency.Trim().ToUpperInvariant(),
            Status = ExpenseStatus.Draft,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow,
        };

        foreach (var item in lineItems)
        {
            claim._lineItems.Add(new ExpenseLineItem(claim.Id, item));
        }

        claim.TotalAmount = claim._lineItems.Sum(i => i.Amount);
        claim.TransitionTo(ExpenseStatus.Submitted, submittedByUserId, "Claim submitted.", utcNow);
        return claim;
    }

    /// <summary>Moves the claim to a new status and records who did it.</summary>
    public void TransitionTo(ExpenseStatus next, Guid actorUserId, string? comment, DateTime utcNow)
    {
        if (!AllowedTransitions[Status].Contains(next))
        {
            throw new DomainException($"A claim cannot move from {Status} to {next}.");
        }

        _auditLogs.Add(new ApprovalAuditLog(Id, actorUserId, Status, next, comment, utcNow));
        Status = next;
        UpdatedAtUtc = utcNow;
    }
}
