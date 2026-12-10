using NodaTime;
using NodaTime.TimeZones;

namespace MediApp.Scheduling;

public static class Occurrences
{
    // from and to are inclusive. takenAt maps planned to taken times, for interval rules that shift.
    public static IReadOnlyList<ZonedDateTime> Expand(
        ScheduleDefinition schedule,
        DateTimeZone zone,
        LocalDate from,
        LocalDate to,
        IReadOnlyDictionary<Instant, Instant>? takenAt = null)
    {
        var first = LocalDate.Max(from, schedule.StartDate);
        var last = schedule.EndDate is { } end ? LocalDate.Min(to, end) : to;
        if (first > last)
        {
            return [];
        }

        return schedule.Rule switch
        {
            DailyRule daily => AtTimes(Days(first, last), daily.Times, zone),
            WeeklyRule weekly => AtTimes(
                Days(first, last).Where(day => weekly.Weekdays.Contains(day.DayOfWeek)), weekly.Times, zone),
            EveryNDaysRule everyN => AtTimes(
                Days(first, last).Where(day => Period.DaysBetween(schedule.StartDate, day) % everyN.N == 0), everyN.Times, zone),
            IntervalRule interval => Every(interval, schedule.StartDate, first, last, zone, takenAt),
            AsNeededRule => [],
            _ => throw new ArgumentException($"Unknown schedule rule {schedule.Rule.GetType().Name}.", nameof(schedule)),
        };
    }

    private static IEnumerable<LocalDate> Days(LocalDate first, LocalDate last)
    {
        for (var day = first; day <= last; day = day.PlusDays(1))
        {
            yield return day;
        }
    }

    private static List<ZonedDateTime> AtTimes(IEnumerable<LocalDate> days, IReadOnlyList<LocalTime> times, DateTimeZone zone)
    {
        var sortedTimes = times.Order().ToList();
        var result = new List<ZonedDateTime>();
        foreach (var day in days)
        {
            // Around a daylight saving gap two clock times can land on the same instant; count it once.
            result.AddRange(sortedTimes
                .Select(time => zone.ResolveLocal(day + time, Resolvers.LenientResolver))
                .DistinctBy(dose => dose.ToInstant()));
        }

        return result;
    }

    private static List<ZonedDateTime> Every(
        IntervalRule rule,
        LocalDate startDate,
        LocalDate first,
        LocalDate last,
        DateTimeZone zone,
        IReadOnlyDictionary<Instant, Instant>? takenAt)
    {
        var step = Duration.FromHours(rule.EveryHours);
        var start = zone.ResolveLocal(startDate + rule.FirstDoseAt, Resolvers.LenientResolver).ToInstant();
        var windowStart = first.AtStartOfDayInZone(zone).ToInstant();
        var windowEnd = last.PlusDays(1).AtStartOfDayInZone(zone).ToInstant();

        if (rule.MaxDosesPerDay is { } maxDoses)
        {
            // The day before is planned too, since its last doses can fall after midnight.
            var firstPlan = LocalDate.Max(first.PlusDays(-1), startDate);
            return EveryDayAtMost(rule, firstPlan, last, zone, maxDoses, windowStart, windowEnd);
        }

        if (rule.ShiftOnLateDose && takenAt is { Count: > 0 })
        {
            return WalkFromStart(start, step, windowStart, windowEnd, zone, takenAt);
        }

        // Nothing shifts the plan, so jump to the first dose in the window.
        long skipped = 0;
        if (windowStart > start)
        {
            var elapsed = (windowStart - start).ToInt64Nanoseconds();
            var stepLength = step.ToInt64Nanoseconds();
            skipped = (elapsed + stepLength - 1) / stepLength;
        }

        var result = new List<ZonedDateTime>();
        for (var at = start + step * skipped; at < windowEnd; at += step)
        {
            result.Add(at.InZone(zone));
        }

        return result;
    }

    private static List<ZonedDateTime> EveryDayAtMost(
        IntervalRule rule,
        LocalDate first,
        LocalDate last,
        DateTimeZone zone,
        int maxDoses,
        Instant windowStart,
        Instant windowEnd)
    {
        var step = Duration.FromHours(rule.EveryHours);
        var result = new List<ZonedDateTime>();
        for (var day = first; day <= last; day = day.PlusDays(1))
        {
            var cycleStart = zone.ResolveLocal(day + rule.FirstDoseAt, Resolvers.LenientResolver).ToInstant();
            for (var i = 0; i < maxDoses; i++)
            {
                var at = cycleStart + step * (long)i;
                if (at >= windowEnd)
                {
                    break;
                }

                if (at >= windowStart)
                {
                    result.Add(at.InZone(zone));
                }
            }
        }

        return result;
    }

    // Each taken time sets the next dose, so walk from the first one.
    private static List<ZonedDateTime> WalkFromStart(
        Instant start,
        Duration step,
        Instant windowStart,
        Instant windowEnd,
        DateTimeZone zone,
        IReadOnlyDictionary<Instant, Instant> takenAt)
    {
        var result = new List<ZonedDateTime>();
        var at = start;
        while (at < windowEnd)
        {
            if (at >= windowStart)
            {
                result.Add(at.InZone(zone));
            }

            var next = (takenAt.TryGetValue(at, out var taken) ? taken : at) + step;

            // A dose taken over an interval early would move the plan backwards; ignore it.
            at = next > at ? next : at + step;
        }

        return result;
    }
}
