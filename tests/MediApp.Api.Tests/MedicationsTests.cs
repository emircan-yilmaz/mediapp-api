using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace MediApp.Api.Tests;

// Raw JSON, so each test shows exactly what a client sends.
[Collection(ApiCollection.Name)]
public sealed class MedicationsTests(ApiFactory factory)
{
    private const string Augmentin = """
        {
          "name": "Augmentin",
          "form": "tablet",
          "strength": "1000 mg",
          "schedules": [
            {
              "startDate": "2026-12-01",
              "endDate": "2026-12-07",
              "doseAmount": 1,
              "doseUnit": "tablet",
              "instructions": "tok karnına",
              "rule": { "kind": "daily", "times": ["20:00", "08:00"] }
            }
          ]
        }
        """;

    private const string ParolAsNeeded = """
        {
          "name": "Parol",
          "form": "tablet",
          "schedules": [
            {
              "startDate": "2026-12-01",
              "doseAmount": 1,
              "doseUnit": "tablet",
              "rule": { "kind": "asNeeded", "minHoursBetween": 6, "maxPerDay": 4 }
            }
          ]
        }
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Create_returns_the_medication_with_its_schedules()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);

        var response = await client.PostAsync($"/v1/profiles/{profileId}/medications", Json(Augmentin), Ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var medication = await ReadAsync(response);
        Assert.Equal("Augmentin", medication.GetProperty("name").GetString());
        Assert.Equal("tablet", medication.GetProperty("form").GetString());
        var rule = medication.GetProperty("schedules")[0].GetProperty("rule");
        Assert.Equal("daily", rule.GetProperty("kind").GetString());
        Assert.Equal(["20:00", "08:00"], rule.GetProperty("times").EnumerateArray().Select(time => time.GetString()));

        var list = await ReadAsync(await client.GetAsync($"/v1/profiles/{profileId}/medications", Ct));
        Assert.Equal(1, list.GetArrayLength());
    }

    [Fact]
    public async Task Create_keeps_an_id_from_the_client_and_refuses_it_twice()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);
        var id = Guid.CreateVersion7();
        var request = $$"""{ "id": "{{id}}", "name": "Coraspin", "form": "tablet" }""";

        var first = await client.PostAsync($"/v1/profiles/{profileId}/medications", Json(request), Ct);
        var second = await client.PostAsync($"/v1/profiles/{profileId}/medications", Json(request), Ct);

        Assert.Equal(id, (await ReadAsync(first)).GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Theory]
    [InlineData("""{ "kind": "daily", "times": [] }""", "2026-12-07")]
    [InlineData("""{ "kind": "daily", "times": ["08:00"] }""", "2026-11-01")]
    [InlineData("""{ "kind": "monthly", "times": ["08:00"] }""", "2026-12-07")]
    [InlineData("""{ "kind": "daily", "times": ["8:00 AM"] }""", "2026-12-07")]
    public async Task Create_rejects_unusable_schedules(string rule, string endDate)
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);
        var request = $$"""
            {
              "name": "Parol",
              "form": "tablet",
              "schedules": [
                { "startDate": "2026-12-01", "endDate": "{{endDate}}", "doseAmount": 1, "doseUnit": "tablet", "rule": {{rule}} }
              ]
            }
            """;

        var response = await client.PostAsync($"/v1/profiles/{profileId}/medications", Json(request), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // Left out, these would silently become a tablet, year 1 or midnight.
    [Theory]
    [InlineData("""{ "name": "Parol" }""")]
    [InlineData("""{ "name": "Parol", "form": 7 }""")]
    [InlineData("""{ "name": "Parol", "form": "tablet", "schedules": [{ "doseAmount": 1, "doseUnit": "tablet", "rule": { "kind": "asNeeded" } }] }""")]
    [InlineData("""{ "name": "Parol", "form": "tablet", "schedules": [{ "startDate": "2026-12-01", "doseAmount": 1, "doseUnit": "tablet", "rule": { "kind": "interval", "everyHours": 8, "shiftOnLateDose": false } }] }""")]
    [InlineData("""{ "name": "Parol", "form": "tablet", "schedules": [{ "startDate": "2026-12-01", "doseAmount": 1, "doseUnit": "tablet", "rule": { "times": ["08:00"] } }] }""")]
    [InlineData("""{ "name": "Parol", "form": "tablet", "schedules": [{ "startDate": "0001-01-01", "doseAmount": 1, "doseUnit": "tablet", "rule": { "kind": "daily", "times": ["08:00"] } }] }""")]
    public async Task Create_rejects_missing_and_unusable_fields(string request)
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);

        var response = await client.PostAsync($"/v1/profiles/{profileId}/medications", Json(request), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("""{ "name": "Augmentin", "form": "tablet" }""")]
    [InlineData("""{ "name": "Augmentin", "archived": true }""")]
    public async Task Update_rejects_missing_fields(string request)
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);
        var medicationId = await CreateAsync(client, profileId, Augmentin);

        var response = await client.PutAsync($"/v1/medications/{medicationId}", Json(request), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Other_accounts_get_not_found()
    {
        var (owner, profileId) = await TestAccounts.SignUpAsync(factory);
        var (stranger, _) = await TestAccounts.SignUpAsync(factory);
        var medicationId = await CreateAsync(owner, profileId, Augmentin);

        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/v1/profiles/{profileId}/medications", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/v1/medications/{medicationId}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.DeleteAsync($"/v1/medications/{medicationId}", Ct)).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await stranger.PostAsync($"/v1/profiles/{profileId}/medications", Json(Augmentin), Ct)).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await stranger.GetAsync($"/v1/profiles/{profileId}/calendar?from=2026-12-01&to=2026-12-02", Ct)).StatusCode);
    }

    [Fact]
    public async Task Archived_medications_are_listed_only_when_asked_for()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);
        var medicationId = await CreateAsync(client, profileId, Augmentin);

        var updated = await client.PutAsync(
            $"/v1/medications/{medicationId}", Json("""{ "name": "Augmentin", "form": "tablet", "archived": true }"""), Ct);

        Assert.True((await ReadAsync(updated)).GetProperty("archived").GetBoolean());
        Assert.Equal(0, (await ReadAsync(await client.GetAsync($"/v1/profiles/{profileId}/medications", Ct))).GetArrayLength());
        Assert.Equal(
            1,
            (await ReadAsync(await client.GetAsync($"/v1/profiles/{profileId}/medications?includeArchived=true", Ct))).GetArrayLength());
    }

    [Fact]
    public async Task Deleted_medication_disappears()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);
        var medicationId = await CreateAsync(client, profileId, Augmentin);

        var deleted = await client.DeleteAsync($"/v1/medications/{medicationId}", Ct);

        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/v1/medications/{medicationId}", Ct)).StatusCode);
        Assert.Equal(0, (await ReadAsync(await client.GetAsync($"/v1/profiles/{profileId}/medications", Ct))).GetArrayLength());
    }

    [Fact]
    public async Task Schedules_can_be_added_changed_and_removed()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);
        var medicationId = await CreateAsync(client, profileId, """{ "name": "Parol", "form": "tablet" }""");

        var added = await client.PostAsync($"/v1/medications/{medicationId}/schedules", Json("""
            {
              "startDate": "2026-12-01", "doseAmount": 1, "doseUnit": "tablet",
              "rule": { "kind": "asNeeded", "minHoursBetween": 6, "maxPerDay": 4 }
            }
            """), Ct);
        Assert.Equal(HttpStatusCode.Created, added.StatusCode);
        var scheduleId = (await ReadAsync(added)).GetProperty("id").GetGuid();

        var changed = await client.PutAsync($"/v1/schedules/{scheduleId}", Json("""
            {
              "startDate": "2026-12-01", "doseAmount": 1, "doseUnit": "tablet",
              "rule": { "kind": "asNeeded", "minHoursBetween": 8, "maxPerDay": 3 }
            }
            """), Ct);
        Assert.Equal(3, (await ReadAsync(changed)).GetProperty("rule").GetProperty("maxPerDay").GetInt32());

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/v1/schedules/{scheduleId}", Ct)).StatusCode);
        var medication = await ReadAsync(await client.GetAsync($"/v1/medications/{medicationId}", Ct));
        Assert.Equal(0, medication.GetProperty("schedules").GetArrayLength());
    }

    [Fact]
    public async Task Calendar_lists_planned_doses_in_the_profile_time_zone()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);
        await CreateAsync(client, profileId, Augmentin);
        await CreateAsync(client, profileId, ParolAsNeeded);

        var calendar = await ReadAsync(
            await client.GetAsync($"/v1/profiles/{profileId}/calendar?from=2026-12-01&to=2026-12-02", Ct));

        Assert.Equal("Europe/Istanbul", calendar.GetProperty("timeZone").GetString());
        var doses = calendar.GetProperty("doses").EnumerateArray().ToList();
        Assert.Equal(
            ["2026-12-01T08:00:00+03:00", "2026-12-01T20:00:00+03:00", "2026-12-02T08:00:00+03:00", "2026-12-02T20:00:00+03:00"],
            doses.Select(dose => dose.GetProperty("at").GetString()));
        Assert.All(doses, dose => Assert.Equal("Augmentin", dose.GetProperty("medicationName").GetString()));
    }

    [Theory]
    [InlineData("from=2026-12-07&to=2026-12-01")]
    [InlineData("from=2026-01-01&to=2026-12-31")]
    [InlineData("from=2026-12-01")]
    [InlineData("from=9999-12-31&to=9999-12-31")]
    public async Task Calendar_rejects_reversed_long_missing_or_far_off_ranges(string query)
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);

        var response = await client.GetAsync($"/v1/profiles/{profileId}/calendar?{query}", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private static async Task<Guid> CreateAsync(HttpClient client, Guid profileId, string request)
    {
        var response = await client.PostAsync($"/v1/profiles/{profileId}/medications", Json(request), Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadAsync(response)).GetProperty("id").GetGuid();
    }

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
}
