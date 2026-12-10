using MediApp.Api.Data;
using MediApp.Api.Features.Doses;
using MediApp.Api.Features.Medications;
using MediApp.Scheduling;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace MediApp.Api.Features.Calendar;

public sealed class CalendarService(AppDbContext db, DoseHistoryService history, IClock clock)
{
    public async Task<CalendarResponse> GetAsync(Guid profileId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var zone = (await db.Profiles.AsNoTracking().SingleAsync(p => p.Id == profileId, ct)).TimeZone;
        var medications = await db.Medications
            .AsNoTracking()
            .Include(m => m.Schedules)
            .Where(m => m.ProfileId == profileId && m.ArchivedAt == null)
            .ToListAsync(ct);

        var latest = DoseHistoryService.Latest(await history.EventsOfAsync(medications.Select(m => m.Id).ToList(), ct));
        var latestByDose = latest
            .Where(e => e.ScheduledFor is not null)
            .ToDictionary(e => (e.ScheduleId!.Value, e.ScheduledFor!.Value));
        var names = await history.NamesAsync(latest.Select(e => e.RecordedByUserId), ct);
        var now = clock.GetCurrentInstant();

        var first = LocalDate.FromDateOnly(from);
        var last = LocalDate.FromDateOnly(to);
        var doses = medications
            .SelectMany(medication => medication.Schedules.SelectMany(schedule =>
            {
                var takenAt = DoseHistoryService.TakenAt(latest.Where(e => e.ScheduleId == schedule.Id));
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
