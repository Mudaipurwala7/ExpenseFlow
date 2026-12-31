using ExpenseFlow.Application.Abstractions;
using ExpenseFlow.Application.Common;
using ExpenseFlow.Application.Idempotency;
using ExpenseFlow.Domain.Entities;
using FluentValidation;

namespace ExpenseFlow.Application.Expenses;

public interface IExpenseClaimService
{
    Task<Result<ExpenseClaimDetailDto>> CreateAsync(CreateExpenseClaimRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates a claim at most once per key. A repeated request gets the first response again.
    /// </summary>
    /// <param name="request">The claim to create.</param>
    /// <param name="idempotencyKey">A key accepted by <see cref="IdempotencyKey.Parse"/>.</param>
    /// <param name="render">Turns the created claim into the HTTP response to send and store.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    Task<Result<IdempotentResponse>> CreateIdempotentAsync(
        CreateExpenseClaimRequest request,
        string idempotencyKey,
        Func<ExpenseClaimDetailDto, StoredResponse> render,
        CancellationToken cancellationToken = default);

    Task<PagedResult<ExpenseClaimSummaryDto>> ListAsync(ExpenseListQuery query, CancellationToken cancellationToken = default);

    Task<Result<ExpenseClaimDetailDto>> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task<Result<ExpenseClaimDetailDto>> ManagerApproveAsync(Guid id, ApproveClaimRequest request, CancellationToken cancellationToken = default);

    Task<Result<ExpenseClaimDetailDto>> FinanceApproveAsync(Guid id, ApproveClaimRequest request, CancellationToken cancellationToken = default);

    Task<Result<ExpenseClaimDetailDto>> RejectAsync(Guid id, RejectClaimRequest request, CancellationToken cancellationToken = default);
}

