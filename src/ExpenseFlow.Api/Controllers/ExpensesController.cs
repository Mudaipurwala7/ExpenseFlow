using System.ComponentModel;
using ExpenseFlow.Api.Extensions;
using ExpenseFlow.Api.Security;
using ExpenseFlow.Application.Common;
using ExpenseFlow.Application.Expenses;
using ExpenseFlow.Application.Idempotency;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ExpenseFlow.Api.Controllers;

/// <summary>Expense claims.</summary>
[ApiController]
[Authorize]
[Route("api/expenses")]
[Tags("Expenses")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
public sealed class ExpensesController(IExpenseClaimService service, ApiJson apiJson) : ControllerBase
{
    /// <summary>Submit a new expense claim.</summary>
    /// <remarks>
    /// The submitter and department are taken from the access token's user, and the total is computed
    /// from the line items. Values sent by the client for any of these are ignored.
    /// The claim, its line items and the first audit entry are saved in a single transaction.
    ///
    /// Send an <c>Idempotency-Key</c> to make retries safe. For 24 hours, repeating the request with
    /// the same key returns the original response with <c>Idempotency-Replayed: true</c> and creates
    /// nothing. Keys are private to each user.
    /// </remarks>
    /// <param name="request">The claim to create.</param>
    /// <param name="idempotencyKey">Optional unique value for this submission, 1 to 128 characters, e.g. a UUID.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    /// <response code="201">The claim was created. The Location header points at it.</response>
    /// <response code="400">The payload or the Idempotency-Key failed validation.</response>
    /// <response code="409">A request with the same Idempotency-Key is still being processed.</response>
    /// <response code="422">The Idempotency-Key was already used with a different payload.</response>
    [HttpPost]
    [Consumes("application/json")]
    [ProducesResponseType<ExpenseClaimDetailDto>(StatusCodes.Status201Created, "application/json")]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<ActionResult<ExpenseClaimDetailDto>> Create(
        [FromBody] CreateExpenseClaimRequest request,
        [FromHeader(Name = IdempotencyKey.HeaderName)]
        [Description("Optional unique value for this submission, 1 to 128 characters, e.g. a UUID. Makes retries safe for 24 hours.")]
        string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        // Model binding turns an empty header into null and joins repeated ones, so the bound
        // value cannot tell "not sent" from "sent wrongly". The raw header can.
        if (Request.Headers.TryGetValue(IdempotencyKey.HeaderName, out var headerValues))
        {
            return await CreateIdempotentAsync(request, headerValues, cancellationToken);
        }

        var result = await service.CreateAsync(request, cancellationToken);

        return result.IsSuccess
            ? CreatedAtAction(nameof(GetById), new { id = result.Value.Id }, result.Value)
            : this.ToProblem(result.Error);
    }

    private async Task<ActionResult<ExpenseClaimDetailDto>> CreateIdempotentAsync(
        CreateExpenseClaimRequest request,
        IReadOnlyList<string?> headerValues,
        CancellationToken cancellationToken)
    {
        var key = IdempotencyKey.Parse(headerValues);
        if (!key.IsSuccess) return this.ToProblem(key.Error);

        var result = await service.CreateIdempotentAsync(
            request,
            key.Value,
            claim => new StoredResponse(
                StatusCodes.Status201Created,
                Url.ActionLink(nameof(GetById), values: new { id = claim.Id }),
                apiJson.Serialize(claim)),
            cancellationToken);
        if (!result.IsSuccess) return this.ToProblem(result.Error);

        // The first response is sent from the stored text too, so a replay is identical to it.
        var (response, isReplay) = result.Value;
        Response.Headers.Location = response.Location;
        if (isReplay) Response.Headers[IdempotencyKey.ReplayedHeaderName] = "true";

        return new ContentResult
        {
            StatusCode = response.StatusCode,
            Content = response.Body,
            ContentType = ApiJson.ContentType,
        };
    }

    /// <summary>List expense claims, newest first.</summary>
    /// <remarks>
    /// Employees see their own claims, managers their department's and finance admins all of them.
    /// Optionally filter by status and department. <c>pageSize</c> is capped at 100.
    /// </remarks>
    /// <response code="200">One page of claims.</response>
    /// <response code="400">A query parameter could not be parsed.</response>
    [HttpGet]
    [ProducesResponseType<PagedResult<ExpenseClaimSummaryDto>>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<ActionResult<PagedResult<ExpenseClaimSummaryDto>>> List(
        [FromQuery] ExpenseListQuery query,
        CancellationToken cancellationToken)
    {
        return Ok(await service.ListAsync(query, cancellationToken));
    }

    /// <summary>Get one expense claim with its line items and audit trail.</summary>
    /// <param name="id">Claim identifier.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    /// <response code="200">The claim.</response>
    /// <response code="403">The claim exists but is outside what the caller may see.</response>
    /// <response code="404">No claim has this id.</response>
    [HttpGet("{id:guid}")]
    [ProducesResponseType<ExpenseClaimDetailDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<ExpenseClaimDetailDto>> GetById(Guid id, CancellationToken cancellationToken)
    {
        var result = await service.GetByIdAsync(id, cancellationToken);

        return result.IsSuccess ? Ok(result.Value) : this.ToProblem(result.Error);
    }

    /// <summary>Approve a submitted claim as its department's manager.</summary>
    /// <remarks>Moves <c>Submitted</c> to <c>ManagerApproved</c>. Managers cannot approve their own claims.</remarks>
    /// <param name="id">Claim identifier.</param>
    /// <param name="request">Row version and comment.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    /// <response code="200">The updated claim, with its new row version.</response>
    /// <response code="400">The payload failed validation.</response>
    /// <response code="403">The caller's role, department or ownership does not allow this.</response>
    /// <response code="404">No claim has this id.</response>
    /// <response code="409">The row version is stale, or the claim's status does not allow this step.</response>
    [HttpPost("{id:guid}/manager-approve")]
    [Authorize(Policy = Policies.RequireManager)]
    [Consumes("application/json")]
    [ProducesResponseType<ExpenseClaimDetailDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<ActionResult<ExpenseClaimDetailDto>> ManagerApprove(
        Guid id,
        [FromBody] ApproveClaimRequest request,
        CancellationToken cancellationToken)
    {
        var result = await service.ManagerApproveAsync(id, request, cancellationToken);

        return result.IsSuccess ? Ok(result.Value) : this.ToProblem(result.Error);
    }

    /// <summary>Give final approval as a finance admin.</summary>
    /// <remarks>Moves <c>ManagerApproved</c> to <c>FinanceApproved</c>. Finance admins cannot approve their own claims.</remarks>
    /// <param name="id">Claim identifier.</param>
    /// <param name="request">Row version and comment.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    /// <response code="200">The updated claim, with its new row version.</response>
    /// <response code="400">The payload failed validation.</response>
    /// <response code="403">The caller's role, department or ownership does not allow this.</response>
    /// <response code="404">No claim has this id.</response>
    /// <response code="409">The row version is stale, or the claim's status does not allow this step.</response>
    [HttpPost("{id:guid}/finance-approve")]
    [Authorize(Policy = Policies.RequireFinanceAdmin)]
    [Consumes("application/json")]
    [ProducesResponseType<ExpenseClaimDetailDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<ActionResult<ExpenseClaimDetailDto>> FinanceApprove(
        Guid id,
        [FromBody] ApproveClaimRequest request,
        CancellationToken cancellationToken)
    {
        var result = await service.FinanceApproveAsync(id, request, cancellationToken);

        return result.IsSuccess ? Ok(result.Value) : this.ToProblem(result.Error);
    }

    /// <summary>Reject a claim.</summary>
    /// <remarks>Managers can reject <c>Submitted</c> claims of their department; finance admins can also reject
    /// <c>ManagerApproved</c> ones. A comment is required, and nobody can reject their own claim.</remarks>
    /// <param name="id">Claim identifier.</param>
    /// <param name="request">Row version and comment.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    /// <response code="200">The updated claim, with its new row version.</response>
    /// <response code="400">The payload failed validation.</response>
    /// <response code="403">The caller's role, department or ownership does not allow this.</response>
    /// <response code="404">No claim has this id.</response>
    /// <response code="409">The row version is stale, or the claim's status does not allow this step.</response>
    [HttpPost("{id:guid}/reject")]
    [Authorize(Policy = Policies.RequireApprover)]
    [Consumes("application/json")]
    [ProducesResponseType<ExpenseClaimDetailDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<ActionResult<ExpenseClaimDetailDto>> Reject(
        Guid id,
        [FromBody] RejectClaimRequest request,
        CancellationToken cancellationToken)
    {
        var result = await service.RejectAsync(id, request, cancellationToken);

        return result.IsSuccess ? Ok(result.Value) : this.ToProblem(result.Error);
    }
}
