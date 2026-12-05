using System.Text.Json;
using NodaTime;

namespace MediApp.Scheduling.Tests;

public sealed class RuleTests
{
    [Fact]
    public void Json_reads_kind_anywhere_and_writes_times_as_hours_and_minutes()
    {
        var rule = ScheduleRuleJson.Deserialize("""{ "times": ["08:00", "20:30"], "kind": "daily" }""");

        var daily = Assert.IsType<DailyRule>(rule);
        Assert.Equal([new LocalTime(8, 0), new LocalTime(20, 30)], daily.Times);
        Assert.Equal("""{"kind":"daily","times":["08:00","20:30"]}""", ScheduleRuleJson.Serialize(rule));
    }

    [Theory]
    [InlineData("""{"kind":"asNeeded"}""", null, null)]
    [InlineData("""{"kind":"asNeeded","minHoursBetween":6}""", 6, null)]
    [InlineData("""{"kind":"asNeeded","maxPerDay":4}""", null, 4)]
    [InlineData("""{"kind":"asNeeded","minHoursBetween":6,"maxPerDay":4}""", 6, 4)]
    public void Json_leaves_out_the_limits_that_were_not_entered(string json, int? minHoursBetween, int? maxPerDay)
    {
        var rule = Assert.IsType<AsNeededRule>(ScheduleRuleJson.Deserialize(json));

        Assert.Equal(new AsNeededRule(minHoursBetween, maxPerDay), rule);
        Assert.Equal(json, ScheduleRuleJson.Serialize(rule));
    }

    [Fact]
    public void Json_writes_a_daily_limit_only_when_it_is_set()
    {
        Assert.Equal(
            """{"kind":"interval","everyHours":8,"firstDoseAt":"12:00","shiftOnLateDose":false,"maxDosesPerDay":2}""",
            ScheduleRuleJson.Serialize(new IntervalRule(8, new LocalTime(12, 0), false, 2)));
        Assert.Equal(
            """{"kind":"interval","everyHours":8,"firstDoseAt":"12:00","shiftOnLateDose":false}""",
            ScheduleRuleJson.Serialize(new IntervalRule(8, new LocalTime(12, 0), false)));
    }

    [Theory]
    [InlineData("""{ "kind": "monthly", "times": ["08:00"] }""")]
    [InlineData("""{ "kind": "daily", "times": ["8 o'clock"] }""")]
    public void Json_rejects_unknown_kinds_and_badly_written_times(string json)
    {
        Assert.ThrowsAny<JsonException>(() => ScheduleRuleJson.Deserialize(json));
    }

    public static TheoryData<ScheduleRule> InvalidRules() =>
    [
        new DailyRule([]),
        new DailyRule([new LocalTime(8, 0), new LocalTime(8, 0)]),
        new WeeklyRule([], [new LocalTime(9, 0)]),
        new WeeklyRule([(IsoDayOfWeek)8], [new LocalTime(9, 0)]),
        new EveryNDaysRule(1, [new LocalTime(10, 0)]),
        new IntervalRule(0, new LocalTime(8, 0), false),
        new IntervalRule(8, new LocalTime(12, 0), false, 0),
        new IntervalRule(8, new LocalTime(12, 0), false, 4),
        new IntervalRule(8, new LocalTime(12, 0), true, 2),
        new IntervalRule(25, new LocalTime(12, 0), false, 1),
        new AsNeededRule(6, 0),
        new AsNeededRule(MinHoursBetween: 0),
        new AsNeededRule(MaxPerDay: 25),
    ];

    [Theory]
    [MemberData(nameof(InvalidRules))]
    public void Validation_catches_unusable_rules(ScheduleRule rule)
    {
        Assert.NotEmpty(rule.Validate());
    }

    [Fact]
    public void Validation_accepts_usable_rules()
    {
        ScheduleRule[] rules =
        [
            new DailyRule([new LocalTime(8, 0), new LocalTime(20, 0)]),
            new WeeklyRule([IsoDayOfWeek.Monday, IsoDayOfWeek.Friday], [new LocalTime(9, 0)]),
            new EveryNDaysRule(3, [new LocalTime(10, 0)]),
            new IntervalRule(12, new LocalTime(8, 0), true),
            new IntervalRule(8, new LocalTime(12, 0), false, 2),
            new AsNeededRule(6, 4),
            new AsNeededRule(MinHoursBetween: 6),
            new AsNeededRule(MaxPerDay: 4),
            new AsNeededRule(),
        ];

        Assert.All(rules, rule => Assert.Empty(rule.Validate()));
    }
}
