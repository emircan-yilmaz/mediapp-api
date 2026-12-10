using MediApp.Api.Data;
using MediApp.Api.Features.Profiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NodaTime;

namespace MediApp.Api.Features.Appointments;

public sealed class Appointment : IHasTimestamps
{
    public Guid Id { get; init; }
    public Guid ProfileId { get; init; }

    // The id of the series' first appointment; null outside a series.
    public Guid? SeriesId { get; set; }

    public required string Title { get; set; }
    public string? Location { get; set; }
    public string? Notes { get; set; }
    public Instant StartsAt { get; set; }

    // Minutes before StartsAt, such as 1440 and 120.
    public List<int> ReminderMinutes { get; set; } = [];

    public Instant CreatedAt { get; set; }
    public Instant UpdatedAt { get; set; }
    public Instant? DeletedAt { get; set; }
}

public sealed class AppointmentConfiguration : IEntityTypeConfiguration<Appointment>
{
    public void Configure(EntityTypeBuilder<Appointment> builder)
    {
        builder.ToTable("appointments");
        builder.Property(a => a.Title).HasMaxLength(100);
        builder.Property(a => a.Location).HasMaxLength(200);
        builder.Property(a => a.Notes).HasMaxLength(500);
        builder.HasIndex(a => new { a.ProfileId, a.StartsAt });
        builder.HasOne<Profile>().WithMany().HasForeignKey(a => a.ProfileId).OnDelete(DeleteBehavior.Cascade);
        builder.HasQueryFilter(SoftDelete.Filter, a => a.DeletedAt == null);
    }
}
