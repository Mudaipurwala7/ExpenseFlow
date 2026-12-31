using ExpenseFlow.Api.Extensions;
using ExpenseFlow.Application.Common;
using ExpenseFlow.Application.Expenses;
using Microsoft.AspNetCore.Mvc;

namespace ExpenseFlow.Api.Controllers;

/// <summary>Expense claims.</summary>
[ApiController]
[Route("api/expenses")]
[Tags("Expenses")]
public sealed class ExpensesController(IExpenseClaimService service) : ControllerBase
{
    /// <summary>Submit a new expense claim.</summary>
    /// <remarks>
    /// The total is computed on the server from the line items; any total sent by the client is ignored.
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
    /// <remarks>Optionally filter by status and department. <c>pageSize</c> is capped at 100.</remarks>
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
    /// <response code="404">No claim has this id.</response>
    [HttpGet("{id:guid}")]
    [ProducesResponseType<ExpenseClaimDetailDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<ExpenseClaimDetailDto>> GetById(Guid id, CancellationToken cancellationToken)
    {
        var result = await service.GetByIdAsync(id, cancellationToken);

        return result.IsSuccess ? Ok(result.Value) : this.ToProblem(result.Error);
    }
}
