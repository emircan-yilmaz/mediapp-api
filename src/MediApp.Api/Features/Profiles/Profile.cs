using MediApp.Api.Data;
using MediApp.Api.Features.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NodaTime;

namespace MediApp.Api.Features.Profiles;

/// <summary>
/// A person whose medications are tracked: either someone with their own account (<see cref="UserId"/>)
/// or someone without one, like a child managed by a parent.
/// </summary>
public sealed class Profile : IHasTimestamps
{
    public Guid Id { get; init; }
    public Guid? UserId { get; init; }
    public required string DisplayName { get; set; }
    public required DateTimeZone TimeZone { get; set; }
    public Instant CreatedAt { get; set; }
    public Instant UpdatedAt { get; set; }
    public Instant? DeletedAt { get; set; }
}

public sealed class ProfileConfiguration : IEntityTypeConfiguration<Profile>
{
    public void Configure(EntityTypeBuilder<Profile> builder)
    {
        builder.ToTable("profiles");
        builder.Property(p => p.DisplayName).HasMaxLength(100);
        builder.Property(p => p.TimeZone)
            .HasConversion(zone => zone.Id, id => DateTimeZoneProviders.Tzdb[id])
            .HasMaxLength(64);
        builder.HasOne<AppUser>().WithOne().HasForeignKey<Profile>(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
