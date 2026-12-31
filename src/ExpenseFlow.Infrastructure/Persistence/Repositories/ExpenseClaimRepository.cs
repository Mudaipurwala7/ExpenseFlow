using ExpenseFlow.Application.Abstractions;
using ExpenseFlow.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExpenseFlow.Infrastructure.Persistence.Repositories;

internal sealed class ExpenseClaimRepository(AppDbContext db) : IExpenseClaimRepository
{
    public void Add(ExpenseClaim claim) => db.ExpenseClaims.Add(claim);

    public async Task<ExpenseClaim?> GetForUpdateAsync(
        Guid id,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken = default)
    {
        var claim = await db.ExpenseClaims.FirstOrDefaultAsync(c => c.Id == id, cancellationToken);

        if (claim is not null)
        {
            // The UPDATE's WHERE clause uses the original value. Taking it from the client, not
            // from the row just read, detects changes made since the client last saw the claim.
            db.Entry(claim).Property(c => c.RowVersion).OriginalValue = expectedRowVersion;
        }

        return claim;
    }
}
