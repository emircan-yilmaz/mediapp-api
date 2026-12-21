using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace MediApp.Api.Features.Appointments;

// Id is only read when the appointment is created.
public sealed record AppointmentRequest(
    Guid? Id,
    [StringLength(100, MinimumLength = 1)] string Title,
    [StringLength(200)] string? Location,
    [StringLength(500)] string? Notes,
    [property: JsonRequired] DateTimeOffset StartsAt,
    [MaxLength(5)] IReadOnlyList<AppointmentReminder>? Reminders) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) => Check(StartsAt, Reminders);

    internal static IEnumerable<ValidationResult> Check(DateTimeOffset startsAt, IReadOnlyList<AppointmentReminder>? reminders)
    {
        if (startsAt.Year is < 2000 or > 2100)
        {
            yield return new ValidationResult("StartsAt must be between 2000 and 2100.", [nameof(StartsAt)]);
        }

        if (reminders is null)
        {
            yield break;
        }

        if (reminders.Any(r => r is null))
        {
            yield return new ValidationResult("Reminders must not be null.", [nameof(Reminders)]);
        }
        else if (reminders.Distinct().Count() != reminders.Count)
        {
            yield return new ValidationResult("Reminders must not repeat.", [nameof(Reminders)]);
        }
    }
}

public sealed record AppointmentSeriesRequest(
    AppointmentRequest First,
    [Range(1, 365)] int EveryDays,
    [Range(2, 100)] int Count);

public sealed record AppointmentResponse(
    Guid Id,
    Guid ProfileId,
    Guid? SeriesId,
    string Title,
    string? Location,
    string? Notes,
    DateTimeOffset StartsAt,
    IReadOnlyList<AppointmentReminder> Reminders,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);
