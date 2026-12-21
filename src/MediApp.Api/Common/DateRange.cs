namespace MediApp.Api.Common;

public static class DateRange
{
    public const int MaxDays = 62;

    public static string Problem => $"'to' must be on or after 'from', at most {MaxDays} days later, and both between 2000 and 2100.";

    public static bool IsValid(DateOnly from, DateOnly to) =>
        from.Year >= 2000 && to.Year <= 2100 && to >= from && to.DayNumber - from.DayNumber < MaxDays;
}
