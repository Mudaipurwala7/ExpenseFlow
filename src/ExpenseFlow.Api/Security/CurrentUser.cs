using System.Security.Claims;
using ExpenseFlow.Application.Abstractions;
using ExpenseFlow.Domain.Enums;
using ExpenseFlow.Infrastructure.Security;

namespace ExpenseFlow.Api.Security;

/// <summary>Reads the caller from the validated access token of the current request.</summary>
internal sealed class CurrentUser(IHttpContextAccessor httpContextAccessor) : ICurrentUser
{
    public Guid UserId => Guid.Parse(Require(JwtClaims.Subject));

    public string Email => Require(JwtClaims.Email);

    public UserRole Role => Enum.Parse<UserRole>(Require(JwtClaims.Role));

    public Guid DepartmentId => Guid.Parse(Require(JwtClaims.DepartmentId));

    private string Require(string claimType) =>
        httpContextAccessor.HttpContext?.User.FindFirstValue(claimType)
        ?? throw new InvalidOperationException($"The current request has no '{claimType}' claim.");
}
