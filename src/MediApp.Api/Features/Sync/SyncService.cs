using MediApp.Api.Data;
using MediApp.Api.Features.Appointments;
using MediApp.Api.Features.Medications;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace MediApp.Api.Features.Sync;

public sealed class SyncService(AppDbContext db)
{
    // Callers check that the user may edit the profile.
    public async Task ApplyAsync(Guid profileId, Guid userId, ChangesRequest changes, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // One push per profile at a time, so nothing changes between the checks and the writes.
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM profiles WHERE id = {profileId} FOR UPDATE", ct);

        // Saved one table at a time, so the next table finds the parents of its rows.
        await ApplyMedicationsAsync(profileId, changes.Medications ?? [], ct);
        await ApplySchedulesAsync(profileId, changes.Schedules ?? [], ct);
        await ApplyAppointmentsAsync(profileId, changes.Appointments ?? [], ct);
        await AddDoseEventsAsync(profileId, userId, changes.DoseEvents ?? [], ct);

        await transaction.CommitAsync(ct);
    }

    private async Task ApplyMedicationsAsync(Guid profileId, IReadOnlyList<MedicationRow> rows, CancellationToken ct)
    {
        var ids = rows.Select(r => r.Id).ToList();
        var saved = await db.Medications.IgnoreQueryFilters([SoftDelete.Filter])
            .Where(m => ids.Contains(m.Id))
            .ToDictionaryAsync(m => m.Id, ct);

        foreach (var row in rows)
        {
            if (!saved.TryGetValue(row.Id, out var medication))
            {
                medication = new Medication
                {
                    Id = row.Id, ProfileId = profileId, Name = row.Name, CreatedAt = Instant.FromDateTimeOffset(row.CreatedAt),
                };
                medication.Apply(row);
                db.Medications.Add(medication);
                saved[row.Id] = medication;
            }
            else if (medication.ProfileId == profileId && Wins(row, medication.UpdatedAt, medication.DeletedAt))
            {
                medication.Apply(row);
            }
        }

        await db.SaveChangesAsync(ct);
    }

    private async Task ApplySchedulesAsync(Guid profileId, IReadOnlyList<ScheduleRow> rows, CancellationToken ct)
    {
        var ours = await OurMedicationsAsync(profileId, rows.Select(r => r.MedicationId), ct);
        var ids = rows.Select(r => r.Id).ToList();
        var saved = await db.Schedules.IgnoreQueryFilters([SoftDelete.Filter])
            .Where(s => ids.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, ct);

        foreach (var row in rows.Where(r => ours.Contains(r.MedicationId)))
        {
            if (!saved.TryGetValue(row.Id, out var schedule))
            {
                schedule = new Schedule
                {
                    Id = row.Id,
                    MedicationId = row.MedicationId,
                    DoseUnit = row.DoseUnit,
                    Rule = row.Rule,
                    CreatedAt = Instant.FromDateTimeOffset(row.CreatedAt),
                };
                schedule.Apply(row);
                db.Schedules.Add(schedule);
                saved[row.Id] = schedule;
            }
            else if (schedule.MedicationId == row.MedicationId && Wins(row, schedule.UpdatedAt, schedule.DeletedAt))
            {
                schedule.Apply(row);
            }
        }

        await db.SaveChangesAsync(ct);
    }

    private async Task ApplyAppointmentsAsync(Guid profileId, IReadOnlyList<AppointmentRow> rows, CancellationToken ct)
    {
        var ids = rows.Select(r => r.Id).ToList();
        var saved = await db.Appointments.IgnoreQueryFilters([SoftDelete.Filter])
            .Where(a => ids.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, ct);

        foreach (var row in rows)
        {
            if (!saved.TryGetValue(row.Id, out var appointment))
            {
                appointment = new Appointment
                {
                    Id = row.Id, ProfileId = profileId, Title = row.Title, CreatedAt = Instant.FromDateTimeOffset(row.CreatedAt),
                };
                appointment.Apply(row);
                db.Appointments.Add(appointment);
                saved[row.Id] = appointment;
            }
            else if (appointment.ProfileId == profileId && Wins(row, appointment.UpdatedAt, appointment.DeletedAt))
            {
                appointment.Apply(row);
            }
        }

        await db.SaveChangesAsync(ct);
    }

