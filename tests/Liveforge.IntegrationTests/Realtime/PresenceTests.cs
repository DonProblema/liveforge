using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Threading.Channels;
using Liveforge.Api.Realtime;
using Liveforge.Application.Abstractions.Presence;
using Liveforge.Application.Accounts;
using Liveforge.Application.Presence;
using Liveforge.IntegrationTests.Accounts;
using Liveforge.IntegrationTests.Leaderboards;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace Liveforge.IntegrationTests.Realtime;

public sealed class PresenceTests(LiveforgeApiFactory factory)
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Connecting_MakesAPlayerOnline_AndDisconnecting_TakesThemOfflineAtOnce()
    {
        var player = await GuestAsync();

        await using (await HubClient.ConnectAsync(factory, LobbyHub.Path, player.AccessToken))
        {
            await EventuallyOnlineAsync(player, expected: true);
        }

        await EventuallyOnlineAsync(player, expected: false);
    }

    [Fact]
    public async Task APlayerWithTwoConnections_StaysOnline_UntilTheLastOneCloses()
    {
        var player = await GuestAsync();
        var lobby = await HubClient.ConnectAsync(factory, LobbyHub.Path, player.AccessToken);
        await using var leaderboards = await HubClient.ConnectAsync(factory, LeaderboardHub.Path, player.AccessToken);
        await EventuallyOnlineAsync(player, expected: true);

        await lobby.DisposeAsync();
        await Task.Delay(500, Ct);
        (await IsOnlineAsync(player)).ShouldBeTrue();

        await leaderboards.DisposeAsync();
        await EventuallyOnlineAsync(player, expected: false);
    }

    [Fact]
    public async Task ConnectionsOnTwoInstances_AreOnePresence()
    {
        var (instanceA, instanceB) = TwoInstances();
        await using var a = instanceA;
        await using var b = instanceB;
        var player = await GuestAsync(instanceA);
        var onA = await HubClient.ConnectAsync(instanceA, LobbyHub.Path, player.AccessToken);
        await using var onB = await HubClient.ConnectAsync(instanceB, LobbyHub.Path, player.AccessToken);
        await EventuallyOnlineAsync(player, expected: true, instanceB);

        // Instance A lets go; instance B still holds the player.
        await onA.DisposeAsync();
        await Task.Delay(500, Ct);
        (await IsOnlineAsync(player, instanceA)).ShouldBeTrue();

        await onB.DisposeAsync();
        await EventuallyOnlineAsync(player, expected: false, instanceA);
    }

    [Fact]
    public async Task PlayersOfACrashedInstance_GoOfflineWhenTheirTtlRunsOut()
    {
        var player = await GuestAsync();
        var store = factory.Services.GetRequiredService<IPresenceStore>();
        var now = DateTimeOffset.UtcNow;

        // An instance that renews once and then dies: no heartbeat, no leave.
        (await store.TouchAsync("crashed-instance", [player.PlayerId], now, now.AddSeconds(1), Ct)).ShouldBe([player.PlayerId]);
        (await IsOnlineAsync(player)).ShouldBeTrue();

        await EventuallyOnlineAsync(player, expected: false);

        // Not just expired: the sweep removes the entry (within a broadcast interval), and counts it as a change.
        var deadline = DateTimeOffset.UtcNow + Wait;
        while ((await store.GetOnlineAsync(DateTimeOffset.UnixEpoch, int.MaxValue, Ct)).Contains(player.PlayerId))
        {
            DateTimeOffset.UtcNow.ShouldBeLessThan(deadline, "the expired entry was never swept");
            await Task.Delay(100, Ct);
        }
    }

    [Fact]
    public async Task TheLobby_IsToldTheOnlineCount_WhenSomeoneArrives()
    {
        var watcher = await GuestAsync();
        await using var lobby = await HubClient.ConnectAsync(factory, LobbyHub.Path, watcher.AccessToken);
        while (lobby.OnlineCounts.TryRead(out _))
        {
            // Drop updates caused by our own arrival or by other tests.
        }

        var arriving = await GuestAsync();
        await using var other = await HubClient.ConnectAsync(factory, LobbyHub.Path, arriving.AccessToken);

        var count = await lobby.OnlineCounts.ReadAsync(Ct).AsTask().WaitAsync(Wait, Ct);
        count.ShouldBeGreaterThanOrEqualTo(2);
    }

    [Fact]
    public async Task TheLobby_ListsWhoIsOnline_WithTheirNames()
    {
        var player = await GuestAsync();
        await using var lobby = await HubClient.ConnectAsync(factory, LobbyHub.Path, player.AccessToken);
        await EventuallyOnlineAsync(player, expected: true);

        var viaHub = await lobby.GetLobbyAsync(GetLobbyHandler.MaxSize);
        var viaHttp = await GetAsync<LobbyView>(player, $"/api/v1/presence/lobby?size={GetLobbyHandler.MaxSize}");

        foreach (var view in new[] { viaHub, viaHttp })
        {
            view.OnlineCount.ShouldBeGreaterThanOrEqualTo(1);
            view.Players.ShouldContain(p => p.PlayerId == player.PlayerId && !string.IsNullOrWhiteSpace(p.DisplayName));
        }
    }

    [Fact]
    public async Task AskingAboutTooManyPlayers_IsRejected_AndPresenceNeedsAToken()
    {
        var player = await GuestAsync();
        var query = string.Join('&', Enumerable.Range(0, GetPresenceHandler.MaxPlayers + 1).Select(_ => $"playerIds={Guid.NewGuid()}"));

        (await SendAsync(player, $"/api/v1/presence?{query}")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await factory.CreateClient().GetAsync("/api/v1/presence/lobby", Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task AnInstanceShuttingDown_TakesItsPlayersOffline_WithoutWaitingForTheTtl()
    {
        var (survivor, stopping) = TwoInstances();
        await using var _ = survivor;
        var player = await GuestAsync(survivor);
        var client = await HubClient.ConnectAsync(stopping, LobbyHub.Path, player.AccessToken);
        await EventuallyOnlineAsync(player, expected: true, survivor);

        await stopping.DisposeAsync();
        await client.DisposeAsync();

        await EventuallyOnlineAsync(player, expected: false, survivor);
    }

    /// <summary>
    /// Two more API instances sharing Redis and, as in production, the token signing key, so a token from one is
    /// valid on the other.
    /// </summary>
    private (WebApplicationFactory<Program> A, WebApplicationFactory<Program> B) TwoInstances()
    {
        using var signingKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pem = signingKey.ExportPkcs8PrivateKeyPem();
        return (factory.WithSettings(Configure), factory.WithSettings(Configure));

        void Configure(IWebHostBuilder builder) => builder.UseSetting("Auth:Jwt:SigningKeyPem", pem);
    }

    private async Task<AuthTokens> GuestAsync(WebApplicationFactory<Program>? via = null) =>
        (await new AccountsApi((via ?? factory).CreateClient()).CreateGuestAsync()).Tokens;

    private async Task<bool> IsOnlineAsync(AuthTokens player, WebApplicationFactory<Program>? via = null)
    {
        var statuses = await GetAsync<List<PlayerPresence>>(player, $"/api/v1/presence?playerIds={player.PlayerId}", via);
        return statuses.Single().IsOnline;
    }

    /// <summary>Connects and disconnects finish on the server shortly after the client returns: poll for the result.</summary>
    private async Task EventuallyOnlineAsync(AuthTokens player, bool expected, WebApplicationFactory<Program>? via = null)
    {
        var deadline = DateTimeOffset.UtcNow + Wait;
        while (await IsOnlineAsync(player, via) != expected)
        {
            DateTimeOffset.UtcNow.ShouldBeLessThan(deadline, $"player never became {(expected ? "online" : "offline")}");
            await Task.Delay(100, Ct);
        }
    }

    private async Task<T> GetAsync<T>(AuthTokens player, string path, WebApplicationFactory<Program>? via = null)
    {
        var response = await SendAsync(player, path, via);
        response.IsSuccessStatusCode.ShouldBeTrue($"{(int)response.StatusCode} {response.Headers.WwwAuthenticate}");
        return (await response.Content.ReadFromJsonAsync<T>(LeaderboardTestData.Json, Ct))!;
    }

    private Task<HttpResponseMessage> SendAsync(AuthTokens player, string path, WebApplicationFactory<Program>? via = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", player.AccessToken);
        return (via ?? factory).CreateClient().SendAsync(request, Ct);
    }

    /// <summary>A game client on a hub, over WebSockets with the token in the query string.</summary>
    private sealed class HubClient : IAsyncDisposable
    {
        private readonly HubConnection _connection;
        private readonly Channel<long> _onlineCounts = Channel.CreateUnbounded<long>();
        private bool _disposed;

        private HubClient(HubConnection connection)
        {
            _connection = connection;
            connection.On<long>(nameof(ILobbyClient.OnlineCountChanged), count => _onlineCounts.Writer.TryWrite(count));
        }

        public ChannelReader<long> OnlineCounts => _onlineCounts.Reader;

        public static async Task<HubClient> ConnectAsync(WebApplicationFactory<Program> factory, string path, string accessToken)
        {
            var server = factory.Server;
            var connection = new HubConnectionBuilder()
                .WithUrl(new Uri(server.BaseAddress, $"{path}?access_token={Uri.EscapeDataString(accessToken)}"), options =>
                {
                    options.Transports = HttpTransportType.WebSockets;
                    options.SkipNegotiation = true;
                    options.WebSocketFactory = async (context, cancellationToken) =>
                        await server.CreateWebSocketClient().ConnectAsync(context.Uri, cancellationToken);
                })
                .Build();

            var client = new HubClient(connection);
            await connection.StartAsync(Ct);
            return client;
        }

        public Task<LobbyView> GetLobbyAsync(int size) => _connection.InvokeAsync<LobbyView>(nameof(LobbyHub.GetLobby), size, Ct);

        public async ValueTask DisposeAsync()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            await _connection.DisposeAsync();
        }
    }
}
