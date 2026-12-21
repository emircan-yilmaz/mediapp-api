using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using MediApp.Api.Data;
using MediApp.Api.Features.Appointments;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Npgsql;

namespace MediApp.Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class SyncTests(ApiFactory factory)
{
    private const string Augmentin = """
        {
          "name": "Augmentin",
          "form": "tablet",
          "schedules": [
            { "startDate": "2026-12-01", "doseAmount": 1, "doseUnit": "tablet", "rule": { "kind": "daily", "times": ["08:00"] } }
          ]
        }
        """;

    private const string Checkup = """{ "title": "Göz kontrolü", "startsAt": "2026-12-20T14:30:00+03:00" }""";

    private static readonly string[] Tables = ["medications", "schedules", "doseEvents", "appointments"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Changes_hold_every_written_row_and_nothing_after_the_cursor()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);
        var medicationId = await CreateAsync(client, $"/v1/profiles/{profileId}/medications", Augmentin);
        await CreateAsync(client, $"/v1/profiles/{profileId}/appointments", Checkup);
        await CreateAsync(client, $"/v1/profiles/{profileId}/dose-events", $$"""{ "medicationId": "{{medicationId}}", "action": "taken" }""");

        var changes = await ChangesAsync(client, profileId, after: 0);

        Assert.Equal("Augmentin", Assert.Single(Rows(changes, "medications")).GetProperty("name").GetString());
        Assert.Equal(medicationId, Assert.Single(Rows(changes, "schedules")).GetProperty("medicationId").GetGuid());
        Assert.Equal("taken", Assert.Single(Rows(changes, "doseEvents")).GetProperty("action").GetString());
        Assert.Equal("Göz kontrolü", Assert.Single(Rows(changes, "appointments")).GetProperty("title").GetString());
        Assert.False(changes.GetProperty("hasMore").GetBoolean());

