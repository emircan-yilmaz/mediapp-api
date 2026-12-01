using System.Net.Http.Headers;
using System.Net.Http.Json;
using MediApp.Api.Features.Auth;
using MediApp.Api.Features.Me;

namespace MediApp.Api.Tests;

/// <summary>Fresh, signed-in accounts for tests that need one.</summary>
internal static class TestAccounts
{
    /// <returns>A client that sends the new account's access token, and the account's own profile id.</returns>
    public static async Task<(HttpClient Client, Guid ProfileId)> SignUpAsync(ApiFactory factory)
    {
        var ct = TestContext.Current.CancellationToken;
        var client = factory.CreateClient();
        var registration = new RegisterRequest(
            $"user-{Guid.NewGuid():N}@example.com", "correct horse battery", "Test User", "Europe/Istanbul");

        var response = await client.PostAsJsonAsync("/v1/auth/register", registration, ct);
        response.EnsureSuccessStatusCode();
        var tokens = (await response.Content.ReadFromJsonAsync<AuthResponse>(ct))!;

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        var me = (await client.GetFromJsonAsync<MeResponse>("/v1/me", ct))!;
        return (client, me.Profile.Id);
    }
}
