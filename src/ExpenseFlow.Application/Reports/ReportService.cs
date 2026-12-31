using ExpenseFlow.Application.Abstractions;
using ExpenseFlow.Application.Common;
using ExpenseFlow.Domain.Enums;
using FluentValidation;

namespace ExpenseFlow.Application.Reports;

/// <summary>Reporting queries. Inputs are already validated and authorized.</summary>
public interface IReportingReadStore
{
    Task<IReadOnlyList<DepartmentSpendRow>> GetDepartmentSpendAsync(
        int year, int month, Guid? departmentId, string? currency, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AgingQueueRow>> GetAgingQueueAsync(
        Guid? departmentId, ExpenseStatus? status, DateTime asOfUtc, CancellationToken cancellationToken = default);
}

public interface IReportService
{
    Task<Result<DepartmentSpendReport>> GetDepartmentSpendAsync(DepartmentSpendQuery query, CancellationToken cancellationToken = default);

    Task<Result<AgingQueueReport>> GetAgingQueueAsync(AgingQueueQuery query, CancellationToken cancellationToken = default);
}

public sealed class ReportService(
    IReportingReadStore readStore,
    ICurrentUser currentUser,
    IValidator<DepartmentSpendQuery> spendValidator,
    IValidator<AgingQueueQuery> agingValidator,
    TimeProvider timeProvider) : IReportService
{
    public async Task<Result<DepartmentSpendReport>> GetDepartmentSpendAsync(
        DepartmentSpendQuery query,
        CancellationToken cancellationToken = default)
    {
        if (await spendValidator.CheckAsync(query, cancellationToken) is { } invalid) return invalid;
        if (!TryResolveDepartment(query.DepartmentId, out var departmentId)) return DepartmentOutOfScope;

        var rows = await readStore.GetDepartmentSpendAsync(
            query.Year!.Value, query.Month!.Value, departmentId, query.Currency?.Trim().ToUpperInvariant(), cancellationToken);

        return new DepartmentSpendReport(query.Year.Value, query.Month.Value, rows);
    }

    public async Task<Result<AgingQueueReport>> GetAgingQueueAsync(
        AgingQueueQuery query,
        CancellationToken cancellationToken = default)
    {
        if (await agingValidator.CheckAsync(query, cancellationToken) is { } invalid) return invalid;
        if (!TryResolveDepartment(query.DepartmentId, out var departmentId)) return DepartmentOutOfScope;

        var asOfUtc = timeProvider.GetUtcNow().UtcDateTime;
        var rows = await readStore.GetAgingQueueAsync(departmentId, query.Status, asOfUtc, cancellationToken);

        return new AgingQueueReport(asOfUtc, rows.Count, rows);
    }

    private static Error DepartmentOutOfScope =>
        Error.Forbidden("department_out_of_scope", "You can only view reports of your own department.");

    /// <summary>
    /// Decides which department the report covers (null means all). Only a finance admin can look
    /// beyond their own; anyone else is limited to it, whatever they asked for.
    /// </summary>
    private bool TryResolveDepartment(Guid? requested, out Guid? departmentId)
    {
        if (currentUser.Role == UserRole.FinanceAdmin)
        {
            departmentId = requested;
            return true;
        }

        departmentId = currentUser.DepartmentId;
        return requested is null || requested == departmentId;
    }
}
