using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace MediApp.Api.Tests;

/// <summary>The status is about "now", so the doses in these tests are placed relative to the current time.</summary>
[Collection(ApiCollection.Name)]
public sealed class AsNeededTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Status_counts_every_dose_and_tells_when_the_next_one_fits()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);
        var (medicationId, scheduleId) = await AddParolAsync(client, profileId);
        var now = WholeMinutes(DateTimeOffset.UtcNow);
        var recent = now.AddMinutes(-160);

        // One dose recorded with the schedule and one without: both count.
        await MarkAsync(client, profileId, new { medicationId, action = "taken", occurredAt = now.AddHours(-8) });
        await MarkAsync(client, profileId, new { medicationId, scheduleId, action = "taken", occurredAt = recent });

        var status = await StatusAsync(client, profileId);

        Assert.Equal(2, status.GetProperty("takenInLast24Hours").GetInt32());
        Assert.False(status.GetProperty("canTakeNow").GetBoolean());
        Assert.Equal(recent, status.GetProperty("lastTakenAt").GetDateTimeOffset());
        Assert.Equal(recent.AddHours(6), status.GetProperty("nextAllowedAt").GetDateTimeOffset());
    }

    [Fact]
    public async Task A_dose_outside_the_limits_is_still_recorded()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);
        var (medicationId, _) = await AddParolAsync(client, profileId);
        var now = WholeMinutes(DateTimeOffset.UtcNow);
        await MarkAsync(client, profileId, new { medicationId, action = "taken", occurredAt = now.AddHours(-2) });

        var tooSoon = await MarkAsync(client, profileId, new { medicationId, action = "taken", occurredAt = now.AddMinutes(-1) });

        Assert.Equal(HttpStatusCode.Created, tooSoon.StatusCode);
        Assert.Equal(2, (await StatusAsync(client, profileId)).GetProperty("takenInLast24Hours").GetInt32());
    }

    [Fact]
    public async Task Never_taken_means_it_can_be_taken_now()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);
        await AddParolAsync(client, profileId);

        var status = await StatusAsync(client, profileId);

        Assert.True(status.GetProperty("canTakeNow").GetBoolean());
        Assert.Equal(JsonValueKind.Null, status.GetProperty("lastTakenAt").ValueKind);
        Assert.Equal(JsonValueKind.Null, status.GetProperty("nextAllowedAt").ValueKind);
        Assert.Equal(0, status.GetProperty("takenInLast24Hours").GetInt32());
    }

    [Fact]
    public async Task Without_limits_the_status_only_tells_the_last_dose_and_the_count()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);
        var (medicationId, _) = await AddParolAsync(client, profileId, """{ "kind": "asNeeded" }""");
        var taken = WholeMinutes(DateTimeOffset.UtcNow).AddMinutes(-10);
        await MarkAsync(client, profileId, new { medicationId, action = "taken", occurredAt = taken });

        var status = await StatusAsync(client, profileId);

        Assert.Equal(taken, status.GetProperty("lastTakenAt").GetDateTimeOffset());
        Assert.Equal(1, status.GetProperty("takenInLast24Hours").GetInt32());
        foreach (var name in new[] { "minHoursBetween", "maxPerDay", "nextAllowedAt", "canTakeNow" })
        {
            Assert.Equal(JsonValueKind.Null, status.GetProperty(name).ValueKind);
        }

        // The rule comes back from the database as it went in, without empty limits.
        var medication = await client.GetFromJsonAsync<JsonElement>($"/v1/medications/{medicationId}", Ct);
        Assert.Equal("""{"kind":"asNeeded"}""", medication.GetProperty("schedules")[0].GetProperty("rule").GetRawText());
    }

    [Fact]
    public async Task Only_medications_taken_when_needed_are_listed()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);
        await client.PostAsync($"/v1/profiles/{profileId}/medications", Json("""
            {
              "name": "Coraspin",
              "form": "tablet",
              "schedules": [
                { "startDate": "2026-01-01", "doseAmount": 1, "doseUnit": "tablet", "rule": { "kind": "daily", "times": ["09:00"] } }
              ]
            }
            """), Ct);

        var response = await client.GetAsync($"/v1/profiles/{profileId}/as-needed", Ct);

        Assert.Equal(0, (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetArrayLength());
    }

    [Fact]
    public async Task Other_accounts_get_not_found()
    {
        var (_, profileId) = await TestAccounts.SignUpAsync(factory);
        var (stranger, _) = await TestAccounts.SignUpAsync(factory);

        var response = await stranger.GetAsync($"/v1/profiles/{profileId}/as-needed", Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private static async Task<(Guid MedicationId, Guid ScheduleId)> AddParolAsync(
        HttpClient client, Guid profileId, string rule = """{ "kind": "asNeeded", "minHoursBetween": 6, "maxPerDay": 4 }""")
    {
        var response = await client.PostAsync($"/v1/profiles/{profileId}/medications", Json($$"""
            {
              "name": "Parol",
              "form": "tablet",
              "strength": "500 mg",
              "schedules": [
                {
                  "startDate": "2026-01-01", "doseAmount": 1, "doseUnit": "tablet",
                  "rule": {{rule}}
                }
              ]
            }
            """), Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var medication = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        return (medication.GetProperty("id").GetGuid(), medication.GetProperty("schedules")[0].GetProperty("id").GetGuid());
    }

    private static async Task<HttpResponseMessage> MarkAsync(HttpClient client, Guid profileId, object mark)
    {
        var response = await client.PostAsync($"/v1/profiles/{profileId}/dose-events", Json(mark), Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return response;
    }

    private static async Task<JsonElement> StatusAsync(HttpClient client, Guid profileId)
    {
        var response = await client.GetAsync($"/v1/profiles/{profileId}/as-needed", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct))[0];
    }

    private static DateTimeOffset WholeMinutes(DateTimeOffset moment) =>
        new(moment.Year, moment.Month, moment.Day, moment.Hour, moment.Minute, 0, moment.Offset);

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    private static StringContent Json(object body) => Json(JsonSerializer.Serialize(body, JsonSerializerOptions.Web));
}
