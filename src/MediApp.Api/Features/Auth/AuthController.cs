using System.Diagnostics;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MediApp.Api.Features.Auth;

[ApiController]
[Route("v1/auth")]
[EnableRateLimiting(AuthSetup.RateLimitPolicy)]
public sealed class AuthController(
    Registration registration,
    UserManager<AppUser> userManager,
    SignInManager<AppUser> signInManager,
    TokenService tokens) : ControllerBase
{
    /// <summary>Creates an account and the person's own profile, then signs in.</summary>
    [HttpPost("register")]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Register(RegisterRequest request, CancellationToken ct) =>
        await registration.RegisterAsync(request, ct) switch
        {
            RegistrationResult.Registered registered => Created("/v1/me", registered.Session),
            RegistrationResult.EmailTaken => Problem(
                statusCode: StatusCodes.Status409Conflict, title: "An account with this email already exists."),
            RegistrationResult.Invalid invalid => Invalid(invalid.Errors),
            _ => throw new UnreachableException(),
        };

    [HttpPost("login")]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<AuthResponse>> Login(LoginRequest request, CancellationToken ct)
    {
        var user = await userManager.FindByEmailAsync(request.Email);
        if (user is null)
        {
            return InvalidCredentials();
        }

        var result = await signInManager.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        if (result.IsLockedOut)
        {
            return Problem(
                statusCode: StatusCodes.Status429TooManyRequests,
                title: "Too many failed attempts. Try again in a few minutes.");
        }

        if (!result.Succeeded)
        {
            return InvalidCredentials();
        }

        return await tokens.StartSessionAsync(user, ct);
    }

    /// <summary>Trades a refresh token for new tokens. The old refresh token stops working.</summary>
    [HttpPost("refresh")]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<AuthResponse>> Refresh(RefreshRequest request, CancellationToken ct)
    {
        var session = await tokens.RefreshAsync(request.RefreshToken, ct);
        if (session is null)
        {
            return Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "The refresh token is invalid or expired. Sign in again.");
        }

        return session;
    }

    /// <summary>Ends the session the refresh token belongs to.</summary>
    [HttpPost("logout")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Logout(RefreshRequest request, CancellationToken ct)
    {
        await tokens.EndSessionAsync(request.RefreshToken, ct);
        return NoContent();
    }

    /// <summary>A 400 that puts each of Identity's errors under the request field it is about.</summary>
    private ActionResult Invalid(IEnumerable<IdentityError> errors)
    {
        foreach (var error in errors)
        {
            var field = error.Code.StartsWith("Password", StringComparison.Ordinal)
                ? nameof(RegisterRequest.Password)
                : nameof(RegisterRequest.Email);
            ModelState.AddModelError(field, error.Description);
        }

        return ValidationProblem(ModelState);
    }

    private ObjectResult InvalidCredentials() =>
        Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Email or password is incorrect.");
}
