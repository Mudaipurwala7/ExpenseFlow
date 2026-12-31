using ExpenseFlow.Application.Abstractions;
using ExpenseFlow.Application.Common;
using ExpenseFlow.Domain.Entities;

namespace ExpenseFlow.Application.Expenses;

public interface IExpenseClaimService
{
    Task<Result<ExpenseClaimDetailDto>> CreateAsync(CreateExpenseClaimRequest request, CancellationToken cancellationToken = default);

    Task<PagedResult<ExpenseClaimSummaryDto>> ListAsync(ExpenseListQuery query, CancellationToken cancellationToken = default);

    Task<Result<ExpenseClaimDetailDto>> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
}

public sealed class ExpenseClaimService(
    IExpenseClaimRepository claims,
    IExpenseClaimReadStore readStore,
    IUserRepository users,
    IReferenceNumberGenerator referenceNumbers,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : IExpenseClaimService
{
    public async Task<Result<ExpenseClaimDetailDto>> CreateAsync(
        CreateExpenseClaimRequest request,
        CancellationToken cancellationToken = default)
    {
        var utcNow = timeProvider.GetUtcNow().UtcDateTime;

        var errors = CreateExpenseClaimValidator.Validate(request, DateOnly.FromDateTime(utcNow));
        if (errors.Count > 0)
        {
            return Error.Validation(errors);
        }

        var submitter = await users.GetByIdAsync(request.SubmittedByUserId, cancellationToken);
        if (submitter is null)
        {
            return Error.Validation("submittedByUserId", "No user exists with this id.");
        }

        var lineItems = request.LineItems!
            .Select(i => new NewLineItem(i.Category!.Value, i.Description!, i.Amount, i.ExpenseDate!.Value))
            .ToArray();

        var referenceNumber = await referenceNumbers.NextAsync(cancellationToken);

        // The department comes from the submitter and the total from the line items;
        // neither is accepted from the client.
        var claim = ExpenseClaim.Submit(
            referenceNumber,
            submitter.Id,
            submitter.DepartmentId,
            request.Title!,
            request.Currency!,
            lineItems,
            utcNow);

        claims.Add(claim);

        // Claim, line items and the initial audit row are written by one SaveChanges call,
        // which EF Core wraps in a single database transaction.
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var created = await readStore.GetDetailAsync(claim.Id, cancellationToken);
        return created!;
    }

    public Task<PagedResult<ExpenseClaimSummaryDto>> ListAsync(
        ExpenseListQuery query,
        CancellationToken cancellationToken = default)
    {
        var page = Math.Max(query.Page, 1);
        var pageSize = Math.Clamp(query.PageSize, 1, ExpenseListQuery.MaxPageSize);

        return readStore.ListAsync(query.Status, query.DepartmentId, page, pageSize, cancellationToken);
    }

    public async Task<Result<ExpenseClaimDetailDto>> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var claim = await readStore.GetDetailAsync(id, cancellationToken);
        return claim is null
            ? Error.NotFound("expense_claim_not_found", $"Expense claim '{id}' was not found.")
            : claim;
    }
}
