using ExpenseFlow.Application.Abstractions;
using ExpenseFlow.Application.Common;
using ExpenseFlow.Application.Expenses;
using ExpenseFlow.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace ExpenseFlow.Infrastructure.Persistence;

/// <summary>
/// Read side for claims. Every query is no-tracking and projects in SQL, so only the
/// columns a DTO needs leave the database.
/// </summary>
internal sealed class ExpenseClaimReadStore(AppDbContext db) : IExpenseClaimReadStore
{
    public async Task<PagedResult<ExpenseClaimSummaryDto>> ListAsync(
        ClaimReadScope scope,
        ExpenseStatus? status,
        Guid? departmentId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var query = db.ExpenseClaims.AsNoTracking();

        // Authorization first: what the caller may see, then the filters they asked for.
        if (scope.SubmittedByUserId is { } submitterId) query = query.Where(c => c.SubmittedByUserId == submitterId);
        if (scope.DepartmentId is { } scopedDepartmentId) query = query.Where(c => c.DepartmentId == scopedDepartmentId);

        if (departmentId is not null) query = query.Where(c => c.DepartmentId == departmentId);
        if (status is not null) query = query.Where(c => c.Status == status);

        var totalCount = await query.CountAsync(cancellationToken);

        var items = await query
            .OrderByDescending(c => c.CreatedAtUtc)
            .ThenBy(c => c.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(c => new ExpenseClaimSummaryDto
            {
                Id = c.Id,
                ReferenceNumber = c.ReferenceNumber,
                Title = c.Title,
                Status = c.Status,
                TotalAmount = c.TotalAmount,
                Currency = c.Currency,
                DepartmentId = c.DepartmentId,
                DepartmentName = c.Department.Name,
                SubmittedByName = c.SubmittedByUser.FullName,
                CreatedAtUtc = c.CreatedAtUtc,
            })
            .ToListAsync(cancellationToken);

        return new PagedResult<ExpenseClaimSummaryDto>(items, page, pageSize, totalCount);
    }

    public Task<ExpenseClaimDetailDto?> GetDetailAsync(Guid id, CancellationToken cancellationToken = default) =>
        db.ExpenseClaims
            .AsNoTracking()
            .Where(c => c.Id == id)
            .Select(c => new ExpenseClaimDetailDto
            {
                Id = c.Id,
                ReferenceNumber = c.ReferenceNumber,
                Title = c.Title,
                Status = c.Status,
                TotalAmount = c.TotalAmount,
                Currency = c.Currency,
                CreatedAtUtc = c.CreatedAtUtc,
                UpdatedAtUtc = c.UpdatedAtUtc,
                RowVersion = c.RowVersion,
                Department = new DepartmentDto(c.Department.Id, c.Department.Name, c.Department.Code),
                SubmittedBy = new UserDto(c.SubmittedByUser.Id, c.SubmittedByUser.FullName, c.SubmittedByUser.Email),
                LineItems = c.LineItems
                    .OrderBy(i => i.ExpenseDate).ThenBy(i => i.Id)
                    .Select(i => new ExpenseLineItemDto(i.Id, i.Category, i.Description, i.Amount, i.ExpenseDate))
                    .ToList(),
                AuditTrail = c.AuditLogs
                    .OrderBy(a => a.CreatedAtUtc).ThenBy(a => a.Id)
                    .Select(a => new AuditLogDto(
                        a.Id, a.FromStatus, a.ToStatus, a.ActorUserId, a.ActorUser.FullName, a.Comment, a.CreatedAtUtc))
                    .ToList(),
            })
            .AsSplitQuery()
            .FirstOrDefaultAsync(cancellationToken);
}
