using MediApp.Api.Data;
using MediApp.Api.Features.Profiles;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using Npgsql;

namespace MediApp.Api.Features.Appointments;

[ApiController]
[Authorize]
[Route("v1")]
public sealed class AppointmentsController(
    AppDbContext db, ProfileAccessService access, AppointmentSeriesService seriesService, IClock clock) : ControllerBase
{
    [HttpGet("profiles/{profileId:guid}/appointments")]
    [ProducesResponseType<IReadOnlyList<AppointmentResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<AppointmentResponse>>> List(Guid profileId, CancellationToken ct)
    {
        if (await access.CheckAsync(profileId, User, edit: false, ct) is { } denied)
        {
            return denied;
        }

        var zone = await ZoneAsync(profileId, ct);
        var appointments = await db.Appointments
            .AsNoTracking()
            .Where(a => a.ProfileId == profileId)
            .OrderBy(a => a.StartsAt)
            .ToListAsync(ct);

        return Ok(appointments.Select(a => a.ToResponse(zone)).ToList());
    }

    [HttpPost("profiles/{profileId:guid}/appointments")]
    [ProducesResponseType<AppointmentResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AppointmentResponse>> Create(Guid profileId, AppointmentRequest request, CancellationToken ct)
    {
        if (await access.CheckAsync(profileId, User, edit: true, ct) is { } denied)
        {
            return denied;
        }

        var appointment = request.ToAppointment(profileId);
        db.Appointments.Add(appointment);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return IdTaken();
        }

        return CreatedAtAction(
            nameof(Get), new { id = appointment.Id }, appointment.ToResponse(await ZoneAsync(profileId, ct)));
    }

    [HttpPost("profiles/{profileId:guid}/appointment-series")]
    [ProducesResponseType<IReadOnlyList<AppointmentResponse>>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<IReadOnlyList<AppointmentResponse>>> CreateSeries(
        Guid profileId, AppointmentSeriesRequest request, CancellationToken ct)
    {
        if (await access.CheckAsync(profileId, User, edit: true, ct) is { } denied)
        {
            return denied;
        }

        var zone = await ZoneAsync(profileId, ct);
        var series = await seriesService.CreateAsync(profileId, zone, request, ct);
        if (series is null)
        {
            return IdTaken();
        }

        return Created((string?)null, series.Select(a => a.ToResponse(zone)).ToList());
    }

    [HttpGet("appointments/{id:guid}")]
    [ProducesResponseType<AppointmentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AppointmentResponse>> Get(Guid id, CancellationToken ct)
    {
        var appointment = await db.Appointments.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id, ct);
        if (appointment is null)
        {
            return NotFound();
        }

        if (await access.CheckAsync(appointment.ProfileId, User, edit: false, ct) is { } denied)
        {
            return denied;
        }

        return appointment.ToResponse(await ZoneAsync(appointment.ProfileId, ct));
    }

    [HttpPut("appointments/{id:guid}")]
    [ProducesResponseType<AppointmentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AppointmentResponse>> Update(Guid id, AppointmentRequest request, CancellationToken ct)
    {
        var appointment = await db.Appointments.SingleOrDefaultAsync(a => a.Id == id, ct);
        if (appointment is null)
        {
            return NotFound();
        }

        if (await access.CheckAsync(appointment.ProfileId, User, edit: true, ct) is { } denied)
        {
            return denied;
        }

        appointment.Apply(request);
        await db.SaveChangesAsync(ct);
        return appointment.ToResponse(await ZoneAsync(appointment.ProfileId, ct));
    }

    [HttpDelete("appointments/{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var appointment = await db.Appointments.SingleOrDefaultAsync(a => a.Id == id, ct);
        if (appointment is null)
        {
            return NotFound();
        }

        if (await access.CheckAsync(appointment.ProfileId, User, edit: true, ct) is { } denied)
        {
            return denied;
        }

        appointment.DeletedAt = clock.GetCurrentInstant();
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    private Task<DateTimeZone> ZoneAsync(Guid profileId, CancellationToken ct) =>
        db.Profiles.Where(p => p.Id == profileId).Select(p => p.TimeZone).SingleAsync(ct);

    private ObjectResult IdTaken() =>
        Problem(statusCode: StatusCodes.Status409Conflict, title: "An appointment with this id already exists.");
}
