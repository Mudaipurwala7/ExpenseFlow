using ExpenseFlow.Domain.Enums;

namespace ExpenseFlow.Application.Expenses;

/// <summary>Claim as shown in list views.</summary>
public sealed record ExpenseClaimSummaryDto
{
    public Guid Id { get; init; }
    public required string ReferenceNumber { get; init; }
    public required string Title { get; init; }
    public ExpenseStatus Status { get; init; }
    public decimal TotalAmount { get; init; }
    public required string Currency { get; init; }
    public Guid DepartmentId { get; init; }
    public required string DepartmentName { get; init; }
    public required string SubmittedByName { get; init; }
    public DateTime CreatedAtUtc { get; init; }
}

/// <summary>Full claim with line items and audit trail.</summary>
public sealed record ExpenseClaimDetailDto
{
    public Guid Id { get; init; }
    public required string ReferenceNumber { get; init; }
    public required string Title { get; init; }
    public ExpenseStatus Status { get; init; }

    /// <summary>Sum of the line item amounts, computed by the server.</summary>
    public decimal TotalAmount { get; init; }
    public required string Currency { get; init; }
    public DateTime CreatedAtUtc { get; init; }
    public DateTime UpdatedAtUtc { get; init; }

    /// <summary>Concurrency token (base64). Changes every time the claim row is updated.</summary>
    public required byte[] RowVersion { get; init; }
    public required DepartmentDto Department { get; init; }
    public required UserDto SubmittedBy { get; init; }
    public required IReadOnlyList<ExpenseLineItemDto> LineItems { get; init; }

    /// <summary>Status transitions, oldest first.</summary>
    public required IReadOnlyList<AuditLogDto> AuditTrail { get; init; }
}

public sealed record DepartmentDto(Guid Id, string Name, string Code);

public sealed record UserDto(Guid Id, string FullName, string Email);

public sealed record ExpenseLineItemDto(
    Guid Id,
    ExpenseCategory Category,
    string Description,
    decimal Amount,
    DateOnly ExpenseDate);

public sealed record AuditLogDto(
    Guid Id,
    ExpenseStatus FromStatus,
    ExpenseStatus ToStatus,
    Guid ActorUserId,
    string ActorName,
    string? Comment,
    DateTime CreatedAtUtc);
