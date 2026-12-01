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
public sealed class AsNeededController(AppDbContext db, ProfileAccess access, DoseLedger ledger, IClock clock) : ControllerBase
{
    /// <summary>
    /// Medications taken when needed, each with where it stands now: the last dose, when the next one fits the
    /// limits and how many were taken in the last 24 hours. Every dose of the medication counts, planned or not.
    /// Only the limits the user entered apply; with none, nextAllowedAt and canTakeNow are null and the status only
    /// tells the last dose and the count. A dose outside the limits can still be recorded; warning about it is the
    /// app's job.
    /// </summary>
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
        var latest = DoseLedger.Latest(await ledger.EventsOfAsync(medications.Select(m => m.Id).ToList(), ct));

        var result = new List<AsNeededResponse>();
        foreach (var medication in medications)
        {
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

/// <param name="MinHoursBetween">Null when the user did not enter this limit.</param>
/// <param name="MaxPerDay">Null when the user did not enter this limit.</param>
/// <param name="NextAllowedAt">When the next dose first fits the limits; null when it fits now or there are no limits.</param>
/// <param name="CanTakeNow">
/// True when a dose now would stay within the limits. Null when no limit was entered: the app must not say a dose is fine.
/// </param>
public sealed record AsNeededResponse(
    Guid MedicationId,
    string MedicationName,
    Guid ScheduleId,
    int? MinHoursBetween,
    int? MaxPerDay,
    DateTimeOffset? LastTakenAt,
    DateTimeOffset? NextAllowedAt,
    int TakenInLast24Hours,
    bool? CanTakeNow);
