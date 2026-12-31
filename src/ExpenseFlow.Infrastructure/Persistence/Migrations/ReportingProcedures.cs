namespace ExpenseFlow.Infrastructure.Persistence.Migrations;

/// <summary>
/// Stored procedures as created by the AddIdempotencyAndReporting migration. Migrations are
/// history: to change a procedure, add a new migration and leave these definitions alone.
/// </summary>
internal static class ReportingProcedures
{
    public const string DepartmentSpendSummary = """
        CREATE OR ALTER PROCEDURE dbo.usp_GetDepartmentSpendSummary
            @Year INT, @Month INT,
            @DepartmentId UNIQUEIDENTIFIER = NULL, @Currency CHAR(3) = NULL
        AS
        BEGIN
            SET NOCOUNT ON;

            -- Half-open range keeps the filter index-friendly and covers the last instant of the month.
            DECLARE @FromUtc DATETIME2 = DATETIME2FROMPARTS(@Year, @Month, 1, 0, 0, 0, 0, 7);
            DECLARE @ToUtc   DATETIME2 = DATEADD(MONTH, 1, @FromUtc);

            WITH MonthClaims AS (
                SELECT c.DepartmentId, c.Currency, c.Status, c.TotalAmount
                FROM dbo.ExpenseClaims AS c
                WHERE c.CreatedAtUtc >= @FromUtc AND c.CreatedAtUtc < @ToUtc
                  AND (@DepartmentId IS NULL OR c.DepartmentId = @DepartmentId)
                  AND (@Currency IS NULL OR c.Currency = @Currency)
            ),
            DepartmentCurrencies AS (
                SELECT d.Id AS DepartmentId, COALESCE(@Currency, d.BudgetCurrency) AS Currency
                FROM dbo.Departments AS d
                WHERE @DepartmentId IS NULL OR d.Id = @DepartmentId
                UNION
                SELECT m.DepartmentId, m.Currency FROM MonthClaims AS m
            ),
            Totals AS (
                SELECT dc.DepartmentId, dc.Currency,
                    SUM(CASE WHEN m.Status = N'FinanceApproved' THEN m.TotalAmount ELSE 0 END) AS ApprovedSpend,
                    SUM(CASE WHEN m.Status IN (N'Submitted', N'ManagerApproved') THEN m.TotalAmount ELSE 0 END) AS PendingSpend,
                    SUM(CASE WHEN m.Status = N'Rejected' THEN m.TotalAmount ELSE 0 END) AS RejectedSpend,
                    COUNT(CASE WHEN m.Status = N'FinanceApproved' THEN 1 END) AS ApprovedCount,
                    COUNT(CASE WHEN m.Status IN (N'Submitted', N'ManagerApproved') THEN 1 END) AS PendingCount,
                    COUNT(CASE WHEN m.Status = N'Rejected' THEN 1 END) AS RejectedCount
                FROM DepartmentCurrencies AS dc
                LEFT JOIN MonthClaims AS m ON m.DepartmentId = dc.DepartmentId AND m.Currency = dc.Currency
                GROUP BY dc.DepartmentId, dc.Currency
            )
            SELECT d.Id AS DepartmentId, d.Code AS DepartmentCode, d.Name AS DepartmentName,
                d.MonthlyBudget, d.BudgetCurrency, t.Currency,
                t.ApprovedSpend, t.PendingSpend, t.RejectedSpend,
                CASE WHEN t.Currency = d.BudgetCurrency
                     THEN d.MonthlyBudget - t.ApprovedSpend END AS RemainingBudget,
                CASE WHEN t.Currency = d.BudgetCurrency
                     THEN CAST(100.0 * t.ApprovedSpend / NULLIF(d.MonthlyBudget, 0) AS DECIMAL(18, 2)) END AS BudgetUtilizationPct,
                t.ApprovedCount, t.PendingCount, t.RejectedCount
            FROM Totals AS t
            INNER JOIN dbo.Departments AS d ON d.Id = t.DepartmentId
            ORDER BY d.Code, CASE WHEN t.Currency = d.BudgetCurrency THEN 0 ELSE 1 END, t.Currency
            OPTION (RECOMPILE);   -- optional parameters: plan for the values actually passed
        END
        """;

    public const string AgingApprovalQueue = """
        CREATE OR ALTER PROCEDURE dbo.usp_GetAgingApprovalQueue
            @DepartmentId UNIQUEIDENTIFIER = NULL, @Status NVARCHAR(32) = NULL, @AsOfUtc DATETIME2
        AS
        BEGIN
            SET NOCOUNT ON;

            WITH OpenClaims AS (
                SELECT c.Id, c.ReferenceNumber, c.Title, c.Status, c.TotalAmount, c.Currency,
                    c.DepartmentId, d.Code AS DepartmentCode, d.Name AS DepartmentName,
                    u.FullName AS SubmittedByName, c.CreatedAtUtc,
                    -- Elapsed seconds: DATEDIFF(HOUR/DAY) counts boundaries crossed, not time passed.
                    DATEDIFF_BIG(SECOND, c.CreatedAtUtc, @AsOfUtc) AS AgeSeconds
                FROM dbo.ExpenseClaims AS c
                INNER JOIN dbo.Departments AS d ON d.Id = c.DepartmentId
                INNER JOIN dbo.Users AS u ON u.Id = c.SubmittedByUserId
                WHERE c.Status IN (N'Submitted', N'ManagerApproved')
                  AND c.CreatedAtUtc <= @AsOfUtc
                  AND (@DepartmentId IS NULL OR c.DepartmentId = @DepartmentId)
                  AND (@Status IS NULL OR c.Status = @Status)
            )
            SELECT q.Id AS ClaimId, q.ReferenceNumber, q.Title, q.Status, q.TotalAmount, q.Currency,
                q.DepartmentId, q.DepartmentCode, q.DepartmentName, q.SubmittedByName, q.CreatedAtUtc,
                ROW_NUMBER() OVER (PARTITION BY q.DepartmentId ORDER BY q.CreatedAtUtc ASC, q.Id) AS DepartmentQueuePosition,
                SUM(q.TotalAmount) OVER (PARTITION BY q.DepartmentId, q.Currency) AS DepartmentCurrencyTotal,
                COUNT(*) OVER () AS TotalQueueCount,
                CAST(q.AgeSeconds / 3600 AS INT) AS AgeHours,
                CAST(q.AgeSeconds / 86400 AS INT) AS AgeDays,
                CASE WHEN q.AgeSeconds < 86400 THEN '0-24h'
                     WHEN q.AgeSeconds < 259200 THEN '1-3d'
                     WHEN q.AgeSeconds < 604800 THEN '3-7d'
                     ELSE '7d+' END AS AgingBucket
            FROM OpenClaims AS q
            ORDER BY q.CreatedAtUtc ASC, q.Id
            OPTION (RECOMPILE);
        END
        """;

    /// <summary>
    /// CREATE PROCEDURE must be alone in its batch. EXEC gives it one, which keeps scripts from
    /// "dotnet ef migrations script --idempotent" valid, where statements sit inside IF blocks.
    /// </summary>
    public static string AsOwnBatch(string sql) => $"EXEC(N'{sql.Replace("'", "''")}');";
}
