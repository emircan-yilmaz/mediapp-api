using System.Security.Claims;
using Microsoft.IdentityModel.JsonWebTokens;

namespace MediApp.Api.Common;

public static class ClaimsPrincipalExtensions
{
    /// <summary>The signed-in account's id, read from the access token's "sub" claim.</summary>
    public static Guid GetUserId(this ClaimsPrincipal principal) =>
        Guid.Parse(principal.FindFirstValue(JwtRegisteredClaimNames.Sub)
            ?? throw new InvalidOperationException("The access token has no 'sub' claim."));
}
