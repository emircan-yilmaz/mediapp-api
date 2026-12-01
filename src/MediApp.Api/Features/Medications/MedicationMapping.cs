using NodaTime;

namespace MediApp.Api.Features.Medications;

/// <summary>Moves values between the API's shapes and the stored entities.</summary>
internal static class MedicationMapping
{
    public static MedicationResponse ToResponse(this Medication medication) => new(
        medication.Id,
        medication.ProfileId,
        medication.Name,
        medication.Form,
        medication.Strength,
        medication.Notes,
        medication.Color,
        medication.ExpiryDate?.ToDateOnly(),
        medication.OpenedOn?.ToDateOnly(),
        medication.DiscardDaysAfterOpening,
        medication.ArchivedAt is not null,
        medication.Schedules.OrderBy(s => s.StartDate).Select(s => s.ToResponse()).ToList(),
        medication.CreatedAt.ToDateTimeOffset(),
        medication.UpdatedAt.ToDateTimeOffset());

    public static ScheduleResponse ToResponse(this Schedule schedule) => new(
        schedule.Id,
        schedule.MedicationId,
        schedule.StartDate.ToDateOnly(),
        schedule.EndDate?.ToDateOnly(),
        schedule.DoseAmount,
        schedule.DoseUnit,
        schedule.Instructions,
        schedule.Rule);

    public static Schedule ToSchedule(this ScheduleRequest request, Guid medicationId) => new()
    {
        Id = request.Id ?? Guid.CreateVersion7(),
        MedicationId = medicationId,
        StartDate = LocalDate.FromDateOnly(request.StartDate),
        EndDate = ToLocalDate(request.EndDate),
        DoseAmount = request.DoseAmount,
        DoseUnit = request.DoseUnit,
        Instructions = request.Instructions,
        Rule = request.Rule,
    };

    public static void Apply(this Schedule schedule, ScheduleRequest request)
    {
        schedule.StartDate = LocalDate.FromDateOnly(request.StartDate);
        schedule.EndDate = ToLocalDate(request.EndDate);
        schedule.DoseAmount = request.DoseAmount;
        schedule.DoseUnit = request.DoseUnit;
        schedule.Instructions = request.Instructions;
        schedule.Rule = request.Rule;
    }

    public static void Apply(this Medication medication, UpdateMedicationRequest request, Instant now)
    {
        medication.Name = request.Name;
        medication.Form = request.Form;
        medication.Strength = request.Strength;
        medication.Notes = request.Notes;
        medication.Color = request.Color;
        medication.ExpiryDate = ToLocalDate(request.ExpiryDate);
        medication.OpenedOn = ToLocalDate(request.OpenedOn);
        medication.DiscardDaysAfterOpening = request.DiscardDaysAfterOpening;
        medication.ArchivedAt = request.Archived ? medication.ArchivedAt ?? now : null;
    }

    public static LocalDate? ToLocalDate(DateOnly? date) => date is { } value ? LocalDate.FromDateOnly(value) : null;
}
