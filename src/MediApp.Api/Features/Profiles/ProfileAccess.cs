using System.Security.Claims;
using MediApp.Api.Common;
using MediApp.Api.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MediApp.Api.Features.Profiles;

/// <summary>Decides, from profile_members, what an account may do on a profile.</summary>
public sealed class ProfileAccess(AppDbContext db)
{
    /// <summary>
    /// Null when the account may go ahead. Otherwise the response to return: 404 when it has no access at all,
    /// so it cannot even learn that the profile exists, and 403 when it may only look.
    /// </summary>
    public async Task<ActionResult?> CheckAsync(Guid profileId, ClaimsPrincipal user, bool edit, CancellationToken ct)
    {
        var userId = user.GetUserId();
        var member = await db.ProfileMembers
            .AsNoTracking()
            .SingleOrDefaultAsync(m => m.ProfileId == profileId && m.UserId == userId, ct);

        if (member is null)
        {
            return new NotFoundResult();
        }

        return edit && member.Role is not (ProfileRole.Owner or ProfileRole.Caregiver) ? new ForbidResult() : null;
    }
}
