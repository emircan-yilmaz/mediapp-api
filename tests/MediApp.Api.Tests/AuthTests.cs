using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using MediApp.Api.Features.Auth;
using MediApp.Api.Features.Me;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;

namespace MediApp.Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class AuthTests(ApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Register_creates_the_account_and_its_own_profile()
    {
        var registration = NewRegistration();

        var tokens = await RegisterAsync(registration);
        var me = await GetMeAsync(tokens.AccessToken);

        Assert.Equal(registration.Email, me.Email);
        Assert.Equal(registration.DisplayName, me.Profile.DisplayName);
        Assert.Equal("Europe/Istanbul", me.Profile.TimeZone);
    }

    [Fact]
    public async Task Register_rejects_an_email_that_is_already_used()
    {
        var registration = NewRegistration();
        await RegisterAsync(registration);

        var response = await _client.PostAsJsonAsync("/v1/auth/register", registration, Ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Theory]
    [InlineData("short", "Europe/Istanbul")]
    [InlineData("long enough password", "Mars/Olympus_Mons")]
    public async Task Register_rejects_a_short_password_or_an_unknown_time_zone(string password, string timeZone)
    {
        var registration = NewRegistration() with { Password = password, TimeZone = timeZone };

        var response = await _client.PostAsJsonAsync("/v1/auth/register", registration, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Login_accepts_only_the_right_password()
    {
        var registration = NewRegistration();
        await RegisterAsync(registration);

        var wrong = await LoginAsync(registration.Email, "not the password");
        var right = await LoginAsync(registration.Email, registration.Password);

        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.OK, right.StatusCode);
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account()
    {
        var registration = NewRegistration();
        await RegisterAsync(registration);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await LoginAsync(registration.Email, "not the password");
        }

        var response = await LoginAsync(registration.Email, registration.Password);

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
    }

    [Fact]
    public async Task Me_requires_an_access_token()
    {
        var response = await _client.GetAsync("/v1/me", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Refresh_replaces_the_token_and_reuse_after_the_next_refresh_ends_the_session()
    {
        var first = await RegisterAsync(NewRegistration());
        var second = await ReadTokensAsync(await RefreshAsync(first.RefreshToken));
        var third = await ReadTokensAsync(await RefreshAsync(second.RefreshToken));

        // The first token coming back after its replacement was used looks like theft: it fails, and so does the latest.
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(first.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(third.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task A_refresh_retried_within_a_minute_gets_a_new_pair()
    {
        var first = await RegisterAsync(NewRegistration());
        await ReadTokensAsync(await RefreshAsync(first.RefreshToken));

        // The answer above never reached the phone, so it sends the first token again.
        var retried = await ReadTokensAsync(await RefreshAsync(first.RefreshToken));

        Assert.Equal(HttpStatusCode.OK, (await RefreshAsync(retried.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task A_replaced_token_coming_back_after_a_minute_ends_the_session()
    {
        var clock = new ShiftedClock();
        await using var app = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<IClock>(clock)));
        var client = app.CreateClient();
        var registered = await client.PostAsJsonAsync("/v1/auth/register", NewRegistration(), Ct);
        var first = (await registered.Content.ReadFromJsonAsync<AuthResponse>(Ct))!;
        var second = await ReadTokensAsync(await client.PostAsJsonAsync("/v1/auth/refresh", new RefreshRequest(first.RefreshToken), Ct));

        clock.Shift = Duration.FromMinutes(2);
        var late = await client.PostAsJsonAsync("/v1/auth/refresh", new RefreshRequest(first.RefreshToken), Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, late.StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await client.PostAsJsonAsync("/v1/auth/refresh", new RefreshRequest(second.RefreshToken), Ct)).StatusCode);
    }

    [Fact]
    public async Task Logout_ends_the_session()
    {
        var tokens = await RegisterAsync(NewRegistration());

        var logout = await _client.PostAsJsonAsync("/v1/auth/logout", new RefreshRequest(tokens.RefreshToken), Ct);

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(tokens.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task Auth_endpoints_are_rate_limited()
    {
        await using var limited = factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?> { ["RateLimiting:AuthPermitsPerMinute"] = "2" })));
        var client = limited.CreateClient();
        var login = new LoginRequest("nobody@example.com", "whatever password");

        await client.PostAsJsonAsync("/v1/auth/login", login, Ct);
        await client.PostAsJsonAsync("/v1/auth/login", login, Ct);
        var third = await client.PostAsJsonAsync("/v1/auth/login", login, Ct);

        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
    }

    private static RegisterRequest NewRegistration() =>
        new($"user-{Guid.NewGuid():N}@example.com", "correct horse battery", "Test User", "Europe/Istanbul");

    private async Task<AuthResponse> RegisterAsync(RegisterRequest registration)
    {
        var response = await _client.PostAsJsonAsync("/v1/auth/register", registration, Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AuthResponse>(Ct))!;
    }

    private Task<HttpResponseMessage> LoginAsync(string email, string password) =>
        _client.PostAsJsonAsync("/v1/auth/login", new LoginRequest(email, password), Ct);

    private Task<HttpResponseMessage> RefreshAsync(string refreshToken) =>
        _client.PostAsJsonAsync("/v1/auth/refresh", new RefreshRequest(refreshToken), Ct);

    private static async Task<AuthResponse> ReadTokensAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AuthResponse>(Ct))!;
    }

    private sealed class ShiftedClock : IClock
    {
        public Duration Shift { get; set; }

        public Instant GetCurrentInstant() => SystemClock.Instance.GetCurrentInstant() + Shift;
    }

    private async Task<MeResponse> GetMeAsync(string accessToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/v1/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        var response = await _client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<MeResponse>(Ct))!;
    }
}
