namespace ExpenseFlow.Application.Auth;

/// <summary>Email and password login.</summary>
public sealed record LoginRequest
{
    /// <summary>Account email. Case-insensitive.</summary>
    public string? Email { get; init; }

    /// <summary>Account password.</summary>
    public string? Password { get; init; }
}

/// <summary>Exchanges a refresh token for a new token pair.</summary>
public sealed record RefreshRequest
{
    /// <summary>The refresh token from the last login or refresh. Each one works once.</summary>
    public string? RefreshToken { get; init; }
}

/// <summary>Ends a session.</summary>
public sealed record LogoutRequest
{
    /// <summary>The refresh token to revoke.</summary>
    public string? RefreshToken { get; init; }
}

/// <summary>A new access token and the refresh token that replaces any earlier one.</summary>
public sealed record TokenResponse
{
    /// <summary>JWT to send as <c>Authorization: Bearer</c>.</summary>
    public required string AccessToken { get; init; }

    /// <summary>Always <c>Bearer</c>.</summary>
    public string TokenType { get; init; } = "Bearer";

    /// <summary>Access token lifetime in seconds.</summary>
    public required int ExpiresInSeconds { get; init; }

    /// <summary>Opaque, single-use refresh token.</summary>
    public required string RefreshToken { get; init; }

    /// <summary>When the refresh token expires if it is not used.</summary>
    public required DateTime RefreshTokenExpiresAtUtc { get; init; }
}
