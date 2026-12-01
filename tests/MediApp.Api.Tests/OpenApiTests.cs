using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace MediApp.Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class OpenApiTests(ApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Document_is_served_in_development()
    {
        var response = await _client.GetAsync("/openapi/v1.json", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Only_protected_endpoints_ask_for_a_bearer_token()
    {
        var document = await _client.GetFromJsonAsync<JsonElement>("/openapi/v1.json", Ct);
        var paths = document.GetProperty("paths");

        Assert.True(document.GetProperty("components").GetProperty("securitySchemes").TryGetProperty("Bearer", out _));
        Assert.True(paths.GetProperty("/v1/me").GetProperty("get").TryGetProperty("security", out _));
        Assert.False(paths.GetProperty("/v1/auth/login").GetProperty("post").TryGetProperty("security", out _));
    }

    [Fact]
    public async Task Times_of_day_are_described_as_hour_minute_strings()
    {
        var document = await _client.GetFromJsonAsync<JsonElement>("/openapi/v1.json", Ct);
        var schemas = document.GetProperty("components").GetProperty("schemas");

        var times = schemas.GetProperty("ScheduleRuleDailyRule").GetProperty("properties").GetProperty("times");
        var item = times.GetProperty("items");
        Assert.Equal("string", item.GetProperty("type").GetString());
        Assert.Equal("^([01][0-9]|2[0-3]):[0-5][0-9]$", item.GetProperty("pattern").GetString());
        Assert.Equal("string", schemas.GetProperty("LocalTime").GetProperty("type").GetString());
    }

    [Fact]
    public async Task Server_url_has_no_trailing_slash()
    {
        var document = await _client.GetFromJsonAsync<JsonElement>("/openapi/v1.json", Ct);

        foreach (var server in document.GetProperty("servers").EnumerateArray())
        {
            Assert.False(server.GetProperty("url").GetString()!.EndsWith('/'));
        }
    }
}
