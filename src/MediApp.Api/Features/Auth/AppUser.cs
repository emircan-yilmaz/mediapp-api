using MediApp.Api.Data;
using Microsoft.AspNetCore.Identity;
using NodaTime;

namespace MediApp.Api.Features.Auth;

/// <summary>A sign-in account. Medications belong to profiles, not to accounts.</summary>
public sealed class AppUser : IdentityUser<Guid>, IHasTimestamps
{
    public Instant CreatedAt { get; set; }
    public Instant UpdatedAt { get; set; }
}
