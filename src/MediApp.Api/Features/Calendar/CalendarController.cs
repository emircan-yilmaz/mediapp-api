using MediApp.Api.Common;
using MediApp.Api.Features.Profiles;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace MediApp.Api.Features.Calendar;

[ApiController]
[Authorize]
[Route("v1/profiles/{profileId:guid}/calendar")]
public sealed class CalendarController(ProfileAccessService access, CalendarService calendar) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<CalendarResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CalendarResponse>> Get(
        Guid profileId, [FromQuery, BindRequired] DateOnly from, [FromQuery, BindRequired] DateOnly to, CancellationToken ct)
    {
        if (await access.CheckAsync(profileId, User, edit: false, ct) is { } denied)
        {
            return denied;
        }

        if (!DateRange.IsValid(from, to))
        {
            ModelState.AddModelError(nameof(to), DateRange.Problem);
            return ValidationProblem(ModelState);
        }

        return await calendar.GetAsync(profileId, from, to, ct);
    }
}
