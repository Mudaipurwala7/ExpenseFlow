using ExpenseFlow.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace ExpenseFlow.Infrastructure.Persistence;

/// <summary>
/// Formats values from a SQL Server sequence as <c>EXP-{year}-{number:0000}</c>. A sequence
/// never hands out the same value twice, even to concurrent requests, so no retry loop is
/// needed. Numbers can have gaps (a rolled-back insert still consumes one) and do not
/// restart each year.
/// </summary>
internal sealed class ReferenceNumberGenerator(AppDbContext db, TimeProvider timeProvider) : IReferenceNumberGenerator
{
    public async Task<string> NextAsync(CancellationToken cancellationToken = default)
    {
        // ToListAsync keeps the query non-composed: NEXT VALUE FOR is not allowed in a subquery.
        var values = await db.Database
            .SqlQueryRaw<int>($"SELECT NEXT VALUE FOR [dbo].[{AppDbContext.ClaimNumberSequence}] AS [Value]")
            .ToListAsync(cancellationToken);

        return $"EXP-{timeProvider.GetUtcNow().Year}-{values[0]:D4}";
    }
}
