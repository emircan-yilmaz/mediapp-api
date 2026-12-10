using NodaTime;

namespace MediApp.Scheduling;

// NextAllowedAt is null when a dose fits now. CanTakeNow is null when no limit was entered.
public sealed record AsNeededStatus(Instant? LastTakenAt, Instant? NextAllowedAt, int TakenInLast24Hours, bool? CanTakeNow);

public static class AsNeeded
{
    public static readonly Duration Window = Duration.FromHours(24);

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

        // Limit reached: wait until the dose that makes one too many leaves the 24 hours.
        if (rule.MaxPerDay is { } limit && inLast24Hours >= limit)
        {
            earliest = Instant.Max(earliest, past[past.Count - limit] + Window);
        }

        Instant? next = earliest > now ? earliest : null;
        bool? canTakeNow = rule.MinHoursBetween is null && rule.MaxPerDay is null ? null : next is null;
        return new AsNeededStatus(last, next, inLast24Hours, canTakeNow);
    }
}
