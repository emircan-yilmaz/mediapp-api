using System.Globalization;
using System.Text.Json;
using NodaTime;
using NodaTime.Text;

namespace MediApp.Scheduling.Tests;

/// <summary>Runs the engine against every file in /fixtures/schedules.</summary>
public sealed class FixtureTests
{
    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "fixtures", "schedules");

    public static TheoryData<string> Files() =>
        new(Directory.GetFiles(Folder, "*.json").Select(path => Path.GetFileName(path)).Order());

    [Theory]
    [MemberData(nameof(Files))]
    public void Engine_matches_the_shared_fixture(string file)
    {
        var fixture = JsonSerializer.Deserialize<ScheduleFixture>(
            File.ReadAllText(Path.Combine(Folder, file)), ScheduleRuleJson.Options)!;
        var schedule = new ScheduleDefinition(
            ParseDate(fixture.Schedule.StartDate),
            fixture.Schedule.EndDate is { } end ? ParseDate(end) : null,
            fixture.Schedule.Rule);

        var takenAt = (fixture.Taken ?? []).ToDictionary(dose => ParseInstant(dose.ScheduledFor), dose => ParseInstant(dose.TakenAt));

        var actual = Occurrences.Expand(
                schedule, DateTimeZoneProviders.Tzdb[fixture.TimeZone], ParseDate(fixture.From), ParseDate(fixture.To), takenAt)
            .Select(dose => dose.ToDateTimeOffset().ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture));

        Assert.Equal(fixture.Expected, actual);
    }

    private static LocalDate ParseDate(string text) => LocalDatePattern.Iso.Parse(text).Value;

    private static Instant ParseInstant(string text) =>
        Instant.FromDateTimeOffset(DateTimeOffset.Parse(text, CultureInfo.InvariantCulture));

    private sealed record ScheduleFixture(
        string Description,
        string TimeZone,
        FixtureSchedule Schedule,
        string From,
        string To,
        IReadOnlyList<TakenDose>? Taken,
        IReadOnlyList<string> Expected);

    private sealed record FixtureSchedule(string StartDate, string? EndDate, ScheduleRule Rule);

    private sealed record TakenDose(string ScheduledFor, string TakenAt);
}
