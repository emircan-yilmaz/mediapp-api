using System.Security.Claims;
using MediApp.Api.Common;
using MediApp.Api.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MediApp.Api.Features.Profiles;

public sealed class ProfileAccessService(AppDbContext db)
{
    // null means allowed.
    public async Task<ActionResult?> CheckAsync(Guid profileId, ClaimsPrincipal user, bool edit, CancellationToken ct)
    {
        var userId = user.GetUserId();
        var member = await db.ProfileMembers
            .AsNoTracking()
            .SingleOrDefaultAsync(m => m.ProfileId == profileId && m.UserId == userId, ct);

        if (member is null)
        {
            // 404 instead of 403, so strangers can't learn the profile exists.
            return new NotFoundResult();
        }

        return edit && member.Role is not (ProfileRole.Owner or ProfileRole.Caregiver) ? new ForbidResult() : null;
    }
}
