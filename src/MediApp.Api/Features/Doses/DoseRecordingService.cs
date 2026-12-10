using MediApp.Api.Data;
using MediApp.Api.Features.Medications;
using MediApp.Api.Features.Profiles;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using Npgsql;

namespace MediApp.Api.Features.Doses;

public sealed class DoseRecordingService(AppDbContext db, DoseHistoryService history, IClock clock)
{
    private static readonly Duration ClockTolerance = Duration.FromMinutes(5);

    // Callers check access to the profile first.
    public async Task<DoseRecordResult> RecordAsync(
        Profile profile, RecordDoseRequest request, Guid recordedBy, CancellationToken ct)
    {
        // A retry gets the same answer.
        if (await FindAsync(profile.Id, request.Id, ct) is { } existing)
        {
            return new DoseRecordResult.AlreadyRecorded(existing);
        }

        var medication = await db.Medications.AsNoTracking()
            .SingleOrDefaultAsync(m => m.Id == request.MedicationId && m.ProfileId == profile.Id, ct);
        if (medication is null)
        {
            return new DoseRecordResult.Invalid(nameof(request.MedicationId), "There is no such medication on this profile.");
        }

        Schedule? schedule = null;
        if (request.ScheduleId is { } scheduleId)
        {
            schedule = await db.Schedules.AsNoTracking()
                .SingleOrDefaultAsync(s => s.Id == scheduleId && s.MedicationId == medication.Id, ct);
            if (schedule is null)
            {
                return new DoseRecordResult.Invalid(nameof(request.ScheduleId), "There is no such schedule on this medication.");
            }
        }

        Instant? scheduledFor = request.ScheduledFor is { } planned ? Instant.FromDateTimeOffset(planned) : null;
        if (scheduledFor is { } dose && !await history.IsPlannedAsync(schedule!, profile.TimeZone, dose, ct))
        {
            return new DoseRecordResult.Invalid(nameof(request.ScheduledFor), "This is not a planned dose of the schedule.");
        }

        DoseEvent? latest;
        if (scheduledFor is { } plannedDose)
        {
            latest = await history.LatestForDoseAsync(schedule!.Id, plannedDose, ct);
        }
        else if (request.PreviousEventId is { } previousId)
        {
            var previous = await db.DoseEvents.AsNoTracking().SingleOrDefaultAsync(
                e => e.Id == previousId && e.MedicationId == medication.Id && e.ScheduledFor == null, ct);
            if (previous is null)
            {
                return new DoseRecordResult.Invalid(
                    nameof(request.PreviousEventId), "There is no such extra dose of this medication.");
            }

            latest = await history.LatestFromAsync(previous, ct);
        }
        else
        {
            latest = null;
        }

        if (latest?.Id != request.PreviousEventId)
        {
            // A retry misses its first copy in the check above while that is still being saved.
            return await FindAsync(profile.Id, request.Id, ct) is { } justSaved
                ? new DoseRecordResult.AlreadyRecorded(justSaved)
                : new DoseRecordResult.Conflict(latest);
        }

        if (request.Action == DoseAction.Undone && latest?.Action == DoseAction.Undone)
        {
            return new DoseRecordResult.Invalid(nameof(request.Action), "The dose is already unmarked; there is nothing to undo.");
        }

        var now = clock.GetCurrentInstant();
        var occurredAt = request.Action == DoseAction.Taken && request.OccurredAt is { } taken
            ? Instant.FromDateTimeOffset(taken)
            : now;
        if (occurredAt > now + ClockTolerance)
        {
            return new DoseRecordResult.Invalid(nameof(request.OccurredAt), "A dose cannot be taken in the future.");
        }

        var doseEvent = new DoseEvent
        {
            Id = request.Id ?? Guid.CreateVersion7(),
            ProfileId = profile.Id,
            MedicationId = medication.Id,
            ScheduleId = schedule?.Id,
            ScheduledFor = scheduledFor,
            Action = request.Action,
            OccurredAt = occurredAt,
            PreviousEventId = request.PreviousEventId,
            RecordedByUserId = recordedBy,
            Source = request.Source,
            CreatedAt = now,
        };
        db.DoseEvents.Add(doseEvent);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Otherwise a later save in this request would try it again.
            db.Entry(doseEvent).State = EntityState.Detached;
            if (await FindAsync(profile.Id, request.Id, ct) is { } sameEvent)
            {
                return new DoseRecordResult.AlreadyRecorded(sameEvent);
            }

            var winner = scheduledFor is { } contested
                ? await history.LatestForDoseAsync(schedule!.Id, contested, ct)
                : latest is null ? null : await history.LatestFromAsync(latest, ct);
            return new DoseRecordResult.Conflict(winner);
        }

        return new DoseRecordResult.Recorded(doseEvent);
    }

    private async Task<DoseEvent?> FindAsync(Guid profileId, Guid? id, CancellationToken ct) =>
        id is { } eventId
            ? await db.DoseEvents.AsNoTracking().SingleOrDefaultAsync(e => e.Id == eventId && e.ProfileId == profileId, ct)
            : null;
}

public abstract record DoseRecordResult
{
    public sealed record Recorded(DoseEvent Event) : DoseRecordResult;

    public sealed record AlreadyRecorded(DoseEvent Event) : DoseRecordResult;

    public sealed record Conflict(DoseEvent? Current) : DoseRecordResult;

    public sealed record Invalid(string Field, string Message) : DoseRecordResult;
}
