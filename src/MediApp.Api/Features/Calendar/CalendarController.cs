using System.Text.Json.Serialization;
using MediApp.Api.Common;
using MediApp.Api.Data;
using MediApp.Api.Features.Doses;
using MediApp.Api.Features.Medications;
using MediApp.Api.Features.Profiles;
using MediApp.Scheduling;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace MediApp.Api.Features.Calendar;

[ApiController]
[Authorize]
[Route("v1/profiles/{profileId:guid}/calendar")]
public sealed class CalendarController(AppDbContext db, ProfileAccess access, DoseLedger ledger, IClock clock) : ControllerBase
{
    /// <summary>
    /// Planned doses from one date to another (both included) in the profile's time zone, each with its state,
    /// and the doses taken outside the plan. Medications taken only when needed have no planned doses;
    /// archived ones are left out.
    /// </summary>
    [HttpGet]
    [ProducesResponseType<CalendarResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CalendarResponse>> Get(
        Guid profileId, [FromQuery, BindRequired] DateOnly from, [FromQuery, BindRequired] DateOnly to, CancellationToken ct)
    {
        if (await access.CheckAsync(profileId, User, edit: false, ct) is { } denied)
        {
            return denied;
        }

        if (!DateRange.IsValid(from, to))
        {
            ModelState.AddModelError(nameof(to), DateRange.Problem);
            return ValidationProblem(ModelState);
        }

        var zone = (await db.Profiles.AsNoTracking().SingleAsync(p => p.Id == profileId, ct)).TimeZone;
        var medications = await db.Medications
            .AsNoTracking()
            .Include(m => m.Schedules)
            .Where(m => m.ProfileId == profileId && m.ArchivedAt == null)
            .ToListAsync(ct);

        var latest = DoseLedger.Latest(await ledger.EventsOfAsync(medications.Select(m => m.Id).ToList(), ct));
        var latestByDose = latest
            .Where(e => e.ScheduledFor is not null)
            .ToDictionary(e => (e.ScheduleId!.Value, e.ScheduledFor!.Value));
        var names = await ledger.NamesAsync(latest.Select(e => e.RecordedByUserId), ct);
        var now = clock.GetCurrentInstant();

        var first = LocalDate.FromDateOnly(from);
        var last = LocalDate.FromDateOnly(to);
        var doses = medications
            .SelectMany(medication => medication.Schedules.SelectMany(schedule =>
            {
                var takenAt = DoseLedger.TakenAt(latest.Where(e => e.ScheduleId == schedule.Id));
                return Occurrences.Expand(schedule.ToDefinition(), zone, first, last, takenAt)
                    .Select(at => Planned(medication, schedule, at));
            }))
            .OrderBy(dose => dose.At)
            .ThenBy(dose => dose.MedicationName)
            .ToList();

        var windowStart = first.AtStartOfDayInZone(zone).ToInstant();
        var windowEnd = last.PlusDays(1).AtStartOfDayInZone(zone).ToInstant();
        var medicationNames = medications.ToDictionary(m => m.Id, m => m.Name);
        var extraDoses = latest
            .Where(e => e.ScheduledFor is null && e.Action == DoseAction.Taken)
            .Where(e => e.OccurredAt >= windowStart && e.OccurredAt < windowEnd)
            .OrderBy(e => e.OccurredAt)
            .Select(e => new ExtraDose(
                e.Id,
                e.MedicationId,
                medicationNames[e.MedicationId],
                e.OccurredAt.InZone(zone).ToDateTimeOffset(),
                DoseMapping.RecordedBy(e.RecordedByUserId, names)))
            .ToList();

        return new CalendarResponse(zone.Id, from, to, doses, extraDoses);

        PlannedDose Planned(Medication medication, Schedule schedule, ZonedDateTime at)
        {
            latestByDose.TryGetValue((schedule.Id, at.ToInstant()), out var current);
            var status = current?.Action switch
            {
                DoseAction.Taken => DoseStatus.Taken,
                DoseAction.Skipped => DoseStatus.Skipped,
                _ => at.ToInstant() > now ? DoseStatus.Upcoming : DoseStatus.Unmarked,
            };
            var marked = status is DoseStatus.Taken or DoseStatus.Skipped;

            return new PlannedDose(
                at.ToDateTimeOffset(),
                medication.Id,
                medication.Name,
                schedule.Id,
                schedule.DoseAmount,
                schedule.DoseUnit,
                schedule.Instructions,
                status,
                status == DoseStatus.Taken ? current!.OccurredAt.InZone(zone).ToDateTimeOffset() : null,
                current?.Id,
                marked ? DoseMapping.RecordedBy(current!.RecordedByUserId, names) : null);
        }
    }
}

public sealed record CalendarResponse(
    string TimeZone, DateOnly From, DateOnly To, IReadOnlyList<PlannedDose> Doses, IReadOnlyList<ExtraDose> ExtraDoses);

[JsonConverter(typeof(JsonStringEnumConverter<DoseStatus>))]
public enum DoseStatus
{
    /// <summary>Not marked and not due yet.</summary>
    [JsonStringEnumMemberName("upcoming")] Upcoming,

    /// <summary>Due, but not marked. Not called "missed": the dose may have been taken and simply not marked.</summary>
    [JsonStringEnumMemberName("unmarked")] Unmarked,

    [JsonStringEnumMemberName("taken")] Taken,
    [JsonStringEnumMemberName("skipped")] Skipped,
}

/// <param name="At">The planned time with its offset, such as 2026-12-01T08:00:00+03:00. Send it back as scheduledFor.</param>
/// <param name="EventId">The dose's latest event; send it as previousEventId to change the dose.</param>
public sealed record PlannedDose(
    DateTimeOffset At,
    Guid MedicationId,
    string MedicationName,
    Guid ScheduleId,
    decimal DoseAmount,
    string DoseUnit,
    string? Instructions,
    DoseStatus Status,
    DateTimeOffset? TakenAt,
    Guid? EventId,
    RecordedBy? RecordedBy);

/// <summary>A dose taken outside the plan, such as a painkiller taken when needed.</summary>
public sealed record ExtraDose(
    Guid EventId, Guid MedicationId, string MedicationName, DateTimeOffset TakenAt, RecordedBy? RecordedBy);
