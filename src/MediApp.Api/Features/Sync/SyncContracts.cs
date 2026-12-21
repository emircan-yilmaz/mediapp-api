using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using MediApp.Api.Features.Appointments;
using MediApp.Api.Features.Doses;
using MediApp.Api.Features.Medications;
using MediApp.Scheduling;

namespace MediApp.Api.Features.Sync;

public sealed record ChangesResponse(
    IReadOnlyList<MedicationRow> Medications,
    IReadOnlyList<ScheduleRow> Schedules,
    IReadOnlyList<DoseEventRow> DoseEvents,
    IReadOnlyList<AppointmentRow> Appointments,
    long Cursor,
    bool HasMore);

public sealed record ChangesRequest(
    [MaxLength(ChangesRequest.MaxRows)] IReadOnlyList<MedicationRow>? Medications,
    [MaxLength(ChangesRequest.MaxRows)] IReadOnlyList<ScheduleRow>? Schedules,
    [MaxLength(ChangesRequest.MaxRows)] IReadOnlyList<DoseEventRow>? DoseEvents,
    [MaxLength(ChangesRequest.MaxRows)] IReadOnlyList<AppointmentRow>? Appointments) : IValidatableObject
{
    public const int MaxRows = 500;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        IEnumerable<object?>[] lists = [Medications ?? [], Schedules ?? [], DoseEvents ?? [], Appointments ?? []];
        if (lists.Any(rows => rows.Contains(null)))
        {
            yield return new ValidationResult("Rows must not be null.");
        }
    }
}

// ServerUpdatedAt: the row's updatedAt as the phone last saw it; only phones send it.
public interface IEditedRow
{
    DateTimeOffset UpdatedAt { get; }
    DateTimeOffset? DeletedAt { get; }
    DateTimeOffset? ServerUpdatedAt { get; }
}

public sealed record MedicationRow(
    [property: JsonRequired] Guid Id,
    [StringLength(100, MinimumLength = 1)] string Name,
    [property: JsonRequired] MedicationForm Form,
    [StringLength(50)] string? Strength,
    [StringLength(500)] string? Notes,
    [RegularExpression("^#[0-9A-Fa-f]{6}$")] string? Color,
    DateOnly? ExpiryDate,
    DateOnly? OpenedOn,
    [Range(1, 3650)] int? DiscardDaysAfterOpening,
    DateTimeOffset? ArchivedAt,
    [property: JsonRequired] DateTimeOffset CreatedAt,
    [property: JsonRequired] DateTimeOffset UpdatedAt,
    DateTimeOffset? DeletedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? ServerUpdatedAt = null)
    : IEditedRow;

public sealed record ScheduleRow(
    [property: JsonRequired] Guid Id,
    [property: JsonRequired] Guid MedicationId,
    [property: JsonRequired] DateOnly StartDate,
    DateOnly? EndDate,
    [Range(0.01, 1000)] decimal DoseAmount,
    [StringLength(32, MinimumLength = 1)] string DoseUnit,
    [StringLength(200)] string? Instructions,
    ScheduleRule Rule,
    [property: JsonRequired] DateTimeOffset CreatedAt,
    [property: JsonRequired] DateTimeOffset UpdatedAt,
    DateTimeOffset? DeletedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? ServerUpdatedAt = null)
    : IEditedRow, IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
        ScheduleRequest.Check(StartDate, EndDate, Rule);
}

public sealed record DoseEventRow(
    [property: JsonRequired] Guid Id,
    [property: JsonRequired] Guid MedicationId,
    Guid? ScheduleId,
    DateTimeOffset? ScheduledFor,
    [property: JsonRequired] DoseAction Action,
    [property: JsonRequired] DateTimeOffset OccurredAt,
    Guid? PreviousEventId,
    [property: JsonRequired] DoseEventSource Source,
    [property: JsonRequired] DateTimeOffset CreatedAt) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
        RecordDoseRequest.Check(MedicationId, ScheduleId, ScheduledFor, Action, PreviousEventId);
}

public sealed record AppointmentRow(
    [property: JsonRequired] Guid Id,
    Guid? SeriesId,
    [StringLength(100, MinimumLength = 1)] string Title,
    [StringLength(200)] string? Location,
    [StringLength(500)] string? Notes,
    [property: JsonRequired] DateTimeOffset StartsAt,
    [MaxLength(5)] IReadOnlyList<AppointmentReminder> Reminders,
    DateTimeOffset? ArchivedAt,
    [property: JsonRequired] DateTimeOffset CreatedAt,
    [property: JsonRequired] DateTimeOffset UpdatedAt,
    DateTimeOffset? DeletedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? ServerUpdatedAt = null)
    : IEditedRow, IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
        AppointmentRequest.Check(StartsAt, Reminders);
}
