using ExpenseFlow.Application.Common;
using ExpenseFlow.Application.Expenses;
using ExpenseFlow.Domain.Entities;
using ExpenseFlow.Domain.Enums;

namespace ExpenseFlow.Application.Abstractions;

/// <summary>Commits everything tracked in the current scope as one database transaction.</summary>
public interface IUnitOfWork
{
    /// <exception cref="ConcurrencyConflictException">A saved row was changed in the meantime.</exception>
    Task SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs several saves in one database transaction. Commits when the operation returns and
    /// rolls everything back when it throws.
    /// </summary>
    Task<T> ExecuteInTransactionAsync<T>(
        Func<CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken = default);
}

public interface IExpenseClaimRepository
{
    void Add(ExpenseClaim claim);

    /// <summary>
    /// Loads a claim for modification. Saving fails with a <see cref="ConcurrencyConflictException"/>
    /// unless the row still has <paramref name="expectedRowVersion"/>.
    /// </summary>
    Task<ExpenseClaim?> GetForUpdateAsync(Guid id, byte[] expectedRowVersion, CancellationToken cancellationToken = default);
}

public interface IUserRepository
{
    Task<User?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task<User?> GetByEmailAsync(string email, CancellationToken cancellationToken = default);
}

public interface IRefreshTokenRepository
{
    void Add(RefreshToken token);

    Task<RefreshToken?> GetByHashAsync(string tokenHash, CancellationToken cancellationToken = default);

    /// <summary>
    /// Immediately revokes every active token of a family with a set-based update. Discards any
    /// pending tracked changes first, so it is safe to call after a concurrency conflict.
    /// </summary>
    /// <returns>The number of tokens revoked.</returns>
    Task<int> RevokeFamilyAsync(
        Guid tokenFamilyId,
        RefreshTokenRevocationReason reason,
        DateTime utcNow,
        CancellationToken cancellationToken = default);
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
        ClaimReadScope scope,
        ExpenseStatus? status,
        Guid? departmentId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<ExpenseClaimDetailDto?> GetDetailAsync(Guid id, CancellationToken cancellationToken = default);
}
