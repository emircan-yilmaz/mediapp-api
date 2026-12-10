using System.Text.Json.Serialization;
using NodaTime;

namespace MediApp.Scheduling;

// The database, the apps and fixtures/ use the same JSON form.
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(DailyRule), "daily")]
[JsonDerivedType(typeof(WeeklyRule), "weekly")]
[JsonDerivedType(typeof(EveryNDaysRule), "everyNDays")]
[JsonDerivedType(typeof(IntervalRule), "interval")]
[JsonDerivedType(typeof(AsNeededRule), "asNeeded")]
public abstract record ScheduleRule
{
    public const int MaxTimesPerDay = 12;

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

public sealed record DailyRule(IReadOnlyList<LocalTime> Times) : ScheduleRule
{
    public override IEnumerable<string> Validate() => ValidateTimes(Times);
}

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

// Counted from the schedule's start date.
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

// Elapsed hours, so clock times move with daylight saving. A daily limit restarts at FirstDoseAt.
public sealed record IntervalRule(
    int EveryHours,
    [property: JsonRequired] LocalTime FirstDoseAt,
    bool ShiftOnLateDose,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? MaxDosesPerDay = null) : ScheduleRule
{
    public override IEnumerable<string> Validate()
    {
        if (EveryHours is < 1 or > 72)
        {
            yield return "EveryHours must be between 1 and 72.";
        }

        if (MaxDosesPerDay is { } max)
        {
            if (max is < 1 or > 24)
            {
                yield return "MaxDosesPerDay must be between 1 and 24.";
            }
            else if (EveryHours > 24)
            {
                yield return "MaxDosesPerDay needs an interval of 24 hours or less.";
            }
            else if (EveryHours is >= 1 and <= 24 && max > 24 / EveryHours)
            {
                yield return $"At most {24 / EveryHours} doses fit in a day at this interval.";
            }

            if (ShiftOnLateDose)
            {
                yield return "ShiftOnLateDose cannot be used with MaxDosesPerDay.";
            }
        }
    }
}

public sealed record AsNeededRule(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? MinHoursBetween = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? MaxPerDay = null) : ScheduleRule
{
    public override IEnumerable<string> Validate()
    {
        // A limit left out (null) matches neither pattern.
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
