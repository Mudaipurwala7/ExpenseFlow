using System.Data;
using Dapper;
using ExpenseFlow.Application.Reports;
using ExpenseFlow.Domain.Enums;
using ExpenseFlow.Infrastructure.Persistence;

namespace ExpenseFlow.Infrastructure.Reporting;

/// <summary>Runs the reporting stored procedures with Dapper.</summary>
internal sealed class ReportingReadStore(IDbConnectionFactory connections) : IReportingReadStore
{
    public async Task<IReadOnlyList<DepartmentSpendRow>> GetDepartmentSpendAsync(
        int year,
        int month,
        Guid? departmentId,
        string? currency,
        CancellationToken cancellationToken = default)
    {
        var parameters = new DynamicParameters();
        parameters.Add("@Year", year, DbType.Int32);
        parameters.Add("@Month", month, DbType.Int32);
        parameters.Add("@DepartmentId", departmentId, DbType.Guid);
        parameters.Add("@Currency", currency, DbType.AnsiStringFixedLength, size: 3);

        return await QueryAsync<DepartmentSpendRow>("dbo.usp_GetDepartmentSpendSummary", parameters, cancellationToken);
    }

    public async Task<IReadOnlyList<AgingQueueRow>> GetAgingQueueAsync(
        Guid? departmentId,
        ExpenseStatus? status,
        DateTime asOfUtc,
        CancellationToken cancellationToken = default)
    {
        var parameters = new DynamicParameters();
        parameters.Add("@DepartmentId", departmentId, DbType.Guid);
        parameters.Add("@Status", status?.ToString(), DbType.String, size: 32);
        parameters.Add("@AsOfUtc", asOfUtc, DbType.DateTime2);

        var rows = await QueryAsync<AgingQueueRow>("dbo.usp_GetAgingApprovalQueue", parameters, cancellationToken);

        // datetime2 carries no time zone. EF Core marks values as UTC with a converter; Dapper
        // bypasses it, so do the same here to keep the trailing "Z" in JSON.
        return rows
            .Select(r => r with { CreatedAtUtc = DateTime.SpecifyKind(r.CreatedAtUtc, DateTimeKind.Utc) })
            .ToList();
    }

    private async Task<List<T>> QueryAsync<T>(string procedure, DynamicParameters parameters, CancellationToken cancellationToken)
    {
        await using var connection = connections.Create();

        var rows = await connection.QueryAsync<T>(new CommandDefinition(
            procedure, parameters, commandType: CommandType.StoredProcedure, cancellationToken: cancellationToken));

        return rows.AsList();
    }
}
