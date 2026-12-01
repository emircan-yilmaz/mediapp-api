using NodaTime;

namespace MediApp.Scheduling;

/// <param name="LastTakenAt">The latest dose at or before the moment asked about.</param>
/// <param name="NextAllowedAt">
/// When the next dose first fits the limits that were entered; null when it fits right away, and always null when no
/// limit was entered.
/// </param>
/// <param name="TakenInLast24Hours">Doses in the 24 hours up to the moment asked about.</param>
/// <param name="CanTakeNow">
/// Whether a dose now stays within the limits. Null when no limit was entered: then there is nothing to check a dose
/// against, and the app must not say that one is fine.
/// </param>
public sealed record AsNeededStatus(Instant? LastTakenAt, Instant? NextAllowedAt, int TakenInLast24Hours, bool? CanTakeNow);

/// <summary>Where a medication taken when needed stands: "last dose 2 h 40 min ago, next at 19:20, 2 of 4".</summary>
public static class AsNeeded
{
    public static readonly Duration Window = Duration.FromHours(24);

    /// <summary>
    /// The status at <paramref name="now"/>. A next dose has to come at least <see cref="AsNeededRule.MinHoursBetween"/>
    /// after the last one, and the 24 hours up to it may hold at most <see cref="AsNeededRule.MaxPerDay"/> doses,
    /// itself included. Only the limits the user entered apply; nothing here recommends a dose.
    /// </summary>
    public static AsNeededStatus StatusAt(AsNeededRule rule, IEnumerable<Instant> takenAt, Instant now)
    {
        var past = takenAt.Where(dose => dose <= now).Order().ToList();
        Instant? last = past.Count > 0 ? past[^1] : null;
        var inLast24Hours = past.Count(dose => dose > now - Window);

        var earliest = now;
        if (last is { } lastDose && rule.MinHoursBetween is { } hours)
        {
            earliest = Instant.Max(earliest, lastDose + Duration.FromHours(hours));
        }

        // With the limit reached, wait until the dose that would make one too many leaves the 24 hours.
        if (rule.MaxPerDay is { } limit && inLast24Hours >= limit)
        {
            earliest = Instant.Max(earliest, past[past.Count - limit] + Window);
        }

        Instant? next = earliest > now ? earliest : null;
        bool? canTakeNow = rule.MinHoursBetween is null && rule.MaxPerDay is null ? null : next is null;
        return new AsNeededStatus(last, next, inLast24Hours, canTakeNow);
    }
}
