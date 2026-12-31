using ExpenseFlow.Api.Extensions;
using ExpenseFlow.Api.Security;
using ExpenseFlow.Application.Reports;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ExpenseFlow.Api.Controllers;

/// <summary>Reports for approvers.</summary>
[ApiController]
[Authorize(Policy = Policies.RequireApprover)]
[Route("api/reports")]
[Tags("Reports")]
[ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
public sealed class ReportsController(IReportService service) : ControllerBase
{
    /// <summary>Monthly spend against budget, per department and currency.</summary>
    /// <remarks>
    /// Claims count towards the UTC month they were created in. Amounts in different currencies are
    /// never added up: each currency has its own row, and only the row in the department's budget
    /// currency has <c>remainingBudget</c> and <c>budgetUtilizationPct</c>.
    /// Managers get their own department; finance admins get all, or the one they ask for.
    /// </remarks>
    /// <response code="200">The report.</response>
    /// <response code="400">A parameter is missing or invalid.</response>
    /// <response code="403">The caller is not an approver, or asked for another department.</response>
    [HttpGet("department-spend")]
    [ProducesResponseType<DepartmentSpendReport>(StatusCodes.Status200OK, "application/json")]
    public async Task<ActionResult<DepartmentSpendReport>> GetDepartmentSpend(
        [FromQuery] DepartmentSpendQuery query,
        CancellationToken cancellationToken)
    {
        var result = await service.GetDepartmentSpendAsync(query, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : this.ToProblem(result.Error);
    }

    /// <summary>Claims waiting for approval, oldest first.</summary>
    /// <remarks>
    /// Queue positions and totals describe the filtered result.
    /// Managers get their own department; finance admins get all, or the one they ask for.
    /// </remarks>
    /// <response code="200">The report.</response>
    /// <response code="400">A parameter is invalid.</response>
    /// <response code="403">The caller is not an approver, or asked for another department.</response>
    [HttpGet("aging-queue")]
    [ProducesResponseType<AgingQueueReport>(StatusCodes.Status200OK, "application/json")]
    public async Task<ActionResult<AgingQueueReport>> GetAgingQueue(
        [FromQuery] AgingQueueQuery query,
        CancellationToken cancellationToken)
    {
        var result = await service.GetAgingQueueAsync(query, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : this.ToProblem(result.Error);
    }
}
