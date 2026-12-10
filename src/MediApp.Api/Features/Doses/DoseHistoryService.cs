using MediApp.Api.Data;
using MediApp.Api.Features.Medications;
using MediApp.Scheduling;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace MediApp.Api.Features.Doses;

public sealed class DoseHistoryService(AppDbContext db)
{
    // The events no other event replaces.
    public static List<DoseEvent> Latest(IEnumerable<DoseEvent> events)
    {
        var all = events.ToList();
        var replaced = all.Where(e => e.PreviousEventId is not null).Select(e => e.PreviousEventId!.Value).ToHashSet();
        return all.Where(e => !replaced.Contains(e.Id)).ToList();
    }

    // Planned time to taken time.
    public static Dictionary<Instant, Instant> TakenAt(IEnumerable<DoseEvent> latestOfOneSchedule) =>
        latestOfOneSchedule
            .Where(e => e.Action == DoseAction.Taken && e.ScheduledFor is not null)
            .ToDictionary(e => e.ScheduledFor!.Value, e => e.OccurredAt);

    // shortcut: reads the whole history since a late interval dose moves later ones; limit it when it grows.
    public Task<List<DoseEvent>> EventsOfAsync(IReadOnlyCollection<Guid> medicationIds, CancellationToken ct) =>
        db.DoseEvents.AsNoTracking().Where(e => medicationIds.Contains(e.MedicationId)).ToListAsync(ct);

    public async Task<DoseEvent?> LatestForDoseAsync(Guid scheduleId, Instant scheduledFor, CancellationToken ct)
    {
        var events = await db.DoseEvents
            .AsNoTracking()
            .Where(e => e.ScheduleId == scheduleId && e.ScheduledFor == scheduledFor)
            .ToListAsync(ct);
        return Latest(events).SingleOrDefault();
    }

    public async Task<DoseEvent> LatestFromAsync(DoseEvent start, CancellationToken ct)
    {
        var current = start;
        while (await db.DoseEvents.AsNoTracking().SingleOrDefaultAsync(e => e.PreviousEventId == current.Id, ct) is { } next)
        {
            current = next;
        }

        return current;
    }

    public async Task<bool> IsPlannedAsync(Schedule schedule, DateTimeZone zone, Instant scheduledFor, CancellationToken ct)
    {
        var events = await db.DoseEvents
            .AsNoTracking()
            .Where(e => e.ScheduleId == schedule.Id && e.ScheduledFor != null)
            .ToListAsync(ct);
        var day = scheduledFor.InZone(zone).Date;

        return Occurrences
            .Expand(schedule.ToDefinition(), zone, day.PlusDays(-1), day.PlusDays(1), TakenAt(Latest(events)))
            .Any(dose => dose.ToInstant() == scheduledFor);
    }

    public Task<Dictionary<Guid, string>> NamesAsync(IEnumerable<Guid?> userIds, CancellationToken ct)
    {
        var ids = userIds.OfType<Guid>().Distinct().ToList();
        return db.Profiles
            .AsNoTracking()
            .Where(p => p.UserId != null && ids.Contains(p.UserId.Value))
            .ToDictionaryAsync(p => p.UserId!.Value, p => p.DisplayName, ct);
    }
}
