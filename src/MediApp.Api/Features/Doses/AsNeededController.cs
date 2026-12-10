using MediApp.Api.Data;
using MediApp.Api.Features.Profiles;
using MediApp.Scheduling;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace MediApp.Api.Features.Doses;

[ApiController]
[Authorize]
[Route("v1/profiles/{profileId:guid}/as-needed")]
public sealed class AsNeededController(
    AppDbContext db, ProfileAccessService access, DoseHistoryService history, IClock clock) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<AsNeededResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<AsNeededResponse>>> Get(Guid profileId, CancellationToken ct)
    {
        if (await access.CheckAsync(profileId, User, edit: false, ct) is { } denied)
        {
            return denied;
        }

        var zone = (await db.Profiles.AsNoTracking().SingleAsync(p => p.Id == profileId, ct)).TimeZone;
        var now = clock.GetCurrentInstant();
        var today = now.InZone(zone).Date;

        var medications = await db.Medications
            .AsNoTracking()
            .Include(m => m.Schedules)
            .Where(m => m.ProfileId == profileId && m.ArchivedAt == null)
            .OrderBy(m => m.Name)
            .ToListAsync(ct);
        var latest = DoseHistoryService.Latest(await history.EventsOfAsync(medications.Select(m => m.Id).ToList(), ct));

        var result = new List<AsNeededResponse>();
        foreach (var medication in medications)
        {
            // Every taken dose counts toward the limits, planned or not.
            var takenAt = latest
                .Where(e => e.MedicationId == medication.Id && e.Action == DoseAction.Taken)
                .Select(e => e.OccurredAt)
                .ToList();
            var current = medication.Schedules.Where(s => s.StartDate <= today && (s.EndDate is null || s.EndDate >= today));

            foreach (var schedule in current)
            {
                if (schedule.Rule is not AsNeededRule rule)
                {
                    continue;
                }

                var status = AsNeeded.StatusAt(rule, takenAt, now);
                result.Add(new AsNeededResponse(
                    medication.Id,
                    medication.Name,
                    schedule.Id,
                    rule.MinHoursBetween,
                    rule.MaxPerDay,
                    status.LastTakenAt?.InZone(zone).ToDateTimeOffset(),
                    status.NextAllowedAt?.InZone(zone).ToDateTimeOffset(),
                    status.TakenInLast24Hours,
                    status.CanTakeNow));
            }
        }

        return Ok(result);
    }
}
