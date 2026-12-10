namespace MediApp.Api.Common;

public static class DateRange
{
    public const int MaxDays = 62;

    public static string Problem => $"'to' must be on or after 'from' and at most {MaxDays} days later.";

    public static bool IsValid(DateOnly from, DateOnly to) => to >= from && to.DayNumber - from.DayNumber < MaxDays;
}
