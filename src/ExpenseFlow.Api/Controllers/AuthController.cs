using ExpenseFlow.Api.Extensions;
using ExpenseFlow.Application.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ExpenseFlow.Api.Controllers;

/// <summary>Login, token refresh and logout.</summary>
[ApiController]
[Route("api/auth")]
[Tags("Auth")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AuthController(IAuthService service) : ControllerBase
{
    /// <summary>Log in with email and password.</summary>
    /// <remarks>Returns a 15-minute access token and a 7-day, single-use refresh token.</remarks>
    /// <response code="200">The token pair.</response>
    /// <response code="400">The payload failed validation.</response>
    /// <response code="401">The email or password is incorrect.</response>
    [HttpPost("login")]
    [AllowAnonymous]
    [Consumes("application/json")]
    [ProducesResponseType<TokenResponse>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    public async Task<ActionResult<TokenResponse>> Login([FromBody] LoginRequest request, CancellationToken cancellationToken)
    {
        var result = await service.LoginAsync(request, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : this.ToProblem(result.Error);
    }

    /// <summary>Exchange a refresh token for a new token pair.</summary>
    /// <remarks>
    /// The refresh token is replaced on every call. Sending one that was already used revokes the
    /// whole session, including the newest token, and the user has to log in again.
    /// </remarks>
    /// <response code="200">The new token pair.</response>
    /// <response code="400">The payload failed validation.</response>
    /// <response code="401">The refresh token is unknown, expired, revoked or was already used.</response>
    [HttpPost("refresh")]
    [AllowAnonymous]
    [Consumes("application/json")]
    [ProducesResponseType<TokenResponse>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    public async Task<ActionResult<TokenResponse>> Refresh([FromBody] RefreshRequest request, CancellationToken cancellationToken)
    {
        var result = await service.RefreshAsync(request, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : this.ToProblem(result.Error);
    }

    /// <summary>Revoke a refresh token of the current user.</summary>
    /// <remarks>
    /// Tokens that are unknown, already revoked or owned by someone else are ignored and still
    /// return 204. Access tokens already issued stay valid until they expire.
    /// </remarks>
    /// <response code="204">Done.</response>
    /// <response code="400">The payload failed validation.</response>
    /// <response code="401">No valid access token was sent.</response>
    [HttpPost("logout")]
    [Authorize]
    [Consumes("application/json")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    public async Task<ActionResult> Logout([FromBody] LogoutRequest request, CancellationToken cancellationToken)
    {
        var error = await service.LogoutAsync(request, cancellationToken);
        return error is null ? NoContent() : this.ToProblem(error);
    }
}
