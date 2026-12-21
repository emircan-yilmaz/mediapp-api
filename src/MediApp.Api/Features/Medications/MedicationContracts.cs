using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using MediApp.Scheduling;

namespace MediApp.Api.Features.Medications;

// Id is optional, so a medication created offline keeps its own.
public sealed record CreateMedicationRequest(
    Guid? Id,
    [StringLength(100, MinimumLength = 1)] string Name,
    [property: JsonRequired] MedicationForm Form,
    [StringLength(50)] string? Strength,
    [StringLength(500)] string? Notes,
    [RegularExpression("^#[0-9A-Fa-f]{6}$")] string? Color,
    DateOnly? ExpiryDate,
    DateOnly? OpenedOn,
    [Range(1, 3650)] int? DiscardDaysAfterOpening,
    [MaxLength(10)] IReadOnlyList<ScheduleRequest>? Schedules);

public sealed record UpdateMedicationRequest(
    [StringLength(100, MinimumLength = 1)] string Name,
    [property: JsonRequired] MedicationForm Form,
    [StringLength(50)] string? Strength,
    [StringLength(500)] string? Notes,
    [RegularExpression("^#[0-9A-Fa-f]{6}$")] string? Color,
    DateOnly? ExpiryDate,
    DateOnly? OpenedOn,
    [Range(1, 3650)] int? DiscardDaysAfterOpening,
    [property: JsonRequired] bool Archived);

// Id is only read when the schedule is created.
public sealed record ScheduleRequest(
    Guid? Id,
    [property: JsonRequired] DateOnly StartDate,
    DateOnly? EndDate,
    [Range(0.01, 1000)] decimal DoseAmount,
    [StringLength(32, MinimumLength = 1)] string DoseUnit,
    [StringLength(200)] string? Instructions,
    ScheduleRule Rule) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) => Check(StartDate, EndDate, Rule);

    internal static IEnumerable<ValidationResult> Check(DateOnly startDate, DateOnly? endDate, ScheduleRule? rule)
    {
        if (startDate.Year is < 2000 or > 2100)
        {
            yield return new ValidationResult("StartDate must be between 2000 and 2100.", [nameof(StartDate)]);
        }

        if (endDate < startDate)
        {
            yield return new ValidationResult("EndDate cannot be before StartDate.", [nameof(EndDate)]);
        }

        // A missing rule is already reported as a missing required value.
        foreach (var error in rule?.Validate() ?? [])
        {
            yield return new ValidationResult(error, [nameof(Rule)]);
        }
    }
}

public sealed record MedicationResponse(
    Guid Id,
    Guid ProfileId,
    string Name,
    MedicationForm Form,
    string? Strength,
    string? Notes,
    string? Color,
    DateOnly? ExpiryDate,
    DateOnly? OpenedOn,
    int? DiscardDaysAfterOpening,
    bool Archived,
    IReadOnlyList<ScheduleResponse> Schedules,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record ScheduleResponse(
    Guid Id,
    Guid MedicationId,
    DateOnly StartDate,
    DateOnly? EndDate,
    decimal DoseAmount,
    string DoseUnit,
    string? Instructions,
    ScheduleRule Rule);
