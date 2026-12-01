using MediApp.Api.Data;
using MediApp.Api.Features.Medications;
using MediApp.Scheduling;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace MediApp.Api.Features.Doses;

/// <summary>Reads dose events and works out the current state of each dose.</summary>
public sealed class DoseLedger(AppDbContext db)
{
    /// <summary>The last event of every history line: the ones no other event replaces.</summary>
    public static List<DoseEvent> Latest(IEnumerable<DoseEvent> events)
    {
        var all = events.ToList();
        var replaced = all.Where(e => e.PreviousEventId is not null).Select(e => e.PreviousEventId!.Value).ToHashSet();
        return all.Where(e => !replaced.Contains(e.Id)).ToList();
    }

    /// <summary>When each planned dose was taken, keyed by its planned instant; what the engine needs to shift a plan.</summary>
    public static Dictionary<Instant, Instant> TakenAt(IEnumerable<DoseEvent> latestOfOneSchedule) =>
        latestOfOneSchedule
            .Where(e => e.Action == DoseAction.Taken && e.ScheduledFor is not null)
            .ToDictionary(e => e.ScheduledFor!.Value, e => e.OccurredAt);

    public Task<List<DoseEvent>> EventsOfAsync(IReadOnlyCollection<Guid> medicationIds, CancellationToken ct) =>
        db.DoseEvents.AsNoTracking().Where(e => medicationIds.Contains(e.MedicationId)).ToListAsync(ct);

    /// <summary>The current event of a planned dose, or null when nothing was ever recorded for it.</summary>
    public async Task<DoseEvent?> LatestForDoseAsync(Guid scheduleId, Instant scheduledFor, CancellationToken ct)
    {
        var events = await db.DoseEvents
            .AsNoTracking()
            .Where(e => e.ScheduleId == scheduleId && e.ScheduledFor == scheduledFor)
            .ToListAsync(ct);
        return Latest(events).SingleOrDefault();
    }

    /// <summary>Follows a history line from <paramref name="start"/> to its current event.</summary>
    public async Task<DoseEvent> LatestFromAsync(DoseEvent start, CancellationToken ct)
    {
        var current = start;
        while (await db.DoseEvents.AsNoTracking().SingleOrDefaultAsync(e => e.PreviousEventId == current.Id, ct) is { } next)
        {
            current = next;
        }

        return current;
    }

    /// <summary>Whether <paramref name="scheduledFor"/> is one of the schedule's planned doses, shifts included.</summary>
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

    /// <summary>Display names of the people who recorded events: the names of their own profiles.</summary>
    public Task<Dictionary<Guid, string>> NamesAsync(IEnumerable<Guid?> userIds, CancellationToken ct)
    {
        var ids = userIds.OfType<Guid>().Distinct().ToList();
        return db.Profiles
            .AsNoTracking()
            .Where(p => p.UserId != null && ids.Contains(p.UserId.Value))
            .ToDictionaryAsync(p => p.UserId!.Value, p => p.DisplayName, ct);
    }
}

internal static class DoseMapping
{
    public static DoseEventResponse ToResponse(this DoseEvent e, DateTimeZone zone, IReadOnlyDictionary<Guid, string> names) => new(
        e.Id,
        e.MedicationId,
        e.ScheduleId,
        e.ScheduledFor?.InZone(zone).ToDateTimeOffset(),
        e.Action,
        e.OccurredAt.InZone(zone).ToDateTimeOffset(),
        e.PreviousEventId,
        RecordedBy(e.RecordedByUserId, names),
        e.Source,
        e.CreatedAt.InZone(zone).ToDateTimeOffset());

    public static RecordedBy? RecordedBy(Guid? userId, IReadOnlyDictionary<Guid, string> names) =>
        userId is { } id ? new RecordedBy(id, names.GetValueOrDefault(id, "")) : null;
}
