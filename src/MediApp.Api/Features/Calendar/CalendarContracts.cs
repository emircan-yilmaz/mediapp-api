using System.Text.Json.Serialization;
using MediApp.Api.Features.Doses;

namespace MediApp.Api.Features.Calendar;

public sealed record CalendarResponse(
    string TimeZone, DateOnly From, DateOnly To, IReadOnlyList<PlannedDose> Doses, IReadOnlyList<ExtraDose> ExtraDoses);

[JsonConverter(typeof(JsonStringEnumConverter<DoseStatus>))]
public enum DoseStatus
{
    [JsonStringEnumMemberName("upcoming")] Upcoming,

    // Not "missed": the dose may have been taken and not marked.
    [JsonStringEnumMemberName("unmarked")] Unmarked,

    [JsonStringEnumMemberName("taken")] Taken,
    [JsonStringEnumMemberName("skipped")] Skipped,
}

// To mark the dose, send At back as scheduledFor and EventId as previousEventId.
public sealed record PlannedDose(
    DateTimeOffset At,
    Guid MedicationId,
    string MedicationName,
    Guid ScheduleId,
    decimal DoseAmount,
    string DoseUnit,
    string? Instructions,
    DoseStatus Status,
    DateTimeOffset? TakenAt,
    Guid? EventId,
    RecordedBy? RecordedBy);

public sealed record ExtraDose(
    Guid EventId, Guid MedicationId, string MedicationName, DateTimeOffset TakenAt, RecordedBy? RecordedBy);
