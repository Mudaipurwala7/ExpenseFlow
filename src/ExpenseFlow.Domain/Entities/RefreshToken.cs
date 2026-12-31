using ExpenseFlow.Domain.Enums;
using ExpenseFlow.Domain.Exceptions;

namespace ExpenseFlow.Domain.Entities;

/// <summary>
/// A stored refresh token. Only the SHA-256 hash of the opaque value is kept. Tokens that
/// descend from the same login share a <see cref="TokenFamilyId"/>.
/// </summary>
public sealed class RefreshToken
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    private RefreshToken() { } // EF Core

    private RefreshToken(Guid userId, string tokenHash, Guid familyId, DateTime utcNow)
    {
        if (tokenHash is not { Length: 64 }) throw new DomainException("Token hash must be 64 hex characters.");

        Id = Guid.CreateVersion7();
        UserId = userId;
        TokenHash = tokenHash;
        TokenFamilyId = familyId;
        CreatedAtUtc = utcNow;
        ExpiresAtUtc = utcNow + Lifetime;
    }

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public string TokenHash { get; private set; } = null!;
    public Guid TokenFamilyId { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime ExpiresAtUtc { get; private set; }
    public DateTime? RevokedAtUtc { get; private set; }
    public Guid? ReplacedByTokenId { get; private set; }
    public RefreshTokenRevocationReason? RevokedReason { get; private set; }

    public bool IsRevoked => RevokedAtUtc is not null;

    public bool IsExpired(DateTime utcNow) => utcNow >= ExpiresAtUtc;

    /// <summary>Starts a new token family (one per login).</summary>
    public static RefreshToken StartFamily(Guid userId, string tokenHash, DateTime utcNow) =>
        new(userId, tokenHash, Guid.CreateVersion7(), utcNow);

    /// <summary>Revokes this token and returns its successor in the same family.</summary>
    public RefreshToken Rotate(string newTokenHash, DateTime utcNow)
    {
        var successor = new RefreshToken(UserId, newTokenHash, TokenFamilyId, utcNow);
        Revoke(RefreshTokenRevocationReason.Rotated, utcNow);
        ReplacedByTokenId = successor.Id;
        return successor;
    }

    public void Revoke(RefreshTokenRevocationReason reason, DateTime utcNow)
    {
        if (IsRevoked) throw new DomainException("The refresh token is already revoked.");

        RevokedAtUtc = utcNow;
        RevokedReason = reason;
    }
}
