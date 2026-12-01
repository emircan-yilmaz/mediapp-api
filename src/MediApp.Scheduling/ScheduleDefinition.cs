using NodaTime;

namespace MediApp.Scheduling;

/// <summary>A rule and the dates it applies to. Both dates are inclusive; a null end date means no end.</summary>
public sealed record ScheduleDefinition(LocalDate StartDate, LocalDate? EndDate, ScheduleRule Rule);
