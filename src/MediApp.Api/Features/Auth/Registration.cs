using MediApp.Api.Data;
using MediApp.Api.Features.Profiles;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using Npgsql;

namespace MediApp.Api.Features.Auth;

/// <summary>
/// Opens an account: the Identity user, the person's own profile with its owner membership and the first
/// session, all in one transaction (decision 15). It knows nothing about HTTP.
/// </summary>
public sealed class Registration(AppDbContext db, UserManager<AppUser> userManager, TokenService tokens, IClock clock)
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
            // Two registrations with the same email arrived at the same moment.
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

        // Saves the profile together with the first refresh token, inside the same transaction.
        var session = await tokens.StartSessionAsync(user, ct);
        await transaction.CommitAsync(ct);

        return new RegistrationResult.Registered(session);
    }
}

/// <summary>What became of a registration: one of the cases nested below. Only a registered account is saved.</summary>
public abstract record RegistrationResult
{
    /// <summary>The account and its own profile exist, and the first session has started.</summary>
    public sealed record Registered(AuthResponse Session) : RegistrationResult;

    /// <summary>Another account already uses the email.</summary>
    public sealed record EmailTaken : RegistrationResult;

    /// <summary>Identity refused the email or the password.</summary>
    public sealed record Invalid(IReadOnlyList<IdentityError> Errors) : RegistrationResult;
}
