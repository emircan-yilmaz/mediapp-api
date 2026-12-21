using MediApp.Api.Data;
using MediApp.Api.Features.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NodaTime;

namespace MediApp.Api.Features.Profiles;

public sealed class Profile : IHasTimestamps
{
    public Guid Id { get; init; }
    // null for someone without an account, like a child.
    public Guid? UserId { get; init; }
    public required string DisplayName { get; set; }
    public required DateTimeZone TimeZone { get; set; }
    public Instant CreatedAt { get; set; }
    public Instant UpdatedAt { get; set; }
    public Instant? DeletedAt { get; set; }

    // Last number the sync triggers gave to this profile's rows.
    public long SyncVersion { get; init; }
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
        builder.Property(p => p.SyncVersion).ValueGeneratedOnAddOrUpdate();
        builder.HasOne<AppUser>().WithOne().HasForeignKey<Profile>(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
