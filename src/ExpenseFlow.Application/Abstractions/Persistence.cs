using ExpenseFlow.Application.Common;
using ExpenseFlow.Application.Expenses;
using ExpenseFlow.Domain.Entities;
using ExpenseFlow.Domain.Enums;

namespace ExpenseFlow.Application.Abstractions;

/// <summary>Commits everything tracked in the current scope as one database transaction.</summary>
public interface IUnitOfWork
{
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}

public interface IExpenseClaimRepository
{
    void Add(ExpenseClaim claim);
}

public interface IUserRepository
{
    Task<User?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
}

/// <summary>Issues unique, human-readable claim numbers such as <c>EXP-2026-0001</c>.</summary>
public interface IReferenceNumberGenerator
{
    Task<string> NextAsync(CancellationToken cancellationToken = default);
}

/// <summary>Read side: no-tracking queries projected straight to DTOs.</summary>
public interface IExpenseClaimReadStore
{
    Task<PagedResult<ExpenseClaimSummaryDto>> ListAsync(
        ExpenseStatus? status,
        Guid? departmentId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<ExpenseClaimDetailDto?> GetDetailAsync(Guid id, CancellationToken cancellationToken = default);
}
