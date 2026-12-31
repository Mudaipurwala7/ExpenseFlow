using ExpenseFlow.Application.Abstractions;
using ExpenseFlow.Application.Common;
using ExpenseFlow.Domain.Entities;
using ExpenseFlow.Domain.Enums;
using FluentValidation;
using Microsoft.Extensions.Logging;

namespace ExpenseFlow.Application.Auth;

public interface IAuthService
{
    Task<Result<TokenResponse>> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default);

    Task<Result<TokenResponse>> RefreshAsync(RefreshRequest request, CancellationToken cancellationToken = default);

    /// <summary>Returns an error only for an invalid request; unknown tokens are ignored.</summary>
    Task<Error?> LogoutAsync(LogoutRequest request, CancellationToken cancellationToken = default);
}

public sealed class AuthService(
    IUserRepository users,
    IRefreshTokenRepository refreshTokens,
    IPasswordService passwords,
    IAccessTokenIssuer accessTokens,
    ICurrentUser currentUser,
    IUnitOfWork unitOfWork,
    IValidator<LoginRequest> loginValidator,
    IValidator<RefreshRequest> refreshValidator,
    IValidator<LogoutRequest> logoutValidator,
    TimeProvider timeProvider,
    ILogger<AuthService> logger) : IAuthService
{
    // One message per endpoint, whatever the cause, so responses reveal nothing about accounts or tokens.
    private static readonly Error InvalidCredentials =
        Error.Unauthorized("invalid_credentials", "The email or password is incorrect.");

    private static readonly Error InvalidRefreshToken =
        Error.Unauthorized("invalid_refresh_token", "The refresh token is invalid or has expired. Log in again.");

    private DateTime UtcNow => timeProvider.GetUtcNow().UtcDateTime;

    public async Task<Result<TokenResponse>> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default)
    {
        if (await loginValidator.CheckAsync(request, cancellationToken) is { } invalid) return invalid;

        var user = await users.GetByEmailAsync(request.Email!.Trim().ToLowerInvariant(), cancellationToken);

        // Verify runs even without a user; see IPasswordService.Verify.
        if (!passwords.Verify(user, request.Password!) || user is null) return InvalidCredentials;

        var value = RefreshTokenValue.Generate();
        var token = RefreshToken.StartFamily(user.Id, RefreshTokenValue.Hash(value), UtcNow);
        refreshTokens.Add(token);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return CreateResponse(user, value, token);
    }

    public async Task<Result<TokenResponse>> RefreshAsync(RefreshRequest request, CancellationToken cancellationToken = default)
    {
        if (await refreshValidator.CheckAsync(request, cancellationToken) is { } invalid) return invalid;

        var current = await refreshTokens.GetByHashAsync(RefreshTokenValue.Hash(request.RefreshToken!), cancellationToken);
        if (current is null) return InvalidRefreshToken;

        // Revoked is checked before expired: replaying an old rotated token is still a theft signal.
        if (current.IsRevoked) return await HandleReuseAsync(current, cancellationToken);
        if (current.IsExpired(UtcNow)) return InvalidRefreshToken;

        // Reloaded on every refresh, so role and department changes reach the next access token.
        var user = await users.GetByIdAsync(current.UserId, cancellationToken);
        if (user is null) return InvalidRefreshToken;

        var value = RefreshTokenValue.Generate();
        var successor = current.Rotate(RefreshTokenValue.Hash(value), UtcNow);
        refreshTokens.Add(successor);

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (ConcurrencyConflictException)
        {
            // Another request used the same token between our read and our write. The token has
            // been presented twice, which is reuse, and our successor was rolled back.
            return await HandleReuseAsync(current, cancellationToken);
        }

        return CreateResponse(user, value, successor);
    }

    public async Task<Error?> LogoutAsync(LogoutRequest request, CancellationToken cancellationToken = default)
    {
        if (await logoutValidator.CheckAsync(request, cancellationToken) is { } invalid) return invalid;

        var token = await refreshTokens.GetByHashAsync(RefreshTokenValue.Hash(request.RefreshToken!), cancellationToken);
        if (token is null || token.IsRevoked || token.UserId != currentUser.UserId) return null;

        token.Revoke(RefreshTokenRevocationReason.LoggedOut, UtcNow);

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (ConcurrencyConflictException)
        {
            // A parallel refresh rotated the token first. The caller asked for the session to
            // end, so the successor has to go too.
            await refreshTokens.RevokeFamilyAsync(
                token.TokenFamilyId, RefreshTokenRevocationReason.LoggedOut, UtcNow, cancellationToken);
        }

        return null;
    }

    private async Task<Error> HandleReuseAsync(RefreshToken token, CancellationToken cancellationToken)
    {
        var revoked = await refreshTokens.RevokeFamilyAsync(
            token.TokenFamilyId, RefreshTokenRevocationReason.ReuseDetected, UtcNow, cancellationToken);

        logger.LogWarning(
            "Refresh token reuse detected for user {UserId}, family {TokenFamilyId}; revoked {Count} active token(s).",
            token.UserId, token.TokenFamilyId, revoked);

        return InvalidRefreshToken;
    }

    private TokenResponse CreateResponse(User user, string refreshTokenValue, RefreshToken refreshToken)
    {
        var accessToken = accessTokens.Issue(user);
        return new TokenResponse
        {
            AccessToken = accessToken.Value,
            ExpiresInSeconds = accessToken.ExpiresInSeconds,
            RefreshToken = refreshTokenValue,
            RefreshTokenExpiresAtUtc = refreshToken.ExpiresAtUtc,
        };
    }
}
