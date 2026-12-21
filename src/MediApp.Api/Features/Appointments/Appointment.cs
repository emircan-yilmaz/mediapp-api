using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using MediApp.Api.Common;
using MediApp.Api.Data;
using MediApp.Api.Features.Profiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NodaTime;

namespace MediApp.Api.Features.Appointments;

[JsonConverter(typeof(EnumNameConverter<ReminderKind>))]
public enum ReminderKind
{
    [JsonStringEnumMemberName("alarm")] Alarm,
    [JsonStringEnumMemberName("notification")] Notification,
}

// Same shape in the API and in the database.
public sealed record AppointmentReminder(
    [Range(0, 30 * 24 * 60)] [property: JsonRequired] int MinutesBefore,
    [property: JsonRequired] ReminderKind Kind);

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

    public List<AppointmentReminder> Reminders { get; set; } = [];

    // Archived appointments leave the calendar but keep their history.
    public Instant? ArchivedAt { get; set; }

    public Instant CreatedAt { get; set; }
    public Instant UpdatedAt { get; set; }
    public Instant? DeletedAt { get; set; }
    public long SyncVersion { get; init; }
}

public sealed class AppointmentConfiguration : IEntityTypeConfiguration<Appointment>
{
    public void Configure(EntityTypeBuilder<Appointment> builder)
    {
        builder.ToTable("appointments");
        builder.Property(a => a.Title).HasMaxLength(100);
        builder.Property(a => a.Location).HasMaxLength(200);
        builder.Property(a => a.Notes).HasMaxLength(500);
        builder.ComplexCollection(a => a.Reminders, reminder =>
        {
            reminder.ToJson("reminders");
            reminder.Property(r => r.MinutesBefore).HasJsonPropertyName("minutesBefore");
            reminder.Property(r => r.Kind)
                .HasJsonPropertyName("kind")
                .HasConversion(kind => kind.ToString().ToLowerInvariant(), value => Enum.Parse<ReminderKind>(value, true));
        });
        builder.HasIndex(a => new { a.ProfileId, a.StartsAt });
        builder.Property(a => a.SyncVersion).ValueGeneratedOnAddOrUpdate();
        builder.HasIndex(a => new { a.ProfileId, a.SyncVersion });
        builder.HasOne<Profile>().WithMany().HasForeignKey(a => a.ProfileId).OnDelete(DeleteBehavior.Cascade);
        builder.HasQueryFilter(SoftDelete.Filter, a => a.DeletedAt == null);
    }
}
