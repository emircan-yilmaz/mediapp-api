using System.Diagnostics;
using MediApp.Api.Common;
using MediApp.Api.Data;
using MediApp.Api.Features.Profiles;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace MediApp.Api.Features.Doses;

[ApiController]
[Authorize]
[Route("v1/profiles/{profileId:guid}/dose-events")]
public sealed class DoseEventsController(AppDbContext db, ProfileAccess access, DoseRecorder recorder, DoseLedger ledger)
    : ControllerBase
{
    /// <summary>
    /// Marks a dose as taken or skipped, corrects a mark or undoes it. Each event names the event it replaces
    /// (<c>previousEventId</c>); when that is no longer the dose's latest event, someone else changed the dose
    /// first and the answer is 409 with the dose's current event.
    /// </summary>
    [HttpPost]
    [ProducesResponseType<DoseEventResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<DoseEventResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DoseEventResponse>> Record(Guid profileId, RecordDoseRequest request, CancellationToken ct)
    {
        if (await access.CheckAsync(profileId, User, edit: true, ct) is { } denied)
        {
            return denied;
        }

        var profile = await db.Profiles.AsNoTracking().SingleAsync(p => p.Id == profileId, ct);
        var zone = profile.TimeZone;

        return await recorder.RecordAsync(profile, request, User.GetUserId(), ct) switch
        {
            DoseRecordResult.Recorded recorded => Created((string?)null, await ToResponseAsync(recorded.Event, zone, ct)),
            DoseRecordResult.AlreadyRecorded existing => Ok(await ToResponseAsync(existing.Event, zone, ct)),
            DoseRecordResult.Conflict conflict => await ConflictAsync(conflict.Current, zone, ct),
            DoseRecordResult.Invalid invalid => Invalid(invalid.Field, invalid.Message),
            _ => throw new UnreachableException(),
        };
    }

    /// <summary>Every event between two dates (both included), corrections and undos too, in the order they happened.</summary>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<DoseEventResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<DoseEventResponse>>> List(
        Guid profileId, [FromQuery, BindRequired] DateOnly from, [FromQuery, BindRequired] DateOnly to, CancellationToken ct)
    {
        if (await access.CheckAsync(profileId, User, edit: false, ct) is { } denied)
        {
            return denied;
        }

        if (!DateRange.IsValid(from, to))
        {
            return Invalid(nameof(to), DateRange.Problem);
        }

        var zone = (await db.Profiles.AsNoTracking().SingleAsync(p => p.Id == profileId, ct)).TimeZone;
        var start = LocalDate.FromDateOnly(from).AtStartOfDayInZone(zone).ToInstant();
        var end = LocalDate.FromDateOnly(to).PlusDays(1).AtStartOfDayInZone(zone).ToInstant();

        var events = await db.DoseEvents.AsNoTracking()
            .Where(e => e.ProfileId == profileId && e.OccurredAt >= start && e.OccurredAt < end)
            .OrderBy(e => e.OccurredAt)
            .ThenBy(e => e.CreatedAt)
            .ToListAsync(ct);
        var names = await ledger.NamesAsync(events.Select(e => e.RecordedByUserId), ct);

        return Ok(events.Select(e => e.ToResponse(zone, names)).ToList());
    }

    private async Task<DoseEventResponse> ToResponseAsync(DoseEvent doseEvent, DateTimeZone zone, CancellationToken ct) =>
        doseEvent.ToResponse(zone, await ledger.NamesAsync([doseEvent.RecordedByUserId], ct));

    private async Task<ActionResult> ConflictAsync(DoseEvent? latest, DateTimeZone zone, CancellationToken ct)
    {
        var result = Problem(
            statusCode: StatusCodes.Status409Conflict,
            title: "The dose has changed since you last saw it.",
            detail: "'current' is the dose's latest event. Show it, and send previousEventId with its id to change the dose.");
        ((ProblemDetails)result.Value!).Extensions["current"] = latest is null ? null : await ToResponseAsync(latest, zone, ct);
        return result;
    }

    private ActionResult Invalid(string field, string message)
    {
        ModelState.AddModelError(field, message);
        return ValidationProblem(ModelState);
    }
}
