using ExpenseFlow.Domain.Enums;
using ExpenseFlow.Domain.Events;
using ExpenseFlow.Domain.Exceptions;

namespace ExpenseFlow.Domain.Entities;

/// <summary>
/// Aggregate root for an expense claim. Owns its line items and audit trail and is the
/// only place where the total and the status are allowed to change.
/// </summary>
public sealed class ExpenseClaim
{
    private readonly List<ExpenseLineItem> _lineItems = [];
    private readonly List<ApprovalAuditLog> _auditLogs = [];
    private readonly List<ExpenseClaimStatusChanged> _domainEvents = [];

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

    /// <summary>Status changes not yet handed to the outbox. Not persisted with the claim.</summary>
    public IReadOnlyCollection<ExpenseClaimStatusChanged> DomainEvents => _domainEvents;

    public void ClearDomainEvents() => _domainEvents.Clear();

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

    /// <summary>
    /// Submitted → ManagerApproved. Only a manager of the claim's department, and never the submitter.
    /// </summary>
    public void ManagerApprove(Actor actor, string? comment, DateTime utcNow)
    {
        if (actor.Role != UserRole.Manager)
            throw new ForbiddenActionException("Only a manager can give manager approval.");
        EnsureSameDepartment(actor);
        EnsureNotOwnClaim(actor, "approve");
        EnsureStatus(ExpenseStatus.Submitted, ExpenseStatus.ManagerApproved);

        TransitionTo(ExpenseStatus.ManagerApproved, actor.UserId, comment, utcNow);
    }

    /// <summary>ManagerApproved → FinanceApproved. Any finance admin except the submitter.</summary>
    public void FinanceApprove(Actor actor, string? comment, DateTime utcNow)
    {
        if (actor.Role != UserRole.FinanceAdmin)
            throw new ForbiddenActionException("Only a finance admin can give finance approval.");
        EnsureNotOwnClaim(actor, "approve");
        EnsureStatus(ExpenseStatus.ManagerApproved, ExpenseStatus.FinanceApproved);

        TransitionTo(ExpenseStatus.FinanceApproved, actor.UserId, comment, utcNow);
    }

    /// <summary>
    /// Submitted or ManagerApproved → Rejected. Managers can reject submitted claims of their own
    /// department; finance admins can reject at either stage. A comment is mandatory.
    /// </summary>
    public void Reject(Actor actor, string comment, DateTime utcNow)
    {
        if (string.IsNullOrWhiteSpace(comment))
            throw new DomainException("A comment is required when rejecting a claim.");
        if (actor.Role is not (UserRole.Manager or UserRole.FinanceAdmin))
            throw new ForbiddenActionException("Only a manager or a finance admin can reject a claim.");
        if (actor.Role == UserRole.Manager) EnsureSameDepartment(actor);
        EnsureNotOwnClaim(actor, "reject");

        if (Status is not (ExpenseStatus.Submitted or ExpenseStatus.ManagerApproved))
            throw InvalidTransition(ExpenseStatus.Rejected);
        if (Status == ExpenseStatus.ManagerApproved && actor.Role == UserRole.Manager)
            throw new ForbiddenActionException("After manager approval only a finance admin can reject the claim.");

        TransitionTo(ExpenseStatus.Rejected, actor.UserId, comment, utcNow);
    }

    private void EnsureSameDepartment(Actor actor)
    {
        if (actor.DepartmentId != DepartmentId)
            throw new ForbiddenActionException("The claim belongs to another department.");
    }

    private void EnsureNotOwnClaim(Actor actor, string verb)
    {
        if (actor.UserId == SubmittedByUserId)
            throw new ForbiddenActionException($"You cannot {verb} your own claim.");
    }

    private void EnsureStatus(ExpenseStatus required, ExpenseStatus next)
    {
        if (Status != required) throw InvalidTransition(next);
    }

    private InvalidStateTransitionException InvalidTransition(ExpenseStatus next) =>
        new($"A claim cannot move from {Status} to {next}.");

    private void TransitionTo(ExpenseStatus next, Guid actorUserId, string? comment, DateTime utcNow)
    {
        _auditLogs.Add(new ApprovalAuditLog(Id, actorUserId, Status, next, comment, utcNow));
        _domainEvents.Add(new ExpenseClaimStatusChanged(
            Id, ReferenceNumber, Status, next, actorUserId, SubmittedByUserId, DepartmentId, TotalAmount, Currency, utcNow));
        Status = next;
        UpdatedAtUtc = utcNow;
    }
}
