using System.Text.Json.Serialization;
using MediApp.Api.Common;
using MediApp.Api.Data;
using MediApp.Api.Features.Profiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NodaTime;

namespace MediApp.Api.Features.Medications;

[JsonConverter(typeof(EnumNameConverter<MedicationForm>))]
public enum MedicationForm
{
    [JsonStringEnumMemberName("tablet")] Tablet,
    [JsonStringEnumMemberName("capsule")] Capsule,
    [JsonStringEnumMemberName("syrup")] Syrup,
    [JsonStringEnumMemberName("drops")] Drops,
    [JsonStringEnumMemberName("spray")] Spray,
    [JsonStringEnumMemberName("inhaler")] Inhaler,
    [JsonStringEnumMemberName("injection")] Injection,
    [JsonStringEnumMemberName("cream")] Cream,
    [JsonStringEnumMemberName("patch")] Patch,
    [JsonStringEnumMemberName("suppository")] Suppository,
    [JsonStringEnumMemberName("other")] Other,
}

public sealed class Medication : IHasTimestamps
{
    public Guid Id { get; init; }
    public Guid ProfileId { get; init; }
    public required string Name { get; set; }
    public MedicationForm Form { get; set; }
    public string? Strength { get; set; }
    public string? Notes { get; set; }

    // "#F4A7B9"
    public string? Color { get; set; }

    public LocalDate? ExpiryDate { get; set; }
    public LocalDate? OpenedOn { get; set; }
    public int? DiscardDaysAfterOpening { get; set; }

    // Archived medications leave the calendar but keep their history.
    public Instant? ArchivedAt { get; set; }

    public Instant CreatedAt { get; set; }
    public Instant UpdatedAt { get; set; }
    public Instant? DeletedAt { get; set; }
    public long SyncVersion { get; init; }

    public List<Schedule> Schedules { get; init; } = [];
}

public sealed class MedicationConfiguration : IEntityTypeConfiguration<Medication>
{
    public void Configure(EntityTypeBuilder<Medication> builder)
    {
        var forms = string.Join(", ", Enum.GetNames<MedicationForm>().Select(name => $"'{name.ToLowerInvariant()}'"));
        builder.ToTable("medications", table =>
        {
            table.HasCheckConstraint("ck_medications_form", $"form IN ({forms})");
            table.HasCheckConstraint("ck_medications_discard_days", "discard_days_after_opening > 0");
        });
        builder.Property(m => m.Name).HasMaxLength(100);
        builder.Property(m => m.Form)
            .HasConversion(form => form.ToString().ToLowerInvariant(), value => Enum.Parse<MedicationForm>(value, true))
            .HasMaxLength(16);
        builder.Property(m => m.Strength).HasMaxLength(50);
        builder.Property(m => m.Notes).HasMaxLength(500);
        builder.Property(m => m.Color).HasMaxLength(7);
        builder.Property(m => m.SyncVersion).ValueGeneratedOnAddOrUpdate();
        builder.HasIndex(m => new { m.ProfileId, m.SyncVersion });
        builder.HasOne<Profile>().WithMany().HasForeignKey(m => m.ProfileId).OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(m => m.Schedules).WithOne(s => s.Medication).HasForeignKey(s => s.MedicationId).OnDelete(DeleteBehavior.Cascade);
        builder.HasQueryFilter(SoftDelete.Filter, m => m.DeletedAt == null);
    }
}
