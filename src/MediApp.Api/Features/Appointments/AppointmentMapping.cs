using NodaTime;

namespace MediApp.Api.Features.Appointments;

internal static class AppointmentMapping
{
    public static AppointmentResponse ToResponse(this Appointment appointment, DateTimeZone zone) => new(
        appointment.Id,
        appointment.ProfileId,
        appointment.SeriesId,
        appointment.Title,
        appointment.Location,
        appointment.Notes,
        appointment.StartsAt.InZone(zone).ToDateTimeOffset(),
        appointment.ReminderMinutes,
        appointment.CreatedAt.ToDateTimeOffset(),
        appointment.UpdatedAt.ToDateTimeOffset());

    public static Appointment ToAppointment(this AppointmentRequest request, Guid profileId) => new()
    {
        Id = request.Id ?? Guid.CreateVersion7(),
        ProfileId = profileId,
        Title = request.Title,
        Location = request.Location,
        Notes = request.Notes,
        StartsAt = Instant.FromDateTimeOffset(request.StartsAt),
        ReminderMinutes = [.. request.ReminderMinutes ?? []],
    };

    public static void Apply(this Appointment appointment, AppointmentRequest request)
    {
        appointment.Title = request.Title;
        appointment.Location = request.Location;
        appointment.Notes = request.Notes;
        appointment.StartsAt = Instant.FromDateTimeOffset(request.StartsAt);
        appointment.ReminderMinutes = [.. request.ReminderMinutes ?? []];
    }
}