    private async Task AddDoseEventsAsync(Guid profileId, Guid userId, IReadOnlyList<DoseEventRow> rows, CancellationToken ct)
    {
        var ids = rows.Select(r => r.Id).ToList();
        var known = (await db.DoseEvents.Where(e => ids.Contains(e.Id)).Select(e => e.Id).ToListAsync(ct)).ToHashSet();
        var ours = await OurMedicationsAsync(profileId, rows.Select(r => r.MedicationId), ct);

        var scheduleIds = rows.Where(r => r.ScheduleId is not null).Select(r => r.ScheduleId!.Value).Distinct().ToList();
        var scheduleOwners = await db.Schedules.IgnoreQueryFilters([SoftDelete.Filter])
            .Where(s => scheduleIds.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, s => s.MedicationId, ct);

        var doses = rows.Where(r => r.ScheduledFor is not null).Select(r => Instant.FromDateTimeOffset(r.ScheduledFor!.Value)).ToList();
        var marked = (await db.DoseEvents
                .Where(e => e.PreviousEventId == null && scheduleIds.Contains(e.ScheduleId!.Value) && doses.Contains(e.ScheduledFor!.Value))
                .Select(e => new { ScheduleId = e.ScheduleId!.Value, ScheduledFor = e.ScheduledFor!.Value })
                .ToListAsync(ct))
            .Select(e => (e.ScheduleId, e.ScheduledFor))
            .ToHashSet();

        var previousIds = rows.Where(r => r.PreviousEventId is not null).Select(r => r.PreviousEventId!.Value).ToList();
        var previous = (await db.DoseEvents
                .Where(e => previousIds.Contains(e.Id) && e.ProfileId == profileId)
                .Select(e => new { e.Id, e.MedicationId, e.ScheduleId, e.ScheduledFor })
                .ToListAsync(ct))
            .ToDictionary(e => e.Id, e => (e.MedicationId, e.ScheduleId, e.ScheduledFor));
        var replaced = (await db.DoseEvents
            .Where(e => e.PreviousEventId != null && previousIds.Contains(e.PreviousEventId.Value))
            .Select(e => e.PreviousEventId!.Value)
            .ToListAsync(ct)).ToHashSet();

        foreach (var row in rows)
        {
            if (known.Contains(row.Id) || !ours.Contains(row.MedicationId))
            {
                continue;
            }

            if (row.ScheduleId is { } scheduleId
                && (!scheduleOwners.TryGetValue(scheduleId, out var owner) || owner != row.MedicationId))
            {
                continue;
            }

            Instant? dose = row.ScheduledFor is { } at ? Instant.FromDateTimeOffset(at) : null;
            if (row.PreviousEventId is { } previousId)
            {
                // Pointing at another dose's event would leave that dose with two latest events.
                if (!previous.TryGetValue(previousId, out var before)
                    || before != (row.MedicationId, row.ScheduleId, dose)
                    || !replaced.Add(previousId))
                {
                    continue;
                }
            }
            else if (dose is { } planned && !marked.Add((row.ScheduleId!.Value, planned)))
            {
                continue;
            }

            db.DoseEvents.Add(row.ToDoseEvent(profileId, userId));
            known.Add(row.Id);
        }

        await db.SaveChangesAsync(ct);
    }

    // Deleted medications count too: a phone sends a medication's deletion before its schedules'.
    private async Task<HashSet<Guid>> OurMedicationsAsync(Guid profileId, IEnumerable<Guid> medicationIds, CancellationToken ct)
    {
        var ids = medicationIds.Distinct().ToList();
        return (await db.Medications.IgnoreQueryFilters([SoftDelete.Filter])
            .Where(m => ids.Contains(m.Id) && m.ProfileId == profileId)
            .Select(m => m.Id)
            .ToListAsync(ct)).ToHashSet();
    }

    // Deletions win; otherwise the phone wins if the row is as it last saw it, or if its edit is newer.
    private static bool Wins(IEditedRow row, Instant savedUpdatedAt, Instant? savedDeletedAt) =>
        savedDeletedAt is null
        && (row.DeletedAt is not null
            || row.ServerUpdatedAt is { } seen && Instant.FromDateTimeOffset(seen) == savedUpdatedAt
            || Instant.FromDateTimeOffset(row.UpdatedAt) > savedUpdatedAt);
}
