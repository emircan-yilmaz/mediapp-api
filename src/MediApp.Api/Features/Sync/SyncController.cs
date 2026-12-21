using System.ComponentModel.DataAnnotations;
using System.Data;
using MediApp.Api.Common;
using MediApp.Api.Data;
using MediApp.Api.Features.Profiles;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MediApp.Api.Features.Sync;

[ApiController]
[Authorize]
[Route("v1/profiles/{profileId:guid}/changes")]
public sealed class SyncController(AppDbContext db, ProfileAccessService access, SyncService sync) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Post(Guid profileId, ChangesRequest changes, CancellationToken ct)
    {
        if (await access.CheckAsync(profileId, User, edit: true, ct) is { } denied)
        {
            return denied;
        }

        await sync.ApplyAsync(profileId, User.GetUserId(), changes, ct);
        return NoContent();
    }

    [HttpGet]
    [ProducesResponseType<ChangesResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ChangesResponse>> Get(
        Guid profileId, long after = 0, [Range(1, 1000)] int limit = 500, CancellationToken ct = default)
    {
        if (await access.CheckAsync(profileId, User, edit: false, ct) is { } denied)
        {
            return denied;
        }

        // One snapshot for the four reads, or a page could hold a later write and skip an earlier one for good.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);

        // One more than a page from each table shows whether anything is left.
        var medications = await db.Medications.IgnoreQueryFilters([SoftDelete.Filter]).AsNoTracking()
            .Where(m => m.ProfileId == profileId && m.SyncVersion > after)
            .OrderBy(m => m.SyncVersion).Take(limit + 1).ToListAsync(ct);
        var schedules = await db.Schedules.IgnoreQueryFilters([SoftDelete.Filter]).AsNoTracking()
            .Where(s => s.Medication.ProfileId == profileId && s.SyncVersion > after)
            .OrderBy(s => s.SyncVersion).Take(limit + 1).ToListAsync(ct);
        var doseEvents = await db.DoseEvents.AsNoTracking()
            .Where(e => e.ProfileId == profileId && e.SyncVersion > after)
            .OrderBy(e => e.SyncVersion).Take(limit + 1).ToListAsync(ct);
        var appointments = await db.Appointments.IgnoreQueryFilters([SoftDelete.Filter]).AsNoTracking()
            .Where(a => a.ProfileId == profileId && a.SyncVersion > after)
            .OrderBy(a => a.SyncVersion).Take(limit + 1).ToListAsync(ct);

        // A profile hands out each number once, so the page ends at the limit-th smallest one.
        var versions = medications.Select(m => m.SyncVersion)
            .Concat(schedules.Select(s => s.SyncVersion))
            .Concat(doseEvents.Select(e => e.SyncVersion))
            .Concat(appointments.Select(a => a.SyncVersion))
            .Order()
            .ToList();
        var cursor = versions.Count == 0 ? after : versions[Math.Min(limit, versions.Count) - 1];

        return new ChangesResponse(
            [.. medications.Where(m => m.SyncVersion <= cursor).Select(m => m.ToRow())],
            [.. schedules.Where(s => s.SyncVersion <= cursor).Select(s => s.ToRow())],
            [.. doseEvents.Where(e => e.SyncVersion <= cursor).Select(e => e.ToRow())],
            [.. appointments.Where(a => a.SyncVersion <= cursor).Select(a => a.ToRow())],
            cursor,
            HasMore: versions.Count > limit);
    }
}
