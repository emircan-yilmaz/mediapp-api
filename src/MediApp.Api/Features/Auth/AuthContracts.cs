using System.ComponentModel.DataAnnotations;
using MediApp.Api.Common;

namespace MediApp.Api.Features.Auth;

public static class PasswordRules
{
    public const int MinLength = 8;
    public const int MaxLength = 128;
}

public sealed record RegisterRequest(
    [EmailAddress, StringLength(254)] string Email,
    [StringLength(PasswordRules.MaxLength, MinimumLength = PasswordRules.MinLength)] string Password,
    [StringLength(100, MinimumLength = 1)] string DisplayName,
    [IanaTimeZone] string TimeZone);

public sealed record LoginRequest(string Email, string Password);

public sealed record RefreshRequest(string RefreshToken);

public sealed record AuthResponse(
    string AccessToken,
    DateTimeOffset AccessTokenExpiresAt,
    string RefreshToken,
    DateTimeOffset RefreshTokenExpiresAt);
