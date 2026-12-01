using MediApp.Api.Data;
using MediApp.Scheduling;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NodaTime;

namespace MediApp.Api.Features.Medications;

/// <summary>
/// When and how much of a medication is taken, from a start date on. A dose change is a new schedule
/// starting on the day of the change, with the old one ending the day before.
/// </summary>
public sealed class Schedule : IHasTimestamps
{
    public Guid Id { get; init; }
    public Guid MedicationId { get; init; }
    public Medication Medication { get; init; } = null!;
    public LocalDate StartDate { get; set; }
    public LocalDate? EndDate { get; set; }
    public decimal DoseAmount { get; set; }
    public required string DoseUnit { get; set; }
    public string? Instructions { get; set; }
    public required ScheduleRule Rule { get; set; }
    public Instant CreatedAt { get; set; }
    public Instant UpdatedAt { get; set; }
    public Instant? DeletedAt { get; set; }

    public ScheduleDefinition ToDefinition() => new(StartDate, EndDate, Rule);
}

public sealed class ScheduleConfiguration : IEntityTypeConfiguration<Schedule>
{
    // Rules are compared by their JSON, so EF notices any change in them.
    private static readonly ValueComparer<ScheduleRule> RuleComparer = new(
        (a, b) => a == null ? b == null : b != null && ScheduleRuleJson.Serialize(a) == ScheduleRuleJson.Serialize(b),
        rule => ScheduleRuleJson.Serialize(rule).GetHashCode(),
        rule => ScheduleRuleJson.Deserialize(ScheduleRuleJson.Serialize(rule)));

    public void Configure(EntityTypeBuilder<Schedule> builder)
    {
        builder.ToTable("schedules", table =>
        {
            table.HasCheckConstraint("ck_schedules_end_after_start", "end_date IS NULL OR end_date >= start_date");
            table.HasCheckConstraint("ck_schedules_dose_amount", "dose_amount > 0");
        });
        builder.Property(s => s.DoseAmount).HasPrecision(10, 2);
        builder.Property(s => s.DoseUnit).HasMaxLength(32);
        builder.Property(s => s.Instructions).HasMaxLength(200);
        builder.Property(s => s.Rule)
            .HasConversion(rule => ScheduleRuleJson.Serialize(rule), json => ScheduleRuleJson.Deserialize(json), RuleComparer)
            .HasColumnType("jsonb");
        builder.HasQueryFilter(SoftDelete.Filter, s => s.DeletedAt == null);
    }
}
