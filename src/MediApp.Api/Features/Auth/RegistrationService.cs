using MediApp.Api.Data;
using MediApp.Api.Features.Profiles;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using Npgsql;

namespace MediApp.Api.Features.Auth;

public sealed class RegistrationService(
    AppDbContext db, UserManager<AppUser> userManager, TokenService tokens, IClock clock)
{
    public async Task<RegistrationResult> RegisterAsync(RegisterRequest request, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var user = new AppUser { Id = Guid.CreateVersion7(), UserName = request.Email, Email = request.Email };
        IdentityResult result;
        try
        {
            result = await userManager.CreateAsync(user, request.Password);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two registrations with the same email at the same moment.
            return new RegistrationResult.EmailTaken();
        }

        if (!result.Succeeded)
        {
            if (result.Errors.Any(error => error.Code is "DuplicateEmail" or "DuplicateUserName"))
            {
                return new RegistrationResult.EmailTaken();
            }

            return new RegistrationResult.Invalid(result.Errors.ToList());
        }

        var profile = new Profile
        {
            Id = Guid.CreateVersion7(),
            UserId = user.Id,
            DisplayName = request.DisplayName,
            TimeZone = DateTimeZoneProviders.Tzdb[request.TimeZone],
        };
        db.Profiles.Add(profile);
        db.ProfileMembers.Add(new ProfileMember
        {
            ProfileId = profile.Id,
            UserId = user.Id,
            Role = ProfileRole.Owner,
            CreatedAt = clock.GetCurrentInstant(),
        });

        // Saves the profile too.
        var session = await tokens.StartSessionAsync(user, ct);
        await transaction.CommitAsync(ct);

        return new RegistrationResult.Registered(session);
    }
}

public abstract record RegistrationResult
{
    public sealed record Registered(AuthResponse Session) : RegistrationResult;

    public sealed record EmailTaken : RegistrationResult;

    public sealed record Invalid(IReadOnlyList<IdentityError> Errors) : RegistrationResult;
}
