using ExpenseFlow.Application.Abstractions;
using ExpenseFlow.Domain.Entities;
using ExpenseFlow.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace ExpenseFlow.Infrastructure.Persistence.Repositories;

internal sealed class RefreshTokenRepository(AppDbContext db) : IRefreshTokenRepository
{
    public void Add(RefreshToken token) => db.RefreshTokens.Add(token);

    public Task<RefreshToken?> GetByHashAsync(string tokenHash, CancellationToken cancellationToken = default) =>
        db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == tokenHash, cancellationToken);

    public Task<int> RevokeFamilyAsync(
        Guid tokenFamilyId,
        RefreshTokenRevocationReason reason,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        // After a concurrency conflict the tracker still holds the failed update and insert.
        // Drop them so no later SaveChanges in this scope can retry them.
        db.ChangeTracker.Clear();

        return db.RefreshTokens
            .Where(t => t.TokenFamilyId == tokenFamilyId && t.RevokedAtUtc == null)
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(t => t.RevokedAtUtc, utcNow)
                    .SetProperty(t => t.RevokedReason, reason),
                cancellationToken);
    }
}
