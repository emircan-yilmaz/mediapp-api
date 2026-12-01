using MediApp.Api.Data;
using MediApp.Api.Features.Profiles;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using Npgsql;

namespace MediApp.Api.Features.Medications;

[ApiController]
[Authorize]
[Route("v1")]
public sealed class SchedulesController(AppDbContext db, ProfileAccess access, IClock clock) : ControllerBase
{
    /// <summary>Adds a schedule to a medication, for example when the dose changes from a date on.</summary>
    [HttpPost("medications/{medicationId:guid}/schedules")]
    [ProducesResponseType<ScheduleResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ScheduleResponse>> Create(Guid medicationId, ScheduleRequest request, CancellationToken ct)
    {
        var profileId = await db.Medications
            .Where(m => m.Id == medicationId)
            .Select(m => (Guid?)m.ProfileId)
            .SingleOrDefaultAsync(ct);
        if (profileId is null)
        {
            return NotFound();
        }

        if (await access.CheckAsync(profileId.Value, User, edit: true, ct) is { } denied)
        {
            return denied;
        }

        var schedule = request.ToSchedule(medicationId);
        db.Schedules.Add(schedule);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "A schedule with this id already exists.");
        }

        return Created($"/v1/schedules/{schedule.Id}", schedule.ToResponse());
    }

    /// <summary>Replaces the schedule. To change a dose from a date on, end this schedule and add a new one.</summary>
    [HttpPut("schedules/{id:guid}")]
    [ProducesResponseType<ScheduleResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ScheduleResponse>> Update(Guid id, ScheduleRequest request, CancellationToken ct)
    {
        var schedule = await db.Schedules.Include(s => s.Medication).SingleOrDefaultAsync(s => s.Id == id, ct);
        if (schedule is null)
        {
            return NotFound();
        }

        if (await access.CheckAsync(schedule.Medication.ProfileId, User, edit: true, ct) is { } denied)
        {
            return denied;
        }

        schedule.Apply(request);
        await db.SaveChangesAsync(ct);
        return schedule.ToResponse();
    }

    [HttpDelete("schedules/{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var schedule = await db.Schedules.Include(s => s.Medication).SingleOrDefaultAsync(s => s.Id == id, ct);
        if (schedule is null)
        {
            return NotFound();
        }

        if (await access.CheckAsync(schedule.Medication.ProfileId, User, edit: true, ct) is { } denied)
        {
            return denied;
        }

        schedule.DeletedAt = clock.GetCurrentInstant();
        await db.SaveChangesAsync(ct);
        return NoContent();
    }
}
