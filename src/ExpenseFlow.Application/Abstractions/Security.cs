using ExpenseFlow.Domain.Entities;
using ExpenseFlow.Domain.Enums;

namespace ExpenseFlow.Application.Abstractions;

/// <summary>The authenticated caller, as described by the access token.</summary>
public interface ICurrentUser
{
    Guid UserId { get; }
    string Email { get; }
    UserRole Role { get; }
    Guid DepartmentId { get; }

    Actor ToActor() => new(UserId, Role, DepartmentId);
}

public interface IPasswordService
{
    string Hash(User user, string password);

    /// <summary>
    /// Checks a password. Does the same amount of work when the user is null or has no password,
    /// so response time does not reveal whether an account exists.
    /// </summary>
    bool Verify(User? user, string password);
}

public sealed record AccessToken(string Value, int ExpiresInSeconds);

public interface IAccessTokenIssuer
{
    AccessToken Issue(User user);
}
