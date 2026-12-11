using System.Net;
using System.Threading.Channels;
using Liveforge.Api.Realtime;
using Liveforge.Application.Accounts;
using Liveforge.Application.Leaderboards;
using Liveforge.Domain.Leaderboards;
using Liveforge.IntegrationTests.Accounts;
using Liveforge.IntegrationTests.Leaderboards;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace Liveforge.IntegrationTests.Realtime;

public sealed class LeaderboardHubTests(LiveforgeApiFactory factory)
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private readonly LeaderboardTestData _data = new(factory.Services);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task APlayerWhoIsPassed_IsToldByWhom_AndTheirNewRank()
    {
        var key = await _data.CreateLeaderboardAsync();
        var ana = await GuestAsync();
        var ben = await GuestAsync();
        await _data.RecordAsync(key, ana.PlayerId, 500);
        await using var anaClient = await PlayerClient.ConnectAsync(factory, ana.AccessToken);
        await anaClient.WatchAsync(key); // also loads the ranking, so the next write reports rank changes

        await _data.RecordAsync(key, ben.PlayerId, 600);

        var notification = await anaClient.Overtaken.ReadAsync(Ct).AsTask().WaitAsync(Wait, Ct);
        notification.Leaderboard.ShouldBe(key);
        notification.YourRank.ShouldBe(2);
        notification.YourScore.ShouldBe(500);
        notification.By.PlayerId.ShouldBe(ben.PlayerId);
        notification.By.Rank.ShouldBe(1);
        notification.By.Score.ShouldBe(600);
        notification.By.DisplayName.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task Watching_ReturnsTheCurrentTop_ThenPushesItWhenItChanges()
    {
        var key = await _data.CreateLeaderboardAsync();
        var players = await _data.CreatePlayersAsync(2);
        await _data.RecordAsync(key, players[0], 500);
        await using var client = await PlayerClient.ConnectAsync(factory, (await GuestAsync()).AccessToken);

        var snapshot = await client.WatchAsync(key);
        await _data.RecordAsync(key, players[1], 700);

        snapshot.Entries.Select(e => e.PlayerId).ShouldBe([players[0]]);
        var pushed = await client.TopChanged.ReadAsync(Ct).AsTask().WaitAsync(Wait, Ct);
        pushed.Key.ShouldBe(key);
        pushed.Entries.Select(e => (e.PlayerId, e.Score)).ShouldBe([(players[1], 700L), (players[0], 500L)]);
    }

    [Fact]
    public async Task ABurstOfChanges_IsPushedAsAFewUpdates_EndingWithTheLatestTop()
    {
        var key = await _data.CreateLeaderboardAsync();
        var players = await _data.CreatePlayersAsync(20);
        await using var client = await PlayerClient.ConnectAsync(factory, (await GuestAsync()).AccessToken);
        await client.WatchAsync(key);

        for (var i = 0; i < players.Count; i++)
        {
            await _data.RecordAsync(key, players[i], 100 + i);
        }

        // Wait until a push shows the final top, then count everything received.
        LeaderboardPage latest;
        var received = 0;
        do
        {
            latest = await client.TopChanged.ReadAsync(Ct).AsTask().WaitAsync(Wait, Ct);
            received++;
        }
        while (latest.Entries[0].PlayerId != players[^1]);

        latest.Entries.Count.ShouldBe(LeaderboardHub.TopSize);
        received.ShouldBeLessThan(players.Count / 2);
    }

    [Fact]
    public async Task ThroughTheBackplane_APlayerOnOneInstanceHearsAboutAScoreSubmittedOnAnother()
    {
        await using var otherInstance = factory.WithSettings(_ => { });
        var otherData = new LeaderboardTestData(otherInstance.Services);
        var key = await _data.CreateLeaderboardAsync();
        var ana = await GuestAsync();
        var ben = await GuestAsync();
        await _data.RecordAsync(key, ana.PlayerId, 500);
        await using var anaClient = await PlayerClient.ConnectAsync(factory, ana.AccessToken);
        await anaClient.WatchAsync(key);

        await otherData.RecordAsync(key, ben.PlayerId, 600);

        var notification = await anaClient.Overtaken.ReadAsync(Ct).AsTask().WaitAsync(Wait, Ct);
        notification.By.PlayerId.ShouldBe(ben.PlayerId);
    }

    [Fact]
    public async Task WatchingAnUnknownLeaderboard_FailsWithItsErrorCode()
    {
        await using var client = await PlayerClient.ConnectAsync(factory, (await GuestAsync()).AccessToken);

        var error = await Should.ThrowAsync<HubException>(() => client.WatchAsync("no-such-board"));

        error.Message.ShouldContain(LeaderboardErrors.NotFound.Code);
    }

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("not-a-token", HttpStatusCode.Unauthorized)]
    [InlineData("valid", HttpStatusCode.OK)]
    public async Task OnlySignedInPlayers_CanConnect(string? token, HttpStatusCode expected)
    {
        // The negotiate request is the first step of every connection; the token rides in the query string, as it
        // must for browser WebSockets.
        if (token == "valid")
        {
            token = (await GuestAsync()).AccessToken;
        }

        var url = $"{LeaderboardHub.Path}/negotiate?negotiateVersion=1" + (token is null ? "" : $"&access_token={Uri.EscapeDataString(token)}");
        var response = await factory.CreateClient().PostAsync(new Uri(url, UriKind.Relative), content: null, Ct);

        response.StatusCode.ShouldBe(expected);
    }

    [Fact]
    public async Task ATokenInTheQueryString_IsIgnoredOutsideHubs()
    {
        var token = (await GuestAsync()).AccessToken;

        var response = await factory.CreateClient().GetAsync(
            new Uri($"/api/v1/players/me?access_token={Uri.EscapeDataString(token)}", UriKind.Relative), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    private async Task<AuthTokens> GuestAsync() => (await new AccountsApi(factory.CreateClient()).CreateGuestAsync()).Tokens;

    /// <summary>
    /// A game client connected the way a browser or WebGL build would: WebSockets, token in the query string.
    /// Pushed messages are collected in channels so tests can await them.
    /// </summary>
    private sealed class PlayerClient : IAsyncDisposable
    {
        private readonly HubConnection _connection;

        private PlayerClient(HubConnection connection)
        {
            _connection = connection;
            connection.On<LeaderboardPage>(nameof(ILeaderboardClient.TopChanged), page => TopChangedWriter.TryWrite(page));
            connection.On<OvertakenNotification>(nameof(ILeaderboardClient.Overtaken), n => OvertakenWriter.TryWrite(n));
        }

        private readonly Channel<LeaderboardPage> _topChanged = Channel.CreateUnbounded<LeaderboardPage>();
        private readonly Channel<OvertakenNotification> _overtaken = Channel.CreateUnbounded<OvertakenNotification>();

        private ChannelWriter<LeaderboardPage> TopChangedWriter => _topChanged.Writer;

        private ChannelWriter<OvertakenNotification> OvertakenWriter => _overtaken.Writer;

        public ChannelReader<LeaderboardPage> TopChanged => _topChanged.Reader;

        public ChannelReader<OvertakenNotification> Overtaken => _overtaken.Reader;

        public static async Task<PlayerClient> ConnectAsync(WebApplicationFactory<Program> factory, string accessToken)
        {
            var server = factory.Server;
            var url = new Uri(server.BaseAddress, $"{LeaderboardHub.Path}?access_token={Uri.EscapeDataString(accessToken)}");
            var connection = new HubConnectionBuilder()
                .WithUrl(url, options =>
                {
                    options.Transports = HttpTransportType.WebSockets;
                    options.SkipNegotiation = true;
                    options.WebSocketFactory = async (context, cancellationToken) =>
                        await server.CreateWebSocketClient().ConnectAsync(context.Uri, cancellationToken);
                })
                .AddJsonProtocol(json => json.PayloadSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()))
                .Build();

            var client = new PlayerClient(connection);
            try
            {
                await connection.StartAsync(Ct);
            }
            catch
            {
                await connection.DisposeAsync();
                throw;
            }

            return client;
        }

        public Task<LeaderboardPage> WatchAsync(string key) =>
            _connection.InvokeAsync<LeaderboardPage>(nameof(LeaderboardHub.WatchLeaderboard), key, Ct);

        public ValueTask DisposeAsync() => _connection.DisposeAsync();
    }
}
