using MediApp.Api.Data;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using Npgsql;

namespace MediApp.Api.Features.Appointments;

public sealed class AppointmentSeriesService(AppDbContext db)
{
    // null when the first appointment's id is already taken.
    public async Task<List<Appointment>?> CreateAsync(
        Guid profileId, DateTimeZone zone, AppointmentSeriesRequest request, CancellationToken ct)
    {
        var seriesId = request.First.Id ?? Guid.CreateVersion7();
        var start = Instant.FromDateTimeOffset(request.First.StartsAt).InZone(zone).LocalDateTime;

        var series = new List<Appointment>();
        for (var i = 0; i < request.Count; i++)
        {
            // Days are added to the local time, so 10:00 stays 10:00 across daylight saving.
            var startsAt = start.PlusDays(i * request.EveryDays).InZoneLeniently(zone).ToDateTimeOffset();
            var appointment = (request.First with { Id = i == 0 ? seriesId : null, StartsAt = startsAt }).ToAppointment(profileId);
            appointment.SeriesId = seriesId;
            series.Add(appointment);
        }

        db.Appointments.AddRange(series);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return null;
        }

        return series;
    }
}