        var cursor = changes.GetProperty("cursor").GetInt64();
        var later = await ChangesAsync(client, profileId, cursor);
        Assert.Empty(AllRows(later));
        Assert.Equal(cursor, later.GetProperty("cursor").GetInt64());
    }

    [Fact]
    public async Task A_changed_row_comes_again_after_the_cursor()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);
        var medicationId = await CreateAsync(client, $"/v1/profiles/{profileId}/medications", Augmentin);
        var cursor = (await ChangesAsync(client, profileId, after: 0)).GetProperty("cursor").GetInt64();

        var rename = await client.PutAsync(
            $"/v1/medications/{medicationId}", Json("""{ "name": "Augmentin BID", "form": "tablet", "archived": false }"""), Ct);
        rename.EnsureSuccessStatusCode();

        var changes = await ChangesAsync(client, profileId, cursor);
        Assert.Equal("Augmentin BID", Assert.Single(Rows(changes, "medications")).GetProperty("name").GetString());
        Assert.Empty(Rows(changes, "schedules"));
        Assert.True(changes.GetProperty("cursor").GetInt64() > cursor);
    }

    [Fact]
    public async Task Deleted_rows_come_with_the_time_of_deletion()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);
        var medicationId = await CreateAsync(client, $"/v1/profiles/{profileId}/medications", Augmentin);
        var appointmentId = await CreateAsync(client, $"/v1/profiles/{profileId}/appointments", Checkup);
        var cursor = (await ChangesAsync(client, profileId, after: 0)).GetProperty("cursor").GetInt64();

        (await client.DeleteAsync($"/v1/medications/{medicationId}", Ct)).EnsureSuccessStatusCode();
        (await client.DeleteAsync($"/v1/appointments/{appointmentId}", Ct)).EnsureSuccessStatusCode();

        var changes = await ChangesAsync(client, profileId, cursor);
        Assert.Single(Rows(changes, "medications"));
        Assert.Single(Rows(changes, "schedules"));
        Assert.Single(Rows(changes, "appointments"));
        Assert.All(AllRows(changes), row => Assert.Equal(JsonValueKind.String, row.GetProperty("deletedAt").ValueKind));
    }

    [Fact]
    public async Task Pages_hold_every_change_once()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);
        for (var i = 0; i < 3; i++)
        {
            await CreateAsync(client, $"/v1/profiles/{profileId}/medications", Augmentin);
        }

        await CreateAsync(client, $"/v1/profiles/{profileId}/appointments", Checkup);
        var everything = AllRows(await ChangesAsync(client, profileId, after: 0)).Select(IdOf).ToList();

        var paged = new List<Guid>();
        long cursor = 0;
        bool hasMore;
        do
        {
            var page = await ChangesAsync(client, profileId, cursor, limit: 2);
            var rows = AllRows(page).ToList();
            Assert.InRange(rows.Count, 1, 2);
            paged.AddRange(rows.Select(IdOf));
            cursor = page.GetProperty("cursor").GetInt64();
            hasMore = page.GetProperty("hasMore").GetBoolean();
        }
        while (hasMore);

        Assert.Equal(7, everything.Count);
        Assert.Equal(everything.Order(), paged.Order());
    }

    [Fact]
    public async Task Only_members_of_the_profile_read_and_send_its_changes()
    {
        var (_, profileId) = await TestAccounts.SignUpAsync(factory);
        var (stranger, _) = await TestAccounts.SignUpAsync(factory);

        var readAsStranger = await stranger.GetAsync($"/v1/profiles/{profileId}/changes", Ct);
        var pushAsStranger = await stranger.PostAsync($"/v1/profiles/{profileId}/changes", Json("{}"), Ct);
        var readSignedOut = await factory.CreateClient().GetAsync($"/v1/profiles/{profileId}/changes", Ct);
        var pushSignedOut = await factory.CreateClient().PostAsync($"/v1/profiles/{profileId}/changes", Json("{}"), Ct);

        Assert.Equal(HttpStatusCode.NotFound, readAsStranger.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, pushAsStranger.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, readSignedOut.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, pushSignedOut.StatusCode);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1001)]
    public async Task A_page_size_out_of_range_is_refused(int limit)
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);

        var response = await client.GetAsync($"/v1/profiles/{profileId}/changes?limit={limit}", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Pushed_rows_are_kept_as_the_phone_wrote_them()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);
        var medicationId = Guid.CreateVersion7();
        var scheduleId = Guid.CreateVersion7();

        await PushAsync(client, profileId, Json($$"""
            {
              "medications": [
                { "id": "{{medicationId}}", "name": "Parol", "form": "tablet", "archivedAt": "2026-12-20T11:00:00Z",
                  "createdAt": "2026-12-20T10:00:00.123Z", "updatedAt": "2026-12-20T10:00:00.123Z" }
              ],
              "schedules": [
                { "id": "{{scheduleId}}", "medicationId": "{{medicationId}}", "startDate": "2026-12-01", "doseAmount": 1, "doseUnit": "tablet",
                  "rule": { "kind": "daily", "times": ["08:00"] }, "createdAt": "2026-12-20T10:00:00.123Z", "updatedAt": "2026-12-20T10:00:00.123Z" }
              ],
              "doseEvents": [
                { "id": "{{Guid.CreateVersion7()}}", "medicationId": "{{medicationId}}", "scheduleId": "{{scheduleId}}",
                  "scheduledFor": "2026-12-20T05:00:00Z", "action": "taken", "occurredAt": "2026-12-20T05:10:00Z",
                  "source": "notification", "createdAt": "2026-12-20T05:10:00Z" }
              ],
              "appointments": [
                { "id": "{{Guid.CreateVersion7()}}", "title": "Diş", "startsAt": "2026-12-22T09:00:00Z",
                  "reminders": [{ "minutesBefore": 60, "kind": "alarm" }], "createdAt": "2026-12-20T10:00:00Z", "updatedAt": "2026-12-20T10:00:00Z" }
              ]
            }
            """));

        var changes = await ChangesAsync(client, profileId, after: 0);
        var medication = Assert.Single(Rows(changes, "medications"));
        Assert.Equal(At("2026-12-20T10:00:00.123Z"), medication.GetProperty("createdAt").GetDateTimeOffset());
        Assert.Equal(At("2026-12-20T10:00:00.123Z"), medication.GetProperty("updatedAt").GetDateTimeOffset());
        Assert.Equal(At("2026-12-20T11:00:00Z"), medication.GetProperty("archivedAt").GetDateTimeOffset());
        Assert.False(medication.TryGetProperty("serverUpdatedAt", out _));
        Assert.Equal(scheduleId, IdOf(Assert.Single(Rows(changes, "schedules"))));
        Assert.Equal("notification", Assert.Single(Rows(changes, "doseEvents")).GetProperty("source").GetString());
        Assert.Equal(60, Assert.Single(Rows(changes, "appointments")).GetProperty("reminders")[0].GetProperty("minutesBefore").GetInt32());
    }

    [Fact]
    public async Task An_edit_of_a_row_nobody_else_changed_lands_even_from_a_clock_that_is_behind()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);
        var id = Guid.CreateVersion7();
        await PushAsync(client, profileId, Medications(Parol(id, "Parol", updatedAt: "2026-12-20T10:00:00Z")));

        await PushAsync(client, profileId, Medications(
            Parol(id, "Parol 500", updatedAt: "2026-12-20T09:00:00Z", seen: "2026-12-20T10:00:00Z")));

        Assert.Equal("Parol 500", (await MedicationAsync(client, profileId)).GetProperty("name").GetString());
    }

    [Fact]
    public async Task When_two_phones_edit_the_same_row_the_later_edit_stays()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);
        var id = Guid.CreateVersion7();
        await PushAsync(client, profileId, Medications(Parol(id, "Parol", updatedAt: "2026-12-20T10:00:00Z")));

        // All three phones last saw the 10:00 version.
        await PushAsync(client, profileId, Medications(
            Parol(id, "Parol B", updatedAt: "2026-12-20T12:00:00Z", seen: "2026-12-20T10:00:00Z")));
        await PushAsync(client, profileId, Medications(
            Parol(id, "Parol A", updatedAt: "2026-12-20T11:00:00Z", seen: "2026-12-20T10:00:00Z")));
        Assert.Equal("Parol B", (await MedicationAsync(client, profileId)).GetProperty("name").GetString());

        await PushAsync(client, profileId, Medications(
            Parol(id, "Parol C", updatedAt: "2026-12-20T13:00:00Z", seen: "2026-12-20T10:00:00Z")));
        Assert.Equal("Parol C", (await MedicationAsync(client, profileId)).GetProperty("name").GetString());
    }

    [Fact]
    public async Task A_deletion_lands_even_when_older_and_the_row_stays_deleted()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);
        var id = Guid.CreateVersion7();
        await PushAsync(client, profileId, Medications(Parol(id, "Parol", updatedAt: "2026-12-20T10:00:00Z")));
        await PushAsync(client, profileId, Medications(
            Parol(id, "Parol B", updatedAt: "2026-12-20T12:00:00Z", seen: "2026-12-20T10:00:00Z")));

        await PushAsync(client, profileId, Medications(Parol(
            id, "Parol", updatedAt: "2026-12-20T11:00:00Z", seen: "2026-12-20T10:00:00Z", deletedAt: "2026-12-20T11:00:00Z")));
        await PushAsync(client, profileId, Medications(
            Parol(id, "Parol C", updatedAt: "2026-12-20T13:00:00Z", seen: "2026-12-20T11:00:00Z")));

        var medication = await MedicationAsync(client, profileId);
        Assert.Equal("Parol", medication.GetProperty("name").GetString());
        Assert.Equal(At("2026-12-20T11:00:00Z"), medication.GetProperty("deletedAt").GetDateTimeOffset());
    }

    [Fact]
    public async Task A_dose_event_is_saved_once_and_the_first_mark_that_arrives_stays()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);
        var medicationId = await CreateAsync(client, $"/v1/profiles/{profileId}/medications", Augmentin);
        var scheduleId = IdOf(Assert.Single(Rows(await ChangesAsync(client, profileId, after: 0), "schedules")));
        var first = Guid.CreateVersion7();
        object Mark(Guid id, string action) => new
        {
            doseEvents = new[]
            {
                new
                {
                    id, medicationId, scheduleId, scheduledFor = "2026-12-20T05:00:00Z", action,
                    occurredAt = "2026-12-20T05:10:00Z", source = "app", createdAt = "2026-12-20T05:10:00Z",
                },
            },
        };

        await PushAsync(client, profileId, Mark(first, "taken"));
        await PushAsync(client, profileId, Mark(first, "taken"));
        await PushAsync(client, profileId, Mark(Guid.CreateVersion7(), "skipped"));

        var mark = Assert.Single(Rows(await ChangesAsync(client, profileId, after: 0), "doseEvents"));
        Assert.Equal(first, IdOf(mark));
        Assert.Equal("taken", mark.GetProperty("action").GetString());
    }

    [Fact]
    public async Task A_correction_lands_only_on_the_dose_it_corrects()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);
        var medicationId = await CreateAsync(client, $"/v1/profiles/{profileId}/medications", Augmentin);
        var scheduleId = IdOf(Assert.Single(Rows(await ChangesAsync(client, profileId, after: 0), "schedules")));
        var (first, otherDose, undo) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        object Event(Guid id, string scheduledFor, string action, Guid? previousEventId = null) => new
        {
            id, medicationId, scheduleId, scheduledFor, action, previousEventId,
            occurredAt = "2026-12-21T05:10:00Z", source = "app", createdAt = "2026-12-21T05:10:00Z",
        };
        await PushAsync(client, profileId, new { doseEvents = new[] { Event(first, "2026-12-20T05:00:00Z", "taken") } });

        await PushAsync(client, profileId, new
        {
            doseEvents = new[]
            {
                Event(otherDose, "2026-12-21T05:00:00Z", "taken", previousEventId: first),
                Event(undo, "2026-12-20T05:00:00Z", "undone", previousEventId: first),
            },
        });

        var saved = Rows(await ChangesAsync(client, profileId, after: 0), "doseEvents").Select(IdOf);
        Assert.Equal(new[] { first, undo }.Order(), saved.Order());
    }

    [Fact]
    public async Task Rows_of_another_profile_or_without_their_medication_are_left_alone()
    {
        var (owner, ownerProfileId) = await TestAccounts.SignUpAsync(factory);
        var (other, otherProfileId) = await TestAccounts.SignUpAsync(factory);
        var id = Guid.CreateVersion7();
        await PushAsync(owner, ownerProfileId, Medications(Parol(id, "Parol", updatedAt: "2026-12-20T10:00:00Z")));

        await PushAsync(other, otherProfileId, new
        {
            medications = new[] { Parol(id, "Başkası", updatedAt: "2026-12-20T12:00:00Z") },
            schedules = new[]
            {
                new
                {
                    id = Guid.CreateVersion7(), medicationId = id, startDate = "2026-12-01", doseAmount = 1, doseUnit = "tablet",
                    rule = new { kind = "asNeeded" }, createdAt = "2026-12-20T12:00:00Z", updatedAt = "2026-12-20T12:00:00Z",
                },
            },
            doseEvents = new[]
            {
                new
                {
                    id = Guid.CreateVersion7(), medicationId = Guid.CreateVersion7(), action = "taken",
                    occurredAt = "2026-12-20T12:00:00Z", source = "app", createdAt = "2026-12-20T12:00:00Z",
                },
            },
        });

        Assert.Equal("Parol", (await MedicationAsync(owner, ownerProfileId)).GetProperty("name").GetString());
        Assert.Empty(Rows(await ChangesAsync(owner, ownerProfileId, after: 0), "schedules"));
        Assert.Empty(AllRows(await ChangesAsync(other, otherProfileId, after: 0)));
    }

    [Theory]
    [InlineData("""{ "medications": [null] }""")]
    [InlineData("""{ "medications": [{ "id": "01940000-0000-7000-8000-000000000001", "name": "", "form": "tablet", "createdAt": "2026-12-20T10:00:00Z", "updatedAt": "2026-12-20T10:00:00Z" }] }""")]
    [InlineData("""{ "medications": [{ "id": "01940000-0000-7000-8000-000000000001", "name": "Parol", "form": 7, "createdAt": "2026-12-20T10:00:00Z", "updatedAt": "2026-12-20T10:00:00Z" }] }""")]
    [InlineData("""{ "medications": [{ "id": "01940000-0000-7000-8000-000000000001", "name": "Parol", "form": "tablet", "createdAt": "2026-12-20T10:00:00Z" }] }""")]
    [InlineData("""{ "schedules": [{ "id": "01940000-0000-7000-8000-000000000002", "medicationId": "01940000-0000-7000-8000-000000000001", "startDate": "2026-12-10", "endDate": "2026-12-01", "doseAmount": 1, "doseUnit": "tablet", "rule": { "kind": "asNeeded" }, "createdAt": "2026-12-20T10:00:00Z", "updatedAt": "2026-12-20T10:00:00Z" }] }""")]
    [InlineData("""{ "doseEvents": [{ "id": "01940000-0000-7000-8000-000000000003", "medicationId": "01940000-0000-7000-8000-000000000001", "action": "skipped", "occurredAt": "2026-12-20T10:00:00Z", "source": "app", "createdAt": "2026-12-20T10:00:00Z" }] }""")]
    [InlineData("""{ "appointments": [{ "id": "01940000-0000-7000-8000-000000000004", "title": "Diş", "startsAt": "2026-12-22T09:00:00Z", "reminders": [{ "minutesBefore": 60, "kind": "alarm" }, { "minutesBefore": 60, "kind": "alarm" }], "createdAt": "2026-12-20T10:00:00Z", "updatedAt": "2026-12-20T10:00:00Z" }] }""")]
    public async Task A_malformed_row_turns_the_whole_push_down(string changes)
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);

        var response = await client.PostAsync($"/v1/profiles/{profileId}/changes", Json(changes), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Times_the_server_writes_have_whole_milliseconds()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);
        await CreateAsync(client, $"/v1/profiles/{profileId}/medications", Augmentin);

        var medication = await MedicationAsync(client, profileId);

        Assert.Equal(0, medication.GetProperty("updatedAt").GetDateTimeOffset().Ticks % TimeSpan.TicksPerMillisecond);
    }

    [Fact]
    public async Task Deleting_an_account_takes_its_profile_and_dose_events_with_it()
    {
        var (client, profileId) = await TestAccounts.SignUpAsync(factory);
        var medicationId = await CreateAsync(client, $"/v1/profiles/{profileId}/medications", Augmentin);
        await CreateAsync(client, $"/v1/profiles/{profileId}/dose-events", $$"""{ "medicationId": "{{medicationId}}", "action": "taken" }""");

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userId = await db.Profiles.Where(p => p.Id == profileId).Select(p => p.UserId).SingleAsync(Ct);
        await db.Users.Where(u => u.Id == userId).ExecuteDeleteAsync(Ct);

        Assert.False(await db.Profiles.AnyAsync(p => p.Id == profileId, Ct));
        Assert.False(await db.DoseEvents.AnyAsync(e => e.ProfileId == profileId, Ct));
    }

    [Fact]
    public async Task A_write_to_a_profile_waits_until_the_one_before_commits()
    {
        var (_, profileId) = await TestAccounts.SignUpAsync(factory);
        var (_, otherProfileId) = await TestAccounts.SignUpAsync(factory);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await using var open = await db.Database.BeginTransactionAsync(Ct);
        db.Appointments.Add(Dentist(profileId));
        await db.SaveChangesAsync(Ct);

        Assert.Equal(PostgresErrorCodes.LockNotAvailable, (await TryWriteAsync(profileId))?.SqlState);
        Assert.Null(await TryWriteAsync(otherProfileId));
    }

    // Gives up instead of waiting, so a write that would have to wait shows up as an error.
    private async Task<PostgresException?> TryWriteAsync(Guid profileId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(Ct);
        await db.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '200ms'", Ct);
        db.Appointments.Add(Dentist(profileId));
        try
        {
            await db.SaveChangesAsync(Ct);
            await transaction.CommitAsync(Ct);
            return null;
        }
        // EF wraps a lock timeout twice, as a failed save inside a transient failure.
        catch (Exception ex) when (ex.GetBaseException() is PostgresException postgres)
        {
            return postgres;
        }
    }

    private static Appointment Dentist(Guid profileId) => new()
    {
        Id = Guid.CreateVersion7(),
        ProfileId = profileId,
        Title = "Diş",
        StartsAt = Instant.FromUtc(2026, 12, 20, 9, 0),
    };

    private static object Parol(Guid id, string name, string updatedAt, string? seen = null, string? deletedAt = null) =>
        new { id, name, form = "tablet", createdAt = "2026-12-20T08:00:00Z", updatedAt, deletedAt, serverUpdatedAt = seen };

    private static object Medications(object medication) => new { medications = new[] { medication } };

    private static Task PushAsync(HttpClient client, Guid profileId, object changes) =>
        PushAsync(client, profileId, Json(JsonSerializer.Serialize(changes, JsonSerializerOptions.Web)));

    private static async Task PushAsync(HttpClient client, Guid profileId, StringContent changes)
    {
        var response = await client.PostAsync($"/v1/profiles/{profileId}/changes", changes, Ct);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private static async Task<JsonElement> MedicationAsync(HttpClient client, Guid profileId) =>
        Assert.Single(Rows(await ChangesAsync(client, profileId, after: 0), "medications"));

    private static DateTimeOffset At(string time) => DateTimeOffset.Parse(time, System.Globalization.CultureInfo.InvariantCulture);

    private static async Task<JsonElement> ChangesAsync(HttpClient client, Guid profileId, long after, int limit = 500)
    {
        var response = await client.GetAsync($"/v1/profiles/{profileId}/changes?after={after}&limit={limit}", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadAsync(response);
    }

    private static IEnumerable<JsonElement> Rows(JsonElement changes, string table) =>
        changes.GetProperty(table).EnumerateArray();

    private static IEnumerable<JsonElement> AllRows(JsonElement changes) => Tables.SelectMany(table => Rows(changes, table));

    private static async Task<Guid> CreateAsync(HttpClient client, string path, string request)
    {
        var response = await client.PostAsync(path, Json(request), Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return IdOf(await ReadAsync(response));
    }

    private static Guid IdOf(JsonElement row) => row.GetProperty("id").GetGuid();

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
}