public sealed class ExpenseClaimService(
    IExpenseClaimRepository claims,
    IExpenseClaimReadStore readStore,
    IUserRepository users,
    ICurrentUser currentUser,
    IReferenceNumberGenerator referenceNumbers,
    IUnitOfWork unitOfWork,
    IdempotencyExecutor idempotency,
    IValidator<CreateExpenseClaimRequest> createValidator,
    IValidator<ApproveClaimRequest> approveValidator,
    IValidator<RejectClaimRequest> rejectValidator,
    TimeProvider timeProvider) : IExpenseClaimService
{
    private const string CreateRouteKey = "POST /api/expenses";

    private static readonly Error UnknownUser =
        Error.Unauthorized("unknown_user", "The authenticated user no longer exists.");

    private DateTime UtcNow => timeProvider.GetUtcNow().UtcDateTime;

    public async Task<Result<ExpenseClaimDetailDto>> CreateAsync(
        CreateExpenseClaimRequest request,
        CancellationToken cancellationToken = default)
    {
        if (await createValidator.CheckAsync(request, cancellationToken) is { } invalid) return invalid;

        var submitter = await users.GetByIdAsync(currentUser.UserId, cancellationToken);
        if (submitter is null) return UnknownUser;

        return await CreateClaimAsync(request, submitter, cancellationToken);
    }

    public async Task<Result<IdempotentResponse>> CreateIdempotentAsync(
        CreateExpenseClaimRequest request,
        string idempotencyKey,
        Func<ExpenseClaimDetailDto, StoredResponse> render,
        CancellationToken cancellationToken = default)
    {
        // Rejected requests must not use up the key, so these checks come before claiming it.
        if (await createValidator.CheckAsync(request, cancellationToken) is { } invalid) return invalid;

        var submitter = await users.GetByIdAsync(currentUser.UserId, cancellationToken);
        if (submitter is null) return UnknownUser;

        return await idempotency.ExecuteAsync(
            new IdempotencyScope(submitter.Id, CreateRouteKey, idempotencyKey),
            CreateExpenseRequestHash.Compute(request),
            async ct => render(await CreateClaimAsync(request, submitter, ct)),
            cancellationToken);
    }

    private async Task<ExpenseClaimDetailDto> CreateClaimAsync(
        CreateExpenseClaimRequest request,
        User submitter,
        CancellationToken cancellationToken)
    {
        var lineItems = request.LineItems!
            .Select(i => new NewLineItem(i.Category!.Value, i.Description!, i.Amount, i.ExpenseDate!.Value))
            .ToArray();

        var referenceNumber = await referenceNumbers.NextAsync(cancellationToken);

        // Submitter and department come from the authenticated user's record and the total from
        // the line items; none of them is accepted from the client.
        var claim = ExpenseClaim.Submit(
            referenceNumber,
            submitter.Id,
            submitter.DepartmentId,
            request.Title!,
            request.Currency!,
            lineItems,
            UtcNow);

        claims.Add(claim);

        // Claim, line items and the initial audit row are written by one SaveChanges call,
        // which EF Core wraps in a single database transaction.
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return (await readStore.GetDetailAsync(claim.Id, cancellationToken))!;
    }

    public Task<PagedResult<ExpenseClaimSummaryDto>> ListAsync(
        ExpenseListQuery query,
        CancellationToken cancellationToken = default)
    {
        var page = Math.Max(query.Page, 1);
        var pageSize = Math.Clamp(query.PageSize, 1, ExpenseListQuery.MaxPageSize);
        var scope = ClaimReadScope.For(currentUser.ToActor());

        return readStore.ListAsync(scope, query.Status, query.DepartmentId, page, pageSize, cancellationToken);
    }

    public async Task<Result<ExpenseClaimDetailDto>> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var claim = await readStore.GetDetailAsync(id, cancellationToken);
        if (claim is null) return ClaimNotFound(id);

        return ClaimReadScope.For(currentUser.ToActor()).Includes(claim.SubmittedBy.Id, claim.Department.Id)
            ? claim
            : Error.Forbidden("claim_out_of_scope", "You do not have access to this expense claim.");
    }

    public async Task<Result<ExpenseClaimDetailDto>> ManagerApproveAsync(
        Guid id,
        ApproveClaimRequest request,
        CancellationToken cancellationToken = default)
    {
        if (await approveValidator.CheckAsync(request, cancellationToken) is { } invalid) return invalid;

        return await TransitionAsync(
            id, request.RowVersion!, claim => claim.ManagerApprove(currentUser.ToActor(), request.Comment, UtcNow), cancellationToken);
    }

    public async Task<Result<ExpenseClaimDetailDto>> FinanceApproveAsync(
        Guid id,
        ApproveClaimRequest request,
        CancellationToken cancellationToken = default)
    {
        if (await approveValidator.CheckAsync(request, cancellationToken) is { } invalid) return invalid;

        return await TransitionAsync(
            id, request.RowVersion!, claim => claim.FinanceApprove(currentUser.ToActor(), request.Comment, UtcNow), cancellationToken);
    }

    public async Task<Result<ExpenseClaimDetailDto>> RejectAsync(
        Guid id,
        RejectClaimRequest request,
        CancellationToken cancellationToken = default)
    {
        if (await rejectValidator.CheckAsync(request, cancellationToken) is { } invalid) return invalid;

        return await TransitionAsync(
            id, request.RowVersion!, claim => claim.Reject(currentUser.ToActor(), request.Comment!, UtcNow), cancellationToken);
    }

    /// <summary>
    /// Loads the claim, applies a domain transition and saves. Rule violations and stale row
    /// versions surface as exceptions that the API's exception handler maps to 403 and 409.
    /// </summary>
    private async Task<Result<ExpenseClaimDetailDto>> TransitionAsync(
        Guid id,
        string rowVersion,
        Action<ExpenseClaim> transition,
        CancellationToken cancellationToken)
    {
        var claim = await claims.GetForUpdateAsync(id, Convert.FromBase64String(rowVersion), cancellationToken);
        if (claim is null) return ClaimNotFound(id);

        transition(claim);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return (await readStore.GetDetailAsync(id, cancellationToken))!;
    }

    private static Error ClaimNotFound(Guid id) =>
        Error.NotFound("expense_claim_not_found", $"Expense claim '{id}' was not found.");
}
