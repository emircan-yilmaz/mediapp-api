using System.Text.Json.Serialization;
using MediApp.Api.Common;
using MediApp.Api.Features.Auth;
using MediApp.Api.Features.Medications;
using MediApp.Api.Features.Profiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NodaTime;

namespace MediApp.Api.Features.Doses;

[JsonConverter(typeof(EnumNameConverter<DoseAction>))]
public enum DoseAction
{
    [JsonStringEnumMemberName("taken")] Taken,
    [JsonStringEnumMemberName("skipped")] Skipped,

    [JsonStringEnumMemberName("undone")] Undone,
}

[JsonConverter(typeof(EnumNameConverter<DoseEventSource>))]
public enum DoseEventSource
{
    [JsonStringEnumMemberName("app")] App,
    [JsonStringEnumMemberName("notification")] Notification,
    [JsonStringEnumMemberName("widget")] Widget,
}

// Append-only. A correction or undo is a new event that names the one it replaces.
public sealed class DoseEvent
{
    public Guid Id { get; init; }
    public Guid ProfileId { get; init; }
    public Guid MedicationId { get; init; }
    public Guid? ScheduleId { get; init; }

    // null for a dose taken outside the plan.
    public Instant? ScheduledFor { get; init; }

    public DoseAction Action { get; init; }

    // When the dose was taken; for other actions, when it was recorded.
    public Instant OccurredAt { get; init; }

    public Guid? PreviousEventId { get; init; }
    public Guid? RecordedByUserId { get; init; }
    public DoseEventSource Source { get; init; }
    public Instant CreatedAt { get; init; }
    public long SyncVersion { get; init; }
}

public sealed class DoseEventConfiguration : IEntityTypeConfiguration<DoseEvent>
{
    public void Configure(EntityTypeBuilder<DoseEvent> builder)
    {
        builder.ToTable("dose_events", table =>
        {
            table.HasCheckConstraint("ck_dose_events_action", "action IN ('taken', 'skipped', 'undone')");
            table.HasCheckConstraint("ck_dose_events_source", "source IN ('app', 'notification', 'widget')");
            table.HasCheckConstraint("ck_dose_events_planned_dose_has_schedule", "scheduled_for IS NULL OR schedule_id IS NOT NULL");
        });
        builder.Property(e => e.Action)
            .HasConversion(action => action.ToString().ToLowerInvariant(), value => Enum.Parse<DoseAction>(value, true))
            .HasMaxLength(16);
        builder.Property(e => e.Source)
            .HasConversion(source => source.ToString().ToLowerInvariant(), value => Enum.Parse<DoseEventSource>(value, true))
            .HasMaxLength(16);

        // One first mark per dose and one replacement per event, so two people can't both mark a dose.
        builder.HasIndex(e => new { e.ScheduleId, e.ScheduledFor }, "FirstMark")
            .IsUnique()
            .HasFilter("previous_event_id IS NULL AND scheduled_for IS NOT NULL")
            .HasDatabaseName("ux_dose_events_first_mark");
        builder.HasIndex(e => e.PreviousEventId).IsUnique();
        builder.HasIndex(e => new { e.ScheduleId, e.ScheduledFor }, "DoseLookup");
        builder.HasIndex(e => new { e.ProfileId, e.OccurredAt });
        builder.Property(e => e.SyncVersion).ValueGeneratedOnAddOrUpdate();
        builder.HasIndex(e => new { e.ProfileId, e.SyncVersion });

        builder.HasOne<Profile>().WithMany().HasForeignKey(e => e.ProfileId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Medication>().WithMany().HasForeignKey(e => e.MedicationId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Schedule>().WithMany().HasForeignKey(e => e.ScheduleId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<DoseEvent>().WithOne().HasForeignKey<DoseEvent>(e => e.PreviousEventId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(e => e.RecordedByUserId).OnDelete(DeleteBehavior.SetNull);
    }
}
