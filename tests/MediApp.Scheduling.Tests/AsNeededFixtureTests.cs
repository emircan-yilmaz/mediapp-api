using System.Globalization;
using System.Text.Json;
using NodaTime;

namespace MediApp.Scheduling.Tests;

/// <summary>Runs the as-needed status against every file in /fixtures/as-needed.</summary>
public sealed class AsNeededFixtureTests
{
    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "fixtures", "as-needed");

    public static TheoryData<string> Files() =>
        new(Directory.GetFiles(Folder, "*.json").Select(path => Path.GetFileName(path)).Order());

    [Theory]
    [MemberData(nameof(Files))]
    public void Status_matches_the_shared_fixture(string file)
    {
        var fixture = JsonSerializer.Deserialize<AsNeededFixture>(
            File.ReadAllText(Path.Combine(Folder, file)), ScheduleRuleJson.Options)!;
        var rule = Assert.IsType<AsNeededRule>(fixture.Rule);

        var status = AsNeeded.StatusAt(rule, fixture.TakenAt.Select(Parse), Parse(fixture.Now));

        Assert.Equal(ParseOrNull(fixture.Expected.LastTakenAt), status.LastTakenAt);
        Assert.Equal(ParseOrNull(fixture.Expected.NextAllowedAt), status.NextAllowedAt);
        Assert.Equal(fixture.Expected.TakenInLast24Hours, status.TakenInLast24Hours);
        Assert.Equal(fixture.Expected.CanTakeNow, status.CanTakeNow);
    }

    private static Instant Parse(string text) =>
        Instant.FromDateTimeOffset(DateTimeOffset.Parse(text, CultureInfo.InvariantCulture));

    private static Instant? ParseOrNull(string? text) => text is null ? null : Parse(text);

    private sealed record AsNeededFixture(
        string Description, ScheduleRule Rule, IReadOnlyList<string> TakenAt, string Now, ExpectedStatus Expected);

    private sealed record ExpectedStatus(string? LastTakenAt, string? NextAllowedAt, int TakenInLast24Hours, bool? CanTakeNow);
}
