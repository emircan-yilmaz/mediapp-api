using NodaTime;

namespace MediApp.Api.Features.Doses;

internal static class DoseMapping
{
    public static DoseEventResponse ToResponse(this DoseEvent e, DateTimeZone zone, IReadOnlyDictionary<Guid, string> names) => new(
        e.Id,
        e.MedicationId,
        e.ScheduleId,
        e.ScheduledFor?.InZone(zone).ToDateTimeOffset(),
        e.Action,
        e.OccurredAt.InZone(zone).ToDateTimeOffset(),
        e.PreviousEventId,
        RecordedBy(e.RecordedByUserId, names),
        e.Source,
        e.CreatedAt.InZone(zone).ToDateTimeOffset());

    public static RecordedBy? RecordedBy(Guid? userId, IReadOnlyDictionary<Guid, string> names) =>
        userId is { } id ? new RecordedBy(id, names.GetValueOrDefault(id, "")) : null;
}
