using NodaTime;

namespace MediApp.Scheduling;

// Both dates are inclusive.
public sealed record ScheduleDefinition(LocalDate StartDate, LocalDate? EndDate, ScheduleRule Rule);
