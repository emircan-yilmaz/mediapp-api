using MediApp.Api.Common;
using MediApp.Api.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MediApp.Api.Features.Me;

[ApiController]
[Route("v1/me")]
[Authorize]
public sealed class MeController(AppDbContext db) : ControllerBase
{
    /// <summary>Returns the signed-in account and its own profile.</summary>
    [HttpGet]
    [ProducesResponseType<MeResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<MeResponse>> Get(CancellationToken ct)
    {
        var userId = User.GetUserId();
        var email = await db.Users.Where(u => u.Id == userId).Select(u => u.Email).SingleOrDefaultAsync(ct);
        var profile = await db.Profiles.AsNoTracking().SingleOrDefaultAsync(p => p.UserId == userId, ct);
        if (email is null || profile is null)
        {
            // The account was deleted after this token was issued.
            return NotFound();
        }

        return new MeResponse(userId, email, new ProfileResponse(profile.Id, profile.DisplayName, profile.TimeZone.Id));
    }
}
