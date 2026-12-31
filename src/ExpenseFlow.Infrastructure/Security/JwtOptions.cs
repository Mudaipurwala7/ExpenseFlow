using System.ComponentModel.DataAnnotations;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace ExpenseFlow.Infrastructure.Security;

/// <summary>JWT settings from the <c>Jwt</c> configuration section (user-secrets in development).</summary>
public sealed class JwtOptions : IValidatableObject
{
    public const string SectionName = "Jwt";
    public const string Algorithm = SecurityAlgorithms.HmacSha256;
    public static readonly TimeSpan AccessTokenLifetime = TimeSpan.FromMinutes(15);

    private const int MinimumKeyBytes = 32;

    [Required] public string SigningKey { get; init; } = "";
    [Required] public string Issuer { get; init; } = "";
    [Required] public string Audience { get; init; } = "";

    public SymmetricSecurityKey CreateSecurityKey() => new(Encoding.UTF8.GetBytes(SigningKey));

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Encoding.UTF8.GetByteCount(SigningKey) < MinimumKeyBytes)
        {
            yield return new ValidationResult(
                $"Jwt:SigningKey must be at least {MinimumKeyBytes} bytes. Set it with user-secrets (see README).",
                [nameof(SigningKey)]);
        }
    }
}

/// <summary>Claim names used in access tokens, exactly as they appear in the JWT.</summary>
public static class JwtClaims
{
    public const string Subject = "sub";
    public const string Email = "email";
    public const string Role = "role";
    public const string DepartmentId = "department_id";
    public const string TokenId = "jti";
}
