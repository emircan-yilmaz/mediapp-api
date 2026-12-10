using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace MediApp.Api.Features.Doses;

// Id makes retries safe. PreviousEventId is the latest event the client knows for the dose.
public sealed record RecordDoseRequest(
    Guid? Id,
    Guid MedicationId,
    Guid? ScheduleId,
    DateTimeOffset? ScheduledFor,
    [property: JsonRequired] DoseAction Action,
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

public sealed record RecordedBy(Guid UserId, string Name);

// CanTakeNow is null when no limit was entered; the app must not say a dose is fine then.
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
