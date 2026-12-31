using ExpenseFlow.Api.Extensions;
using ExpenseFlow.Api.Security;
using ExpenseFlow.Application.Common;
using ExpenseFlow.Application.Expenses;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ExpenseFlow.Api.Controllers;

/// <summary>Expense claims.</summary>
[ApiController]
[Authorize]
[Route("api/expenses")]
[Tags("Expenses")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
public sealed class ExpensesController(IExpenseClaimService service) : ControllerBase
{
    /// <summary>Submit a new expense claim.</summary>
    /// <remarks>
    /// The submitter and department are taken from the access token's user, and the total is computed
    /// from the line items. Values sent by the client for any of these are ignored.
    /// The claim, its line items and the first audit entry are saved in a single transaction.
    /// </remarks>
    /// <response code="201">The claim was created. The Location header points at it.</response>
    /// <response code="400">The payload failed validation.</response>
    [HttpPost]
    [Consumes("application/json")]
    [ProducesResponseType<ExpenseClaimDetailDto>(StatusCodes.Status201Created, "application/json")]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<ActionResult<ExpenseClaimDetailDto>> Create(
        [FromBody] CreateExpenseClaimRequest request,
        CancellationToken cancellationToken)
    {
        var result = await service.CreateAsync(request, cancellationToken);

        return result.IsSuccess
            ? CreatedAtAction(nameof(GetById), new { id = result.Value.Id }, result.Value)
            : this.ToProblem(result.Error);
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
