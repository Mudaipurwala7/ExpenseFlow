using ExpenseFlow.Application.Abstractions;
using ExpenseFlow.Domain.Entities;
using Microsoft.AspNetCore.Identity;

namespace ExpenseFlow.Infrastructure.Security;

/// <summary>Password hashing with ASP.NET Core Identity's PBKDF2 hasher.</summary>
internal sealed class PasswordService(IPasswordHasher<User> hasher) : IPasswordService
{
    // Matches no real password; gives unknown users the same PBKDF2 cost as known ones.
    private readonly string _dummyHash = hasher.HashPassword(null!, Guid.NewGuid().ToString());

    public string Hash(User user, string password) => hasher.HashPassword(user, password);

    public bool Verify(User? user, string password)
    {
        var hash = user?.PasswordHash;
        var result = hasher.VerifyHashedPassword(user!, hash ?? _dummyHash, password);
        return hash is not null && result != PasswordVerificationResult.Failed;
    }
}
