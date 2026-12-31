using ExpenseFlow.Application.Abstractions;
using ExpenseFlow.Domain.Entities;

namespace ExpenseFlow.Infrastructure.Persistence.Repositories;

internal sealed class ExpenseClaimRepository(AppDbContext db) : IExpenseClaimRepository
{
    public void Add(ExpenseClaim claim) => db.ExpenseClaims.Add(claim);
}
