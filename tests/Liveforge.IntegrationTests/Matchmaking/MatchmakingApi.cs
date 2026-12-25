using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Channels;
using Liveforge.Api.Realtime;
using Liveforge.Application.Matches;
using Liveforge.Application.Matchmaking;
using Liveforge.IntegrationTests.Accounts;
using Liveforge.IntegrationTests.Leaderboards;
using Liveforge.IntegrationTests.Matches;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;

namespace Liveforge.IntegrationTests.Matchmaking;

/// <summary>A player's game client: searches, polls, plays duels and listens to the lobby hub.</summary>
internal sealed class MatchmakingApi
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);

    private readonly HttpClient _client;
    private readonly string _accessToken;

    private MatchmakingApi(HttpClient client, Guid playerId, string accessToken)
    {
        _client = client;
        _accessToken = accessToken;
        PlayerId = playerId;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public Guid PlayerId { get; }

    public static async Task<MatchmakingApi> NewPlayerAsync(WebApplicationFactory<Program> api)
    {
        var client = api.CreateClient();
        var tokens = (await new AccountsApi(client).CreateGuestAsync()).Tokens;
        return new MatchmakingApi(client, tokens.PlayerId, tokens.AccessToken);
    }

    public Task<HttpResponseMessage> TryFindAsync(string leaderboard) =>
        SendAsync(HttpMethod.Post, "/api/v1/matchmaking/ticket", new { leaderboard });

    public async Task<TicketView> FindAsync(string leaderboard) => await ReadAsync<TicketView>(await TryFindAsync(leaderboard));

    public Task<HttpResponseMessage> TryGetTicketAsync() => SendAsync(HttpMethod.Get, "/api/v1/matchmaking/ticket");

    public async Task<TicketView> GetTicketAsync() => await ReadAsync<TicketView>(await TryGetTicketAsync());

    public Task<HttpResponseMessage> CancelAsync() => SendAsync(HttpMethod.Delete, "/api/v1/matchmaking/ticket");

    public Task<HttpResponseMessage> TryGetDuelAsync(Guid duelId) => SendAsync(HttpMethod.Get, $"/api/v1/duels/{duelId}");

    public async Task<DuelView> GetDuelAsync(Guid duelId) => await ReadAsync<DuelView>(await TryGetDuelAsync(duelId));

    public Task<HttpResponseMessage> TryStartAsync(Guid duelId) => SendAsync(HttpMethod.Post, $"/api/v1/duels/{duelId}/start");

    public async Task<MatchStarted> StartAsync(Guid duelId) => await ReadAsync<MatchStarted>(await TryStartAsync(duelId));

    public Task<HttpResponseMessage> TryForfeitAsync(Guid duelId) => SendAsync(HttpMethod.Post, $"/api/v1/duels/{duelId}/forfeit");

    public async Task<DuelView> ForfeitAsync(Guid duelId) => await ReadAsync<DuelView>(await TryForfeitAsync(duelId));

    public async Task<IReadOnlyList<RatingView>> GetRatingsAsync() =>
        await ReadAsync<List<RatingView>>(await SendAsync(HttpMethod.Get, "/api/v1/players/me/ratings"));

    public async Task SubmitAsync(MatchStarted match, long score) =>
        (await new MatchesApi(_client, _accessToken).SubmitAsync(match, score)).StatusCode.ShouldBe(HttpStatusCode.OK);

    public async Task PlayAsync(Guid duelId, long score) => await SubmitAsync(await StartAsync(duelId), score);

    /// <summary>Polls like a client would, until an opponent is found.</summary>
    public async Task<DuelView> WaitForDuelAsync()
    {
        var deadline = DateTimeOffset.UtcNow + Wait;
        while (true)
        {
            var ticket = await GetTicketAsync();
            if (ticket.Status == TicketStatus.Matched)
            {
                return ticket.Duel!;
            }

            DateTimeOffset.UtcNow.ShouldBeLessThan(deadline, "no opponent was found in time");
            await Task.Delay(100, Ct);
        }
    }

    public async Task<DuelView> WaitForResultAsync(Guid duelId)
    {
        var deadline = DateTimeOffset.UtcNow + Wait;
        while (true)
        {
            var duel = await GetDuelAsync(duelId);
            if (duel.You.Result is not null)
            {
                return duel;
            }

            DateTimeOffset.UtcNow.ShouldBeLessThan(deadline, "the duel was not settled in time");
            await Task.Delay(100, Ct);
        }
    }

    public Task<LobbyListener> ListenAsync(WebApplicationFactory<Program> api) => LobbyListener.ConnectAsync(api, _accessToken);

    public static async Task<string> CodeOf(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString()!;

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body = null)
    {
        var request = new HttpRequestMessage(method, path) { Content = body is null ? null : JsonContent.Create(body) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _accessToken);
        return _client.SendAsync(request, Ct);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<T>(LeaderboardTestData.Json, Ct))!;
    }
}

/// <summary>What the lobby hub pushes to one player.</summary>
internal sealed class LobbyListener : IAsyncDisposable
{
    private readonly HubConnection _connection;
    private readonly Channel<DuelView> _found = Channel.CreateUnbounded<DuelView>();
    private readonly Channel<DuelView> _settled = Channel.CreateUnbounded<DuelView>();

    private LobbyListener(HubConnection connection)
    {
        _connection = connection;
        connection.On<DuelView>(nameof(ILobbyClient.MatchFound), duel => _found.Writer.TryWrite(duel));
        connection.On<DuelView>(nameof(ILobbyClient.DuelSettled), duel => _settled.Writer.TryWrite(duel));
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<LobbyListener> ConnectAsync(WebApplicationFactory<Program> api, string accessToken)
    {
        var server = api.Server;
        var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(server.BaseAddress, $"{LobbyHub.Path}?access_token={Uri.EscapeDataString(accessToken)}"), options =>
            {
                options.Transports = HttpTransportType.WebSockets;
                options.SkipNegotiation = true;
                options.WebSocketFactory = async (context, cancellationToken) =>
                    await server.CreateWebSocketClient().ConnectAsync(context.Uri, cancellationToken);
            })
            .Build();
        var listener = new LobbyListener(connection);
        await connection.StartAsync(Ct);
        return listener;
    }

    public Task<DuelView> NextFoundAsync() => _found.Reader.ReadAsync(Ct).AsTask().WaitAsync(TimeSpan.FromSeconds(15), Ct);

    public Task<DuelView> NextSettledAsync() => _settled.Reader.ReadAsync(Ct).AsTask().WaitAsync(TimeSpan.FromSeconds(15), Ct);

    public ValueTask DisposeAsync() => _connection.DisposeAsync();
}
