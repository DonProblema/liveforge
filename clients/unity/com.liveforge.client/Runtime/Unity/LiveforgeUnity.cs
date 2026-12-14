#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;
using Liveforge.Client.Realtime;
using UnityEngine;

namespace Liveforge.Client.Unity
{
    /// <summary>
    /// Builds the SDK with what works on the current platform: UnityWebRequest for HTTP, PlayerPrefs for the session,
    /// the browser's WebSocket in WebGL builds and <c>ClientWebSocket</c> elsewhere, and waits measured in real time.
    /// Create the client once (e.g. in a bootstrap scene) and call it from the main thread.
    /// </summary>
    public static class LiveforgeUnity
    {
        public static LiveforgeClient CreateClient(string baseUrl, string storeKeyPrefix = "liveforge.")
        {
            var options = new LiveforgeClientOptions(baseUrl)
            {
                StoreKeyPrefix = storeKeyPrefix,
                Delay = RealTimeDelayAsync,
            };
            return new LiveforgeClient(options, new UnityWebRequestTransport(), new PlayerPrefsSessionStore());
        }

        /// <summary>Live leaderboards. Start it after signing in; stop it in <c>OnDestroy</c>.</summary>
        public static LeaderboardFeed CreateLeaderboardFeed(LiveforgeClient client) => new LeaderboardFeed(client, WebSockets);

        /// <summary>Online count. Start it after signing in; stop it in <c>OnDestroy</c>.</summary>
        public static LobbyFeed CreateLobbyFeed(LiveforgeClient client) => new LobbyFeed(client, WebSockets);

        private static readonly Func<IWebSocketConnection> WebSockets =
#if UNITY_WEBGL && !UNITY_EDITOR
            () => new WebGLWebSocketConnection();
#else
            () => new ClientWebSocketConnection();
#endif

        /// <summary>
        /// Waits on the main thread, frame by frame, in unscaled time: <c>Task.Delay</c> needs timers WebGL lacks,
        /// and scaled time would stop the hub keep-alive while the game is paused (<c>Time.timeScale = 0</c>).
        /// </summary>
        private static async Task RealTimeDelayAsync(TimeSpan delay, CancellationToken cancellationToken)
        {
            var until = Time.realtimeSinceStartupAsDouble + delay.TotalSeconds;
            while (Time.realtimeSinceStartupAsDouble < until)
            {
                await Awaitable.NextFrameAsync(cancellationToken);
            }
        }
    }
}
