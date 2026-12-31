using ExpenseFlow.Infrastructure.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Microsoft.Net.Http.Headers;

namespace ExpenseFlow.Api.Security;

/// <summary>Token validation rules and RFC 7807 bodies for 401 and 403 responses.</summary>
internal sealed class JwtBearerSetup(IOptions<JwtOptions> jwtOptions) : IConfigureNamedOptions<JwtBearerOptions>
{
    public void Configure(JwtBearerOptions options) => Configure(JwtBearerDefaults.AuthenticationScheme, options);

    public void Configure(string? name, JwtBearerOptions options)
    {
        if (name != JwtBearerDefaults.AuthenticationScheme) return;

        var jwt = jwtOptions.Value;

        // Keep claim names as issued, and tell the framework which ones are the name and role;
        // otherwise RequireRole would look for the long XML-namespace claim type.
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            NameClaimType = JwtClaims.Subject,
            RoleClaimType = JwtClaims.Role,
            ValidIssuer = jwt.Issuer,
            ValidAudience = jwt.Audience,
            IssuerSigningKey = jwt.CreateSecurityKey(),
            ValidAlgorithms = [JwtOptions.Algorithm],
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateIssuerSigningKey = true,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30),
        };
        options.Events = new JwtBearerEvents { OnChallenge = WriteUnauthorizedAsync, OnForbidden = WriteForbiddenAsync };
    }

    private static Task WriteUnauthorizedAsync(JwtBearerChallengeContext context)
    {
        // HandleResponse stops the default empty 401, which also means the header is ours to set.
        context.HandleResponse();
        context.Response.Headers.Append(
            HeaderNames.WWWAuthenticate,
            context.Error is null ? "Bearer" : $"Bearer error=\"{context.Error}\"");

        return WriteProblemAsync(
            context.HttpContext,
            StatusCodes.Status401Unauthorized,
            "unauthenticated",
            context.Error is null ? "A valid access token is required." : "The access token is invalid or has expired.");
    }

    private static Task WriteForbiddenAsync(ForbiddenContext context) => WriteProblemAsync(
        context.HttpContext,
        StatusCodes.Status403Forbidden,
        "insufficient_role",
        "Your role does not allow this action.");

    private static Task WriteProblemAsync(HttpContext httpContext, int statusCode, string code, string detail) =>
        Results.Problem(
            statusCode: statusCode,
            detail: detail,
            extensions: new Dictionary<string, object?> { ["code"] = code }).ExecuteAsync(httpContext);
}
