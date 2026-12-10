using System.ComponentModel.DataAnnotations;

namespace MediApp.Api.Features.Appointments;

// Id is only read when the appointment is created.
public sealed record AppointmentRequest(
    Guid? Id,
    [StringLength(100, MinimumLength = 1)] string Title,
    [StringLength(200)] string? Location,
    [StringLength(500)] string? Notes,
    DateTimeOffset StartsAt,
    [MaxLength(5)] IReadOnlyList<int>? ReminderMinutes) : IValidatableObject
{
    private const int MaxReminderMinutes = 30 * 24 * 60;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        // A missing StartsAt arrives as year 1.
        if (StartsAt.Year is < 2000 or > 2100)
        {
            yield return new ValidationResult("StartsAt is required and must be between 2000 and 2100.", [nameof(StartsAt)]);
        }

        if (ReminderMinutes is null)
        {
            yield break;
        }

        if (ReminderMinutes.Any(minutes => minutes is < 0 or > MaxReminderMinutes))
        {
            yield return new ValidationResult("Reminders can be at most 30 days before.", [nameof(ReminderMinutes)]);
        }

        if (ReminderMinutes.Distinct().Count() != ReminderMinutes.Count)
        {
            yield return new ValidationResult("Reminders must not repeat.", [nameof(ReminderMinutes)]);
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
    IReadOnlyList<int> ReminderMinutes,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);
