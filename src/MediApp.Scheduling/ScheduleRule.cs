using System.Text.Json.Serialization;
using NodaTime;

namespace MediApp.Scheduling;

/// <summary>
/// When a medication is taken. The JSON form ("kind" plus the fields below) is the same in the API,
/// the database, the mobile apps and the shared fixtures in /fixtures/schedules.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(DailyRule), "daily")]
[JsonDerivedType(typeof(WeeklyRule), "weekly")]
[JsonDerivedType(typeof(EveryNDaysRule), "everyNDays")]
[JsonDerivedType(typeof(IntervalRule), "interval")]
[JsonDerivedType(typeof(AsNeededRule), "asNeeded")]
public abstract record ScheduleRule
{
    public const int MaxTimesPerDay = 12;

    /// <summary>Problems that make the rule unusable; empty when the rule is valid.</summary>
    public abstract IEnumerable<string> Validate();

    private protected static IEnumerable<string> ValidateTimes(IReadOnlyList<LocalTime>? times)
    {
        if (times is null || times.Count == 0)
        {
            yield return "At least one time of day is required.";
        }
        else if (times.Count > MaxTimesPerDay)
        {
            yield return $"At most {MaxTimesPerDay} times a day are allowed.";
        }
        else if (times.Distinct().Count() != times.Count)
        {
            yield return "Times of day must not repeat.";
        }
    }
}

/// <summary>Every day at the same times.</summary>
public sealed record DailyRule(IReadOnlyList<LocalTime> Times) : ScheduleRule
{
    public override IEnumerable<string> Validate() => ValidateTimes(Times);
}

/// <summary>On the given ISO weekdays (1 = Monday, 7 = Sunday) at the same times.</summary>
public sealed record WeeklyRule(IReadOnlyList<IsoDayOfWeek> Weekdays, IReadOnlyList<LocalTime> Times) : ScheduleRule
{
    public override IEnumerable<string> Validate()
    {
        if (Weekdays is null || Weekdays.Count == 0)
        {
            yield return "At least one weekday is required.";
        }
        else if (Weekdays.Any(day => day is < IsoDayOfWeek.Monday or > IsoDayOfWeek.Sunday))
        {
            yield return "Weekdays must be between 1 (Monday) and 7 (Sunday).";
        }
        else if (Weekdays.Distinct().Count() != Weekdays.Count)
        {
            yield return "Weekdays must not repeat.";
        }

        foreach (var error in ValidateTimes(Times))
        {
            yield return error;
        }
    }
}

/// <summary>Every N days counted from the schedule's start date, at the same times.</summary>
public sealed record EveryNDaysRule(int N, IReadOnlyList<LocalTime> Times) : ScheduleRule
{
    public override IEnumerable<string> Validate()
    {
        if (N is < 2 or > 365)
        {
            yield return "N must be between 2 and 365.";
        }

        foreach (var error in ValidateTimes(Times))
        {
            yield return error;
        }
    }
}

/// <summary>
/// Every N hours of elapsed time, starting on the start date at <see cref="FirstDoseAt"/>.
/// Elapsed time is exact, so across a daylight saving change the clock time moves by an hour.
/// <see cref="ShiftOnLateDose"/> is applied once dose events exist: a late dose then moves the ones after it.
/// </summary>
public sealed record IntervalRule(int EveryHours, LocalTime FirstDoseAt, bool ShiftOnLateDose) : ScheduleRule
{
    public override IEnumerable<string> Validate()
    {
        if (EveryHours is < 1 or > 72)
        {
            yield return "EveryHours must be between 1 and 72.";
        }
    }
}

/// <summary>
/// Taken when needed: no planned doses, only limits the app shows next to the last dose. Both limits are optional:
/// a user who does not know one leaves it out rather than guess, and a limit left out is not applied. In JSON a
/// missing limit is not written at all, so <c>{ "kind": "asNeeded" }</c> is a rule with no limits.
/// </summary>
public sealed record AsNeededRule(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? MinHoursBetween = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? MaxPerDay = null) : ScheduleRule
{
    public override IEnumerable<string> Validate()
    {
        // A limit left out (null) matches neither pattern, so only an entered limit is checked.
        if (MinHoursBetween is < 1 or > 72)
        {
            yield return "MinHoursBetween must be between 1 and 72.";
        }

        if (MaxPerDay is < 1 or > 24)
        {
            yield return "MaxPerDay must be between 1 and 24.";
        }
    }
}
