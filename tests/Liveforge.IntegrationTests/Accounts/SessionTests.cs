using System.Net;
using System.Net.Http.Json;
using Liveforge.Application.Accounts;

namespace Liveforge.IntegrationTests.Accounts;

public sealed class SessionTests(LiveforgeApiFactory factory)
{
    private readonly AccountsApi _api = new(factory.CreateClient());

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Refresh_RotatesTheRefreshToken()
    {
        var login = await _api.RegisterNewPlayerAsync();

        var response = await _api.RefreshAsync(login.RefreshToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var refreshed = (await response.Content.ReadFromJsonAsync<AuthTokens>(Ct))!;
        refreshed.RefreshToken.ShouldNotBe(login.RefreshToken);
        (await _api.GetMeAsync(refreshed.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Refresh_WithAReusedToken_RevokesTheWholeSession()
    {
        var login = await _api.RegisterNewPlayerAsync();
        var legitimate = (await (await _api.RefreshAsync(login.RefreshToken)).Content.ReadFromJsonAsync<AuthTokens>(Ct))!;

        var replay = await _api.RefreshAsync(login.RefreshToken);

        replay.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await _api.RefreshAsync(legitimate.RefreshToken)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Refresh_ConcurrentlyWithTheSameToken_SucceedsExactlyOnce()
    {
        var login = await _api.RegisterNewPlayerAsync();

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => _api.RefreshAsync(login.RefreshToken)));

        // Without the xmin concurrency token, several requests could rotate the same token.
        responses.Count(r => r.StatusCode == HttpStatusCode.OK).ShouldBe(1);
    }

    [Fact]
    public async Task Logout_InvalidatesTheRefreshToken()
    {
        var login = await _api.RegisterNewPlayerAsync();

        (await _api.LogoutAsync(login)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await _api.RefreshAsync(login.RefreshToken)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Refresh_WithGarbage_ReturnsUnauthorized()
    {
        (await _api.RefreshAsync("not-a-token")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }
}
