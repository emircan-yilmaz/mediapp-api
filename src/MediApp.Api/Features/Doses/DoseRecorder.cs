using MediApp.Api.Data;
using MediApp.Api.Features.Medications;
using MediApp.Api.Features.Profiles;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using Npgsql;

namespace MediApp.Api.Features.Doses;

/// <summary>
/// Records dose events: checks that an event makes sense and that it builds on the dose's latest event, then
/// saves it. It knows nothing about HTTP, so a sync endpoint can record a batch of events by the same rules.
/// </summary>
public sealed class DoseRecorder(AppDbContext db, DoseLedger ledger, IClock clock)
{
    private static readonly Duration ClockTolerance = Duration.FromMinutes(5);

    /// <summary>
    /// Records one event on <paramref name="profile"/>. The caller has checked that the account may change the
    /// profile, and the request has passed its own validation (model binding runs it for every endpoint that
    /// takes one).
    /// </summary>
    public async Task<DoseRecordResult> RecordAsync(
        Profile profile, RecordDoseRequest request, Guid recordedBy, CancellationToken ct)
    {
        // A retry of an event that already arrived gets the same answer.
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
        if (scheduledFor is { } dose && !await ledger.IsPlannedAsync(schedule!, profile.TimeZone, dose, ct))
        {
            return new DoseRecordResult.Invalid(nameof(request.ScheduledFor), "This is not a planned dose of the schedule.");
        }

        // The dose's latest event, which the client has to know about before it may change the dose.
        DoseEvent? latest;
        if (scheduledFor is { } plannedDose)
        {
            latest = await ledger.LatestForDoseAsync(schedule!.Id, plannedDose, ct);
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

            latest = await ledger.LatestFromAsync(previous, ct);
        }
        else
        {
            latest = null;
        }

        if (latest?.Id != request.PreviousEventId)
        {
            // A retry that arrives while its first copy is being saved misses it in the check at the top, then
            // finds the dose changed. That change may be the event itself, so a retry still gets the same answer.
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
            // Someone else changed the dose (or sent this very event) a moment earlier. The event stays unsaved;
            // it is let go so that a later save in the same request does not try it again.
            db.Entry(doseEvent).State = EntityState.Detached;
            if (await FindAsync(profile.Id, request.Id, ct) is { } sameEvent)
            {
                return new DoseRecordResult.AlreadyRecorded(sameEvent);
            }

            var winner = scheduledFor is { } contested
                ? await ledger.LatestForDoseAsync(schedule!.Id, contested, ct)
                : latest is null ? null : await ledger.LatestFromAsync(latest, ct);
            return new DoseRecordResult.Conflict(winner);
        }

        return new DoseRecordResult.Recorded(doseEvent);
    }

    private async Task<DoseEvent?> FindAsync(Guid profileId, Guid? id, CancellationToken ct) =>
        id is { } eventId
            ? await db.DoseEvents.AsNoTracking().SingleOrDefaultAsync(e => e.Id == eventId && e.ProfileId == profileId, ct)
            : null;
}

/// <summary>What became of a dose event sent to <see cref="DoseRecorder"/>: one of the cases nested below.</summary>
public abstract record DoseRecordResult
{
    /// <summary>The event was saved.</summary>
    public sealed record Recorded(DoseEvent Event) : DoseRecordResult;

    /// <summary>An event with the same id had already arrived. This is that event; nothing new was saved.</summary>
    public sealed record AlreadyRecorded(DoseEvent Event) : DoseRecordResult;

    /// <summary>
    /// The event does not build on the dose's latest event: someone changed the dose first. <c>Current</c> is the
    /// dose's latest event, or null when nothing is recorded for the dose.
    /// </summary>
    public sealed record Conflict(DoseEvent? Current) : DoseRecordResult;

    /// <summary>The event breaks a rule. <c>Field</c> names the request field at fault; nothing was saved.</summary>
    public sealed record Invalid(string Field, string Message) : DoseRecordResult;
}
