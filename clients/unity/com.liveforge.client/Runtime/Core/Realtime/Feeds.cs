#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Liveforge.Client.Realtime
{
    /// <summary>
    /// Live leaderboards (<c>/hubs/leaderboards</c>): the top 10 of watched leaderboards as it changes, and a
    /// notification when someone pushes the player down a place. Being connected also counts the player as online.
    /// After a reconnect it watches the same leaderboards again and raises <see cref="TopChanged"/> with their
    /// current top, so nothing missed while offline stays on screen.
    /// </summary>
    public sealed class LeaderboardFeed : IDisposable
    {
        private readonly HashSet<string> _watched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly object _gate = new object();

        public LeaderboardFeed(LiveforgeClient client, Func<IWebSocketConnection> socketFactory)
        {
            if (client is null) throw new ArgumentNullException(nameof(client));

            Connection = new HubConnection(
                new Uri(client.BaseUrl, "hubs/leaderboards"), client.GetAccessTokenAsync, socketFactory, client.Options.Delay, client.Options.Clock);
            Connection.On<LeaderboardPage>("TopChanged", page => TopChanged?.Invoke(page));
            Connection.On<OvertakenNotification>("Overtaken", notification => Overtaken?.Invoke(notification));
            Connection.Reconnected += () => _ = WatchAgainAsync();
        }

        /// <summary>A watched leaderboard's top changed. Also raised after a reconnect.</summary>
        public event Action<LeaderboardPage>? TopChanged;

        /// <summary>Someone beat the player's best score, on any leaderboard: no need to watch it.</summary>
        public event Action<OvertakenNotification>? Overtaken;

        /// <summary>Connection state and events (reconnecting, closed).</summary>
        public HubConnection Connection { get; }

        public Task StartAsync(CancellationToken cancellationToken = default) => Connection.StartAsync(cancellationToken);

        public Task StopAsync() => Connection.StopAsync();

        /// <summary>Starts receiving <see cref="TopChanged"/> for a leaderboard and returns its current top.</summary>
        public async Task<LeaderboardPage> WatchAsync(string leaderboard, CancellationToken cancellationToken = default)
        {
            var page = await Connection.InvokeAsync<LeaderboardPage>("WatchLeaderboard", new object?[] { leaderboard }, cancellationToken)
                .ConfigureAwait(false);
            lock (_gate)
            {
                _watched.Add(leaderboard);
            }

            return page;
        }

        public async Task UnwatchAsync(string leaderboard, CancellationToken cancellationToken = default)
        {
            lock (_gate)
            {
                _watched.Remove(leaderboard);
            }

            await Connection.InvokeAsync("UnwatchLeaderboard", new object?[] { leaderboard }, cancellationToken).ConfigureAwait(false);
        }

        private async Task WatchAgainAsync()
        {
            List<string> watched;
            lock (_gate)
            {
                watched = _watched.ToList();
            }

            foreach (var leaderboard in watched)
            {
                try
                {
                    // No ConfigureAwait(false): this runs on the context Reconnected was raised on (Unity's main thread),
                    // and TopChanged must be raised there too.
                    var page = await Connection.InvokeAsync<LeaderboardPage>("WatchLeaderboard", new object?[] { leaderboard });
                    TopChanged?.Invoke(page);
                }
                catch (Exception)
                {
                    // Dropped again: the next Reconnected tries again.
                    return;
                }
            }
        }

        public void Dispose() => Connection.Dispose();
    }

    /// <summary>
    /// The lobby (<c>/hubs/lobby</c>): how many players are online, live. Being connected counts the player as online.
    /// </summary>
    public sealed class LobbyFeed : IDisposable
    {
        public LobbyFeed(LiveforgeClient client, Func<IWebSocketConnection> socketFactory)
        {
            if (client is null) throw new ArgumentNullException(nameof(client));

            Connection = new HubConnection(
                new Uri(client.BaseUrl, "hubs/lobby"), client.GetAccessTokenAsync, socketFactory, client.Options.Delay, client.Options.Clock);
            Connection.On<long>("OnlineCountChanged", count => OnlineCountChanged?.Invoke(count));
            Connection.Reconnected += () => _ = RefreshAsync();
        }

        /// <summary>The online count changed. Also raised after a reconnect, with the current count.</summary>
        public event Action<long>? OnlineCountChanged;

        public HubConnection Connection { get; }

        /// <summary>Connects and returns who is online now (the server only pushes changes from then on).</summary>
        public async Task<LobbyView> StartAsync(int size = 20, CancellationToken cancellationToken = default)
        {
            await Connection.StartAsync(cancellationToken).ConfigureAwait(false);
            return await GetLobbyAsync(size, cancellationToken).ConfigureAwait(false);
        }

        public Task StopAsync() => Connection.StopAsync();

        /// <summary>The online count and a sample of who is online, most recently active first.</summary>
        public Task<LobbyView> GetLobbyAsync(int size = 20, CancellationToken cancellationToken = default) =>
            Connection.InvokeAsync<LobbyView>("GetLobby", new object?[] { size }, cancellationToken);

        private async Task RefreshAsync()
        {
            try
            {
                // No ConfigureAwait(false): raise the event on the context Reconnected was raised on.
                var lobby = await GetLobbyAsync(1);
                OnlineCountChanged?.Invoke(lobby.OnlineCount);
            }
            catch (Exception)
            {
                // Dropped again: the next Reconnected tries again.
            }
        }

        public void Dispose() => Connection.Dispose();
    }
}
