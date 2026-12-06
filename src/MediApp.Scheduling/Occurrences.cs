using NodaTime;
using NodaTime.TimeZones;

namespace MediApp.Scheduling;

/// <summary>Turns schedules into planned dose times.</summary>
public static class Occurrences
{
    /// <summary>
    /// Planned dose times from <paramref name="from"/> to <paramref name="to"/> (inclusive local dates), in time order.
    /// A clock time skipped by a daylight saving change moves forward by the length of the gap (02:30 becomes 03:30);
    /// a clock time that happens twice is taken the first time.
    /// </summary>
    /// <param name="takenAt">
    /// When planned doses were actually taken, keyed by their planned instant. Only interval rules with
    /// <see cref="IntervalRule.ShiftOnLateDose"/> use it: a dose taken late or early moves every dose after it.
    /// </param>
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
            // Around a daylight saving gap two clock times can land on the same instant: count that dose once.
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

        // A daily limit restarts the plan at FirstDoseAt every day, so one day cannot move the next. The day before the
        // window is planned too, because its last doses can fall after midnight.
        if (rule.MaxDosesPerDay is { } maxDoses)
        {
            var firstPlan = LocalDate.Max(first.PlusDays(-1), startDate);
            return EveryDayAtMost(rule, firstPlan, last, zone, maxDoses, windowStart, windowEnd);
        }

        if (rule.ShiftOnLateDose && takenAt is { Count: > 0 })
        {
            return WalkFromStart(start, step, windowStart, windowEnd, zone, takenAt);
        }

        // Nothing moves the plan, so jump straight to the first dose inside the window.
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

    // The same daily plan whatever happened yesterday: it starts at FirstDoseAt and stops after the limit.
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

    // Each dose taken late or early sets the time of the next one, so the plan is walked from the first dose.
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

            // A dose taken more than a whole interval early would move the plan backwards: ignore it.
            at = next > at ? next : at + step;
        }

        return result;
    }
}
