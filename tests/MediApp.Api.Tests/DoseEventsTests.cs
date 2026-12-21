using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace MediApp.Api.Tests;

// January 2026 is always past and 2099 always ahead, whatever day the tests run.
[Collection(ApiCollection.Name)]
public sealed class DoseEventsTests(ApiFactory factory)
{
    private const string TwiceADay = """{ "kind": "daily", "times": ["08:00", "20:00"] }""";
    private const string Morning = "2026-01-01T08:00:00+03:00";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_taken_dose_shows_in_the_calendar()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);
        var (medicationId, scheduleId) = await AddAsync(client, profileId, TwiceADay, "2026-01-01");

        var response = await MarkAsync(client, profileId, new
        {
            medicationId, scheduleId, scheduledFor = Morning, action = "taken", occurredAt = "2026-01-01T08:20:00+03:00",
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var mark = await ReadAsync(response);
        Assert.Equal("Test User", mark.GetProperty("recordedBy").GetProperty("name").GetString());

        var doses = await DosesAsync(client, profileId, "2026-01-01");
        Assert.Equal("taken", doses[0].GetProperty("status").GetString());
        Assert.Equal("2026-01-01T08:20:00+03:00", doses[0].GetProperty("takenAt").GetString());
        Assert.Equal(mark.GetProperty("id").GetGuid(), doses[0].GetProperty("eventId").GetGuid());
        Assert.Equal("unmarked", doses[1].GetProperty("status").GetString());
    }

    [Fact]
    public async Task A_marked_dose_cannot_be_marked_again_by_someone_who_has_not_seen_the_mark()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);
        var (medicationId, scheduleId) = await AddAsync(client, profileId, TwiceADay, "2026-01-01");
        var mark = new { medicationId, scheduleId, scheduledFor = Morning, action = "taken" };

        await MarkAsync(client, profileId, mark);
        var second = await MarkAsync(client, profileId, mark);

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        var current = (await ReadAsync(second)).GetProperty("current");
        Assert.Equal("taken", current.GetProperty("action").GetString());
        Assert.Equal("Test User", current.GetProperty("recordedBy").GetProperty("name").GetString());
    }

    [Fact]
    public async Task A_mark_can_be_corrected_undone_and_replaced()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);
        var (medicationId, scheduleId) = await AddAsync(client, profileId, TwiceADay, "2026-01-01");

        var first = await IdOfAsync(await MarkAsync(client, profileId, new
        {
            medicationId, scheduleId, scheduledFor = Morning, action = "taken", occurredAt = "2026-01-01T08:20:00+03:00",
        }));
        var corrected = await IdOfAsync(await MarkAsync(client, profileId, new
        {
            medicationId, scheduleId, scheduledFor = Morning, action = "taken", occurredAt = "2026-01-01T09:30:00+03:00",
            previousEventId = first,
        }));
        Assert.Equal("2026-01-01T09:30:00+03:00", (await DosesAsync(client, profileId, "2026-01-01"))[0].GetProperty("takenAt").GetString());

        var undone = await IdOfAsync(await MarkAsync(client, profileId, new
        {
            medicationId, scheduleId, scheduledFor = Morning, action = "undone", previousEventId = corrected,
        }));
        var afterUndo = (await DosesAsync(client, profileId, "2026-01-01"))[0];
        Assert.Equal("unmarked", afterUndo.GetProperty("status").GetString());
        Assert.Equal(undone, afterUndo.GetProperty("eventId").GetGuid());

        await MarkAsync(client, profileId, new
        {
            medicationId, scheduleId, scheduledFor = Morning, action = "skipped", previousEventId = undone,
        });
        Assert.Equal("skipped", (await DosesAsync(client, profileId, "2026-01-01"))[0].GetProperty("status").GetString());

        // Building on an event that has since been replaced is refused.
        var stale = await MarkAsync(client, profileId, new
        {
            medicationId, scheduleId, scheduledFor = Morning, action = "taken", previousEventId = corrected,
        });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
    }

    [Fact]
    public async Task The_same_event_sent_twice_is_recorded_once()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);
        var (medicationId, scheduleId) = await AddAsync(client, profileId, TwiceADay, "2026-01-01");
        var mark = new
        {
            id = Guid.CreateVersion7(), medicationId, scheduleId, scheduledFor = Morning, action = "taken",
            occurredAt = "2026-01-01T08:05:00+03:00",
        };

        var first = await MarkAsync(client, profileId, mark);
        var retry = await MarkAsync(client, profileId, mark);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        var history = await ReadAsync(
            await client.GetAsync($"/v1/profiles/{profileId}/dose-events?from=2026-01-01&to=2026-01-01", Ct));
        Assert.Equal(1, history.GetArrayLength());
    }

    [Fact]
    public async Task Of_marks_sent_at_the_same_moment_for_one_dose_only_one_is_recorded()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);
        var (medicationId, scheduleId) = await AddAsync(client, profileId, TwiceADay, "2026-01-01");
        var mark = new { medicationId, scheduleId, scheduledFor = Morning, action = "taken" };

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => MarkAsync(client, profileId, mark)));

        // The database lets only one first mark through; everyone else learns who got there first.
        var winner = await IdOfAsync(Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Created));
        foreach (var response in responses.Where(response => response.StatusCode != HttpStatusCode.Created))
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal(winner, (await ReadAsync(response)).GetProperty("current").GetProperty("id").GetGuid());
        }
    }

    [Fact]
    public async Task The_same_event_sent_several_times_at_once_is_recorded_once()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);
        var (medicationId, scheduleId) = await AddAsync(client, profileId, TwiceADay, "2026-01-01");
        var mark = new
        {
            id = Guid.CreateVersion7(), medicationId, scheduleId, scheduledFor = Morning, action = "taken",
            occurredAt = "2026-01-01T08:05:00+03:00",
        };

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => MarkAsync(client, profileId, mark)));

        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Created);
        Assert.All(
            responses.Where(response => response.StatusCode != HttpStatusCode.Created),
            response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        var history = await ReadAsync(
            await client.GetAsync($"/v1/profiles/{profileId}/dose-events?from=2026-01-01&to=2026-01-01", Ct));
        Assert.Equal(1, history.GetArrayLength());
    }

    [Fact]
    public async Task Marks_that_make_no_sense_are_refused()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);
        var (medicationId, scheduleId) = await AddAsync(client, profileId, TwiceADay, "2026-01-01");
        object[] marks =
        [
            new { medicationId, scheduleId, scheduledFor = "2026-01-01T09:00:00+03:00", action = "taken" },
            new { medicationId, scheduleId, scheduledFor = Morning, action = "undone" },
            new { medicationId, action = "skipped" },
            new { medicationId, scheduleId, scheduledFor = Morning },
            new { medicationId, scheduleId, scheduledFor = Morning, action = "taken", occurredAt = "2099-01-01T08:00:00+03:00" },
            new { medicationId, scheduleId, scheduledFor = "9999-12-31T09:00:00+03:00", action = "taken" },
        ];

        foreach (var mark in marks)
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await MarkAsync(client, profileId, mark)).StatusCode);
        }
    }

    [Fact]
    public async Task Extra_doses_show_next_to_the_plan_until_undone()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);
        var (medicationId, _) = await AddAsync(
            client, profileId, """{ "kind": "asNeeded", "minHoursBetween": 6, "maxPerDay": 4 }""", "2026-01-01");

        var extra = await IdOfAsync(await MarkAsync(client, profileId, new
        {
            medicationId, action = "taken", occurredAt = "2026-01-01T14:00:00+03:00",
        }));
        var calendar = await CalendarAsync(client, profileId, "2026-01-01");
        Assert.Equal("2026-01-01T14:00:00+03:00", calendar.GetProperty("extraDoses")[0].GetProperty("takenAt").GetString());

        await MarkAsync(client, profileId, new { medicationId, action = "undone", previousEventId = extra });
        Assert.Equal(0, (await CalendarAsync(client, profileId, "2026-01-01")).GetProperty("extraDoses").GetArrayLength());
    }

    [Fact]
    public async Task A_late_dose_moves_the_next_ones_on_an_interval_schedule()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);
        var (medicationId, scheduleId) = await AddAsync(
            client,
            profileId,
            """{ "kind": "interval", "everyHours": 12, "firstDoseAt": "08:00", "shiftOnLateDose": true }""",
            "2026-01-01");

        await MarkAsync(client, profileId, new
        {
            medicationId, scheduleId, scheduledFor = Morning, action = "taken", occurredAt = "2026-01-01T10:00:00+03:00",
        });

        var doses = await DosesAsync(client, profileId, "2026-01-01", "2026-01-02");
        Assert.Equal(
            ["2026-01-01T08:00:00+03:00", "2026-01-01T22:00:00+03:00", "2026-01-02T10:00:00+03:00", "2026-01-02T22:00:00+03:00"],
            doses.Select(dose => dose.GetProperty("at").GetString()));
    }

    [Fact]
    public async Task Doses_still_ahead_are_upcoming()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);
        await AddAsync(client, profileId, TwiceADay, "2099-01-01");

        var doses = await DosesAsync(client, profileId, "2099-01-01");

        Assert.All(doses, dose => Assert.Equal("upcoming", dose.GetProperty("status").GetString()));
    }

    [Fact]
    public async Task Other_accounts_cannot_mark_or_read_doses()
    {
        var (owner, profileId) = await TestAccounts.SignUpAsync(factory);
        var (stranger, _) = await TestAccounts.SignUpAsync(factory);
        var (medicationId, scheduleId) = await AddAsync(owner, profileId, TwiceADay, "2026-01-01");

        var mark = await MarkAsync(stranger, profileId, new { medicationId, scheduleId, scheduledFor = Morning, action = "taken" });
        var history = await stranger.GetAsync($"/v1/profiles/{profileId}/dose-events?from=2026-01-01&to=2026-01-01", Ct);

        Assert.Equal(HttpStatusCode.NotFound, mark.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, history.StatusCode);
    }

    private static async Task<(Guid MedicationId, Guid ScheduleId)> AddAsync(
        HttpClient client, Guid profileId, string rule, string startDate)
    {
        var response = await client.PostAsync($"/v1/profiles/{profileId}/medications", Json($$"""
            {
              "name": "Augmentin",
              "form": "tablet",
              "schedules": [
                { "startDate": "{{startDate}}", "doseAmount": 1, "doseUnit": "tablet", "rule": {{rule}} }
              ]
            }
            """), Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var medication = await ReadAsync(response);
        return (medication.GetProperty("id").GetGuid(), medication.GetProperty("schedules")[0].GetProperty("id").GetGuid());
    }

    private static Task<HttpResponseMessage> MarkAsync(HttpClient client, Guid profileId, object mark) =>
        client.PostAsync($"/v1/profiles/{profileId}/dose-events", Json(mark), Ct);

    private static async Task<Guid> IdOfAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadAsync(response)).GetProperty("id").GetGuid();
    }

    private static async Task<JsonElement> CalendarAsync(HttpClient client, Guid profileId, string from, string? to = null)
    {
        var response = await client.GetAsync($"/v1/profiles/{profileId}/calendar?from={from}&to={to ?? from}", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadAsync(response);
    }

    private static async Task<List<JsonElement>> DosesAsync(HttpClient client, Guid profileId, string from, string? to = null) =>
        (await CalendarAsync(client, profileId, from, to)).GetProperty("doses").EnumerateArray().ToList();

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    private static StringContent Json(object body) => Json(JsonSerializer.Serialize(body, JsonSerializerOptions.Web));

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
}
