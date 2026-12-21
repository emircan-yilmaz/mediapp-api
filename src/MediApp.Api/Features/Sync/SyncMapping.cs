using MediApp.Api.Features.Appointments;
using MediApp.Api.Features.Doses;
using MediApp.Api.Features.Medications;
using NodaTime;

namespace MediApp.Api.Features.Sync;

internal static class SyncMapping
{
    public static MedicationRow ToRow(this Medication medication) => new(
        medication.Id,
        medication.Name,
        medication.Form,
        medication.Strength,
        medication.Notes,
        medication.Color,
        medication.ExpiryDate?.ToDateOnly(),
        medication.OpenedOn?.ToDateOnly(),
        medication.DiscardDaysAfterOpening,
        medication.ArchivedAt?.ToDateTimeOffset(),
        medication.CreatedAt.ToDateTimeOffset(),
        medication.UpdatedAt.ToDateTimeOffset(),
        medication.DeletedAt?.ToDateTimeOffset());

    public static ScheduleRow ToRow(this Schedule schedule) => new(
        schedule.Id,
        schedule.MedicationId,
        schedule.StartDate.ToDateOnly(),
        schedule.EndDate?.ToDateOnly(),
        schedule.DoseAmount,
        schedule.DoseUnit,
        schedule.Instructions,
        schedule.Rule,
        schedule.CreatedAt.ToDateTimeOffset(),
        schedule.UpdatedAt.ToDateTimeOffset(),
        schedule.DeletedAt?.ToDateTimeOffset());

    public static DoseEventRow ToRow(this DoseEvent doseEvent) => new(
        doseEvent.Id,
        doseEvent.MedicationId,
        doseEvent.ScheduleId,
        doseEvent.ScheduledFor?.ToDateTimeOffset(),
        doseEvent.Action,
        doseEvent.OccurredAt.ToDateTimeOffset(),
        doseEvent.PreviousEventId,
        doseEvent.Source,
        doseEvent.CreatedAt.ToDateTimeOffset());

    public static AppointmentRow ToRow(this Appointment appointment) => new(
        appointment.Id,
        appointment.SeriesId,
        appointment.Title,
        appointment.Location,
        appointment.Notes,
        appointment.StartsAt.ToDateTimeOffset(),
        appointment.Reminders,
        appointment.ArchivedAt?.ToDateTimeOffset(),
        appointment.CreatedAt.ToDateTimeOffset(),
        appointment.UpdatedAt.ToDateTimeOffset(),
        appointment.DeletedAt?.ToDateTimeOffset());

    public static void Apply(this Medication medication, MedicationRow row)
    {
        medication.Name = row.Name;
        medication.Form = row.Form;
        medication.Strength = row.Strength;
        medication.Notes = row.Notes;
        medication.Color = row.Color;
        medication.ExpiryDate = MedicationMapping.ToLocalDate(row.ExpiryDate);
        medication.OpenedOn = MedicationMapping.ToLocalDate(row.OpenedOn);
        medication.DiscardDaysAfterOpening = row.DiscardDaysAfterOpening;
        medication.ArchivedAt = ToInstant(row.ArchivedAt);
        medication.UpdatedAt = Instant.FromDateTimeOffset(row.UpdatedAt);
        medication.DeletedAt = ToInstant(row.DeletedAt);
    }

    public static void Apply(this Schedule schedule, ScheduleRow row)
    {
        schedule.StartDate = LocalDate.FromDateOnly(row.StartDate);
        schedule.EndDate = MedicationMapping.ToLocalDate(row.EndDate);
        schedule.DoseAmount = row.DoseAmount;
        schedule.DoseUnit = row.DoseUnit;
        schedule.Instructions = row.Instructions;
        schedule.Rule = row.Rule;
        schedule.UpdatedAt = Instant.FromDateTimeOffset(row.UpdatedAt);
        schedule.DeletedAt = ToInstant(row.DeletedAt);
    }

    public static void Apply(this Appointment appointment, AppointmentRow row)
    {
        appointment.SeriesId = row.SeriesId;
        appointment.Title = row.Title;
        appointment.Location = row.Location;
        appointment.Notes = row.Notes;
        appointment.StartsAt = Instant.FromDateTimeOffset(row.StartsAt);
        appointment.Reminders = [.. row.Reminders];
        appointment.ArchivedAt = ToInstant(row.ArchivedAt);
        appointment.UpdatedAt = Instant.FromDateTimeOffset(row.UpdatedAt);
        appointment.DeletedAt = ToInstant(row.DeletedAt);
    }

    public static DoseEvent ToDoseEvent(this DoseEventRow row, Guid profileId, Guid recordedBy) => new()
    {
        Id = row.Id,
        ProfileId = profileId,
        MedicationId = row.MedicationId,
        ScheduleId = row.ScheduleId,
        ScheduledFor = ToInstant(row.ScheduledFor),
        Action = row.Action,
        OccurredAt = Instant.FromDateTimeOffset(row.OccurredAt),
        PreviousEventId = row.PreviousEventId,
        RecordedByUserId = recordedBy,
        Source = row.Source,
        CreatedAt = Instant.FromDateTimeOffset(row.CreatedAt),
    };

    private static Instant? ToInstant(DateTimeOffset? value) => value is { } at ? Instant.FromDateTimeOffset(at) : null;
}
