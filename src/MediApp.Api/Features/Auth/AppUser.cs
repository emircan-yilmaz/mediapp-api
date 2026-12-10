using MediApp.Api.Data;
using Microsoft.AspNetCore.Identity;
using NodaTime;

namespace MediApp.Api.Features.Auth;

public sealed class AppUser : IdentityUser<Guid>, IHasTimestamps
{
    public Instant CreatedAt { get; set; }
    public Instant UpdatedAt { get; set; }
}
