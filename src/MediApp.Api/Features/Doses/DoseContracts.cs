using System.ComponentModel.DataAnnotations;

namespace MediApp.Api.Features.Doses;

/// <param name="Id">Optional. Sending the same id again returns the event already recorded, so retries are safe.</param>
/// <param name="ScheduleId">Required for a planned dose; optional for a dose taken outside the plan.</param>
/// <param name="ScheduledFor">The planned dose, exactly as the calendar gave it. Leave out for a dose outside the plan.</param>
/// <param name="OccurredAt">When the dose was taken. Defaults to now; only read for "taken".</param>
/// <param name="PreviousEventId">The latest event the client knows for this dose. Leave out when it knows none.</param>
public sealed record RecordDoseRequest(
    Guid? Id,
    Guid MedicationId,
    Guid? ScheduleId,
    DateTimeOffset? ScheduledFor,
    DoseAction Action,
    DateTimeOffset? OccurredAt,
    Guid? PreviousEventId,
    DoseEventSource Source = DoseEventSource.App) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (MedicationId == Guid.Empty)
        {
            yield return new ValidationResult("MedicationId is required.", [nameof(MedicationId)]);
        }

        if (ScheduledFor is not null && ScheduleId is null)
        {
            yield return new ValidationResult("A planned dose needs its ScheduleId.", [nameof(ScheduleId)]);
        }

        if (Action == DoseAction.Skipped && ScheduledFor is null)
        {
            yield return new ValidationResult("Only planned doses can be skipped.", [nameof(ScheduledFor)]);
        }

        if (Action == DoseAction.Undone && PreviousEventId is null)
        {
            yield return new ValidationResult("An undo names the event it takes back.", [nameof(PreviousEventId)]);
        }
    }
}

/// <param name="ScheduledFor">The planned dose, in the profile's time zone.</param>
/// <param name="OccurredAt">When the dose was taken (or the event recorded), in the profile's time zone.</param>
public sealed record DoseEventResponse(
    Guid Id,
    Guid MedicationId,
    Guid? ScheduleId,
    DateTimeOffset? ScheduledFor,
    DoseAction Action,
    DateTimeOffset OccurredAt,
    Guid? PreviousEventId,
    RecordedBy? RecordedBy,
    DoseEventSource Source,
    DateTimeOffset RecordedAt);

/// <param name="Name">The display name of the person's own profile.</param>
public sealed record RecordedBy(Guid UserId, string Name);
