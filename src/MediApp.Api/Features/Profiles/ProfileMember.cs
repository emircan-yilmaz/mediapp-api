using MediApp.Api.Features.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NodaTime;

namespace MediApp.Api.Features.Profiles;

public enum ProfileRole
{
    Owner,
    Caregiver,
    Viewer,
}

/// <summary>Gives an account access to a profile. Every access check goes through this table.</summary>
public sealed class ProfileMember
{
    public Guid ProfileId { get; init; }
    public Guid UserId { get; init; }
    public ProfileRole Role { get; init; }
    public Instant CreatedAt { get; init; }
}

public sealed class ProfileMemberConfiguration : IEntityTypeConfiguration<ProfileMember>
{
    public void Configure(EntityTypeBuilder<ProfileMember> builder)
    {
        builder.ToTable("profile_members", table =>
            table.HasCheckConstraint("ck_profile_members_role", "role IN ('owner', 'caregiver', 'viewer')"));
        builder.HasKey(m => new { m.ProfileId, m.UserId });
        builder.Property(m => m.Role)
            .HasConversion(role => role.ToString().ToLowerInvariant(), value => Enum.Parse<ProfileRole>(value, true))
            .HasMaxLength(16);
        builder.HasOne<Profile>().WithMany().HasForeignKey(m => m.ProfileId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(m => m.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(m => m.UserId);
    }
}
