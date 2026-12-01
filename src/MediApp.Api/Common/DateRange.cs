namespace MediApp.Api.Common;

/// <summary>Limits for endpoints that take a from/to pair of dates.</summary>
public static class DateRange
{
    public const int MaxDays = 62;

    public static string Problem => $"'to' must be on or after 'from' and at most {MaxDays} days later.";

    public static bool IsValid(DateOnly from, DateOnly to) => to >= from && to.DayNumber - from.DayNumber < MaxDays;
}
