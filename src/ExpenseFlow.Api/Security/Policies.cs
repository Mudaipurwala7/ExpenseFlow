using ExpenseFlow.Domain.Enums;
using Microsoft.AspNetCore.Authorization;

namespace ExpenseFlow.Api.Security;

/// <summary>
/// Authorization policies. They only gate by role; department and ownership rules depend on
/// the claim and are enforced by the domain.
/// </summary>
public static class Policies
{
    public const string RequireManager = nameof(RequireManager);
    public const string RequireFinanceAdmin = nameof(RequireFinanceAdmin);
    public const string RequireApprover = nameof(RequireApprover);

    public static void Configure(AuthorizationOptions options)
    {
        // Endpoints are private unless they opt out with [AllowAnonymous].
        options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();

        options.AddPolicy(RequireManager, p => p.RequireRole(nameof(UserRole.Manager)));
        options.AddPolicy(RequireFinanceAdmin, p => p.RequireRole(nameof(UserRole.FinanceAdmin)));
        options.AddPolicy(RequireApprover, p => p.RequireRole(nameof(UserRole.Manager), nameof(UserRole.FinanceAdmin)));
    }
}
