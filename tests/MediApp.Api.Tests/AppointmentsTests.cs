using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace MediApp.Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class AppointmentsTests(ApiFactory factory)
{
    private const string Checkup = """
        {
          "title": "Göz kontrolü",
          "location": "Şehir Hastanesi",
          "startsAt": "2026-12-20T14:30:00+03:00",
          "reminders": [{ "minutesBefore": 1440, "kind": "notification" }, { "minutesBefore": 120, "kind": "alarm" }]
        }
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Create_returns_the_appointment_in_the_profile_time_zone()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);

        var response = await client.PostAsync($"/v1/profiles/{profileId}/appointments", Json("""
            { "title": "Göz kontrolü", "startsAt": "2026-12-20T11:30:00Z", "reminders": [{ "minutesBefore": 1440, "kind": "notification" }, { "minutesBefore": 120, "kind": "alarm" }] }
            """), Ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var appointment = await ReadAsync(await client.GetAsync(response.Headers.Location, Ct));
        Assert.Equal("Göz kontrolü", appointment.GetProperty("title").GetString());
        Assert.Equal("2026-12-20T14:30:00+03:00", appointment.GetProperty("startsAt").GetString());
        Assert.Equal(
            [(1440, "notification"), (120, "alarm")],
            appointment.GetProperty("reminders").EnumerateArray()
                .Select(r => (r.GetProperty("minutesBefore").GetInt32(), r.GetProperty("kind").GetString())));
        Assert.Equal(JsonValueKind.Null, appointment.GetProperty("seriesId").ValueKind);
    }

    [Fact]
    public async Task List_is_ordered_by_start()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);
        await CreateAsync(client, profileId, Checkup);
        await CreateAsync(client, profileId, """{ "title": "Diş", "startsAt": "2026-12-15T09:00:00+03:00" }""");

        var list = await ListAsync(client, profileId);

        Assert.Equal(["Diş", "Göz kontrolü"], list.Select(a => a.GetProperty("title").GetString()));
    }

    [Fact]
    public async Task Create_keeps_an_id_from_the_client_and_refuses_it_twice()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);
        var id = Guid.CreateVersion7();
        var request = $$"""{ "id": "{{id}}", "title": "Diş", "startsAt": "2026-12-15T09:00:00+03:00" }""";

        Assert.Equal(id, await CreateAsync(client, profileId, request));
        var second = await client.PostAsync($"/v1/profiles/{profileId}/appointments", Json(request), Ct);

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Theory]
    [InlineData("""{ "title": "Diş" }""")]
    [InlineData("""{ "title": "", "startsAt": "2026-12-15T09:00:00+03:00" }""")]
    [InlineData("""{ "title": "Diş", "startsAt": "9999-12-31T23:59:59Z" }""")]
    [InlineData("""{ "title": "Diş", "startsAt": "2026-12-15T09:00:00+03:00", "reminders": [{ "minutesBefore": -5, "kind": "alarm" }] }""")]
    [InlineData("""{ "title": "Diş", "startsAt": "2026-12-15T09:00:00+03:00", "reminders": [{ "minutesBefore": 60 }] }""")]
    [InlineData("""{ "title": "Diş", "startsAt": "2026-12-15T09:00:00+03:00", "reminders": [{ "kind": "alarm" }] }""")]
    [InlineData("""{ "title": "Diş", "startsAt": "2026-12-15T09:00:00+03:00", "reminders": [{ "minutesBefore": 60, "kind": "email" }] }""")]
    [InlineData("""{ "title": "Diş", "startsAt": "2026-12-15T09:00:00+03:00", "reminders": [{ "minutesBefore": 60, "kind": 7 }] }""")]
    [InlineData("""{ "title": "Diş", "startsAt": "2026-12-15T09:00:00+03:00", "reminders": [null] }""")]
    [InlineData("""{ "title": "Diş", "startsAt": "2026-12-15T09:00:00+03:00", "reminders": [{ "minutesBefore": 60, "kind": "alarm" }, { "minutesBefore": 60, "kind": "alarm" }] }""")]
    public async Task Create_rejects_unusable_appointments(string request)
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);

        var single = await client.PostAsync($"/v1/profiles/{profileId}/appointments", Json(request), Ct);
        var series = await client.PostAsync($"/v1/profiles/{profileId}/appointment-series", Json(Series(request)), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, single.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, series.StatusCode);
    }

    [Fact]
    public async Task An_alarm_and_a_notification_can_come_at_the_same_time()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);

        await CreateAsync(client, profileId, """
            {
              "title": "Diş", "startsAt": "2026-12-15T09:00:00+03:00",
              "reminders": [{ "minutesBefore": 60, "kind": "alarm" }, { "minutesBefore": 60, "kind": "notification" }]
            }
            """);

        Assert.Equal(2, (await ListAsync(client, profileId)).Single().GetProperty("reminders").GetArrayLength());
    }

    [Theory]
    [InlineData(0, 4)]
    [InlineData(7, 1)]
    [InlineData(7, 101)]
    public async Task Series_rejects_unusable_repeats(int everyDays, int count)
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);

        var response = await client.PostAsync(
            $"/v1/profiles/{profileId}/appointment-series", Json(Series(Checkup, everyDays, count)), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Series_keeps_the_clock_time_across_daylight_saving()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory, "Europe/Berlin");

        // Berlin moves its clocks forward on 28 March 2027.
        var series = await CreateSeriesAsync(
            client, profileId, """{ "title": "Alerji aşısı", "startsAt": "2027-03-16T10:00:00+01:00", "reminders": [{ "minutesBefore": 60, "kind": "alarm" }] }""");

        Assert.Equal(
            ["2027-03-16T10:00:00+01:00", "2027-03-23T10:00:00+01:00", "2027-03-30T10:00:00+02:00"],
            series.Select(a => a.GetProperty("startsAt").GetString()));
        Assert.All(series, a => Assert.Equal(60, a.GetProperty("reminders")[0].GetProperty("minutesBefore").GetInt32()));
        var seriesId = Assert.Single(series.Select(a => a.GetProperty("seriesId").GetGuid()).Distinct());
        Assert.Equal(seriesId, IdOf(series[0]));
    }

    [Fact]
    public async Task Series_sent_twice_is_saved_once()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);
        var first = $$"""{ "id": "{{Guid.CreateVersion7()}}", "title": "Alerji aşısı", "startsAt": "2026-12-15T10:00:00+03:00" }""";

        await CreateSeriesAsync(client, profileId, first);
        var second = await client.PostAsync($"/v1/profiles/{profileId}/appointment-series", Json(Series(first)), Ct);

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal(3, (await ListAsync(client, profileId)).Count);
    }

    [Fact]
    public async Task Moving_or_deleting_one_leaves_the_rest_of_the_series()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);
        var series = await CreateSeriesAsync(
            client, profileId, """{ "title": "Alerji aşısı", "startsAt": "2026-12-15T10:00:00+03:00" }""");

        var moved = await client.PutAsync(
            $"/v1/appointments/{IdOf(series[1])}",
            Json("""{ "title": "Alerji aşısı", "startsAt": "2026-12-24T16:00:00+03:00" }"""),
            Ct);
        var deleted = await client.DeleteAsync($"/v1/appointments/{IdOf(series[0])}", Ct);

        Assert.Equal(IdOf(series[0]), (await ReadAsync(moved)).GetProperty("seriesId").GetGuid());
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/v1/appointments/{IdOf(series[0])}", Ct)).StatusCode);
        Assert.Equal(
            ["2026-12-24T16:00:00+03:00", "2026-12-29T10:00:00+03:00"],
            (await ListAsync(client, profileId)).Select(a => a.GetProperty("startsAt").GetString()));
    }

    [Fact]
    public async Task Other_accounts_get_not_found()
    {
        var (owner, profileId) = await TestAccounts.SignUpAsync(factory);
        var (stranger, _) = await TestAccounts.SignUpAsync(factory);
        var id = await CreateAsync(owner, profileId, Checkup);

        var responses = new[]
        {
            await stranger.GetAsync($"/v1/profiles/{profileId}/appointments", Ct),
            await stranger.PostAsync($"/v1/profiles/{profileId}/appointments", Json(Checkup), Ct),
            await stranger.PostAsync($"/v1/profiles/{profileId}/appointment-series", Json(Series(Checkup)), Ct),
            await stranger.GetAsync($"/v1/appointments/{id}", Ct),
            await stranger.PutAsync($"/v1/appointments/{id}", Json(Checkup), Ct),
            await stranger.DeleteAsync($"/v1/appointments/{id}", Ct),
        };

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.NotFound, response.StatusCode));
        Assert.Single(await ListAsync(owner, profileId));
    }

    private static string Series(string first, int everyDays = 7, int count = 3) =>
        $$"""{ "first": {{first}}, "everyDays": {{everyDays}}, "count": {{count}} }""";

    private static async Task<Guid> CreateAsync(HttpClient client, Guid profileId, string request)
    {
        var response = await client.PostAsync($"/v1/profiles/{profileId}/appointments", Json(request), Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return IdOf(await ReadAsync(response));
    }

    private static async Task<List<JsonElement>> CreateSeriesAsync(HttpClient client, Guid profileId, string first)
    {
        var response = await client.PostAsync($"/v1/profiles/{profileId}/appointment-series", Json(Series(first)), Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return [.. (await ReadAsync(response)).EnumerateArray()];
    }

    private static async Task<List<JsonElement>> ListAsync(HttpClient client, Guid profileId) =>
        [.. (await ReadAsync(await client.GetAsync($"/v1/profiles/{profileId}/appointments", Ct))).EnumerateArray()];

    private static Guid IdOf(JsonElement appointment) => appointment.GetProperty("id").GetGuid();

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
}
