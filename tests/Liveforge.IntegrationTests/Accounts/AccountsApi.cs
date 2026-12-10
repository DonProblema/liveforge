using System.Net.Http.Headers;
using System.Net.Http.Json;
using Liveforge.Application.Accounts;

namespace Liveforge.IntegrationTests.Accounts;

/// <summary>Thin typed client over the accounts endpoints, to keep the tests readable.</summary>
internal sealed class AccountsApi(HttpClient client)
{
    public const string DefaultPassword = "correct horse battery staple";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static string UniqueEmail() => $"player-{Guid.NewGuid():N}@example.com";

    public Task<HttpResponseMessage> RegisterAsync(string email, string password = DefaultPassword, string displayName = "Tester") =>
        client.PostAsJsonAsync("/api/v1/auth/register", new { email, password, displayName }, Ct);

    public async Task<AuthTokens> RegisterNewPlayerAsync()
    {
        var response = await RegisterAsync(UniqueEmail());
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<AuthTokens>(Ct))!;
    }

    public static string UniqueDeviceId() => $"device-{Guid.NewGuid():N}";

    public Task<HttpResponseMessage> GuestLoginAsync(string deviceId, string? deviceSecret = null) =>
        client.PostAsJsonAsync("/api/v1/auth/guest", new { deviceId, deviceSecret }, Ct);

    public async Task<GuestSession> CreateGuestAsync()
    {
        var response = await GuestLoginAsync(UniqueDeviceId());
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<GuestSession>(Ct))!;
    }

    public Task<HttpResponseMessage> LinkAsync(string accessToken, string email, string password = DefaultPassword) =>
        SendAuthorizedAsync(HttpMethod.Post, "/api/v1/auth/link", accessToken, new { email, password });

    public Task<HttpResponseMessage> LoginAsync(string email, string password) =>
        client.PostAsJsonAsync("/api/v1/auth/login", new { email, password }, Ct);

    public Task<HttpResponseMessage> RefreshAsync(string refreshToken) =>
        client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken }, Ct);

    public Task<HttpResponseMessage> LogoutAsync(AuthTokens tokens) =>
        SendAuthorizedAsync(HttpMethod.Post, "/api/v1/auth/logout", tokens.AccessToken, new { refreshToken = tokens.RefreshToken });

    public Task<HttpResponseMessage> GetMeAsync(string? accessToken) =>
        SendAuthorizedAsync(HttpMethod.Get, "/api/v1/players/me", accessToken);

    public Task<HttpResponseMessage> UpdateMeAsync(string accessToken, object body) =>
        SendAuthorizedAsync(HttpMethod.Patch, "/api/v1/players/me", accessToken, body);

    private Task<HttpResponseMessage> SendAuthorizedAsync(HttpMethod method, string path, string? accessToken, object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        if (accessToken is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return client.SendAsync(request, Ct);
    }
}
