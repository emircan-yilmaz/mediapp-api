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
public sealed class MedicationsController(AppDbContext db, ProfileAccess access, IClock clock) : ControllerBase
{
    /// <summary>The profile's medications with their schedules.</summary>
    [HttpGet("profiles/{profileId:guid}/medications")]
    [ProducesResponseType<IReadOnlyList<MedicationResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<MedicationResponse>>> List(
        Guid profileId, [FromQuery] bool includeArchived, CancellationToken ct)
    {
        if (await access.CheckAsync(profileId, User, edit: false, ct) is { } denied)
        {
            return denied;
        }

        var medications = await db.Medications
            .AsNoTracking()
            .Include(m => m.Schedules)
            .Where(m => m.ProfileId == profileId && (includeArchived || m.ArchivedAt == null))
            .OrderBy(m => m.Name)
            .ToListAsync(ct);

        return Ok(medications.Select(m => m.ToResponse()).ToList());
    }

    /// <summary>Adds a medication, optionally with its schedules.</summary>
    [HttpPost("profiles/{profileId:guid}/medications")]
    [ProducesResponseType<MedicationResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<MedicationResponse>> Create(
        Guid profileId, CreateMedicationRequest request, CancellationToken ct)
    {
        if (await access.CheckAsync(profileId, User, edit: true, ct) is { } denied)
        {
            return denied;
        }

        var medication = new Medication
        {
            Id = request.Id ?? Guid.CreateVersion7(),
            ProfileId = profileId,
            Name = request.Name,
            Form = request.Form,
            Strength = request.Strength,
            Notes = request.Notes,
            Color = request.Color,
            ExpiryDate = MedicationMapping.ToLocalDate(request.ExpiryDate),
            OpenedOn = MedicationMapping.ToLocalDate(request.OpenedOn),
            DiscardDaysAfterOpening = request.DiscardDaysAfterOpening,
        };
        medication.Schedules.AddRange((request.Schedules ?? []).Select(s => s.ToSchedule(medication.Id)));
        db.Medications.Add(medication);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "A medication or schedule with this id already exists.");
        }

        return CreatedAtAction(nameof(Get), new { id = medication.Id }, medication.ToResponse());
    }

    [HttpGet("medications/{id:guid}")]
    [ProducesResponseType<MedicationResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<MedicationResponse>> Get(Guid id, CancellationToken ct)
    {
        var medication = await db.Medications.AsNoTracking().Include(m => m.Schedules).SingleOrDefaultAsync(m => m.Id == id, ct);
        if (medication is null)
        {
            return NotFound();
        }

        if (await access.CheckAsync(medication.ProfileId, User, edit: false, ct) is { } denied)
        {
            return denied;
        }

        return medication.ToResponse();
    }

    /// <summary>Replaces the medication's details. Schedules are changed through their own endpoints.</summary>
    [HttpPut("medications/{id:guid}")]
    [ProducesResponseType<MedicationResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<MedicationResponse>> Update(Guid id, UpdateMedicationRequest request, CancellationToken ct)
    {
        var medication = await db.Medications.Include(m => m.Schedules).SingleOrDefaultAsync(m => m.Id == id, ct);
        if (medication is null)
        {
            return NotFound();
        }

        if (await access.CheckAsync(medication.ProfileId, User, edit: true, ct) is { } denied)
        {
            return denied;
        }

        medication.Apply(request, clock.GetCurrentInstant());
        await db.SaveChangesAsync(ct);
        return medication.ToResponse();
    }

    /// <summary>Deletes the medication and its schedules. The rows stay, marked as deleted, for sync.</summary>
    [HttpDelete("medications/{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var medication = await db.Medications.Include(m => m.Schedules).SingleOrDefaultAsync(m => m.Id == id, ct);
        if (medication is null)
        {
            return NotFound();
        }

        if (await access.CheckAsync(medication.ProfileId, User, edit: true, ct) is { } denied)
        {
            return denied;
        }

        var now = clock.GetCurrentInstant();
        medication.DeletedAt = now;
        foreach (var schedule in medication.Schedules)
        {
            schedule.DeletedAt = now;
        }

        await db.SaveChangesAsync(ct);
        return NoContent();
    }
}
