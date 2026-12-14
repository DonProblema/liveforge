#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Liveforge.Client.Realtime
{
    public enum HubState { Disconnected, Connecting, Connected, Reconnecting }

    /// <summary>
    /// A small client for ASP.NET Core SignalR's JSON hub protocol over a WebSocket, enough for the Liveforge hubs:
    /// invocations with results, server-to-client calls, keep-alive and automatic reconnects. Used instead of
    /// Microsoft's client, which needs threads and APIs that Unity WebGL builds do not have.
    /// <para>
    /// Server calls and connection events are raised on the <see cref="SynchronizationContext"/> that created the
    /// connection (in Unity, the main thread), so handlers can touch game objects.
    /// </para>
    /// </summary>
    public sealed class HubConnection : IDisposable
    {
        private const char RecordSeparator = '\u001e';
        private static readonly TimeSpan KeepAliveInterval = TimeSpan.FromSeconds(15);

        // The server drops a client it has not heard from in 30 s; we give it the same patience.
        private static readonly TimeSpan ServerTimeout = TimeSpan.FromSeconds(30);

        private static readonly TimeSpan[] ReconnectDelays =
        {
            TimeSpan.Zero, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30),
        };

        private readonly Uri _hubUrl;
        private readonly Func<CancellationToken, Task<string>> _accessTokenProvider;
        private readonly Func<IWebSocketConnection> _socketFactory;
        private readonly Func<TimeSpan, CancellationToken, Task> _delay;
        private readonly Func<DateTimeOffset> _clock;
        private readonly SynchronizationContext? _context;
        private readonly Dictionary<string, Action<JArray>> _handlers = new Dictionary<string, Action<JArray>>(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, TaskCompletionSource<JToken?>> _pending =
            new ConcurrentDictionary<string, TaskCompletionSource<JToken?>>();
        private readonly object _gate = new object();

        private IWebSocketConnection? _socket;
        private CancellationTokenSource? _lifetime;
        private long _invocationId;
        private DateTimeOffset _lastReceived;
        private HubState _state = HubState.Disconnected;

        public HubConnection(
            Uri hubUrl,
            Func<CancellationToken, Task<string>> accessTokenProvider,
            Func<IWebSocketConnection> socketFactory,
            Func<TimeSpan, CancellationToken, Task> delay,
            Func<DateTimeOffset>? clock = null)
        {
            _hubUrl = hubUrl ?? throw new ArgumentNullException(nameof(hubUrl));
            _accessTokenProvider = accessTokenProvider ?? throw new ArgumentNullException(nameof(accessTokenProvider));
            _socketFactory = socketFactory ?? throw new ArgumentNullException(nameof(socketFactory));
            _delay = delay ?? throw new ArgumentNullException(nameof(delay));
            _clock = clock ?? (() => DateTimeOffset.UtcNow);
            _context = SynchronizationContext.Current;
        }

        /// <summary>The connection dropped; it is trying to reconnect. The argument says why.</summary>
        public event Action<Exception?>? Reconnecting;

        /// <summary>Connected again. Server-side state (watched leaderboards) is gone and must be restored.</summary>
        public event Action? Reconnected;

        /// <summary>
        /// A handler registered with <see cref="On{T}"/> threw. Only raised without a synchronization context;
        /// with one (Unity), the exception surfaces there, e.g. in the console.
        /// </summary>
        public event Action<Exception>? HandlerFailed;

        /// <summary>Stopped for good: by <see cref="StopAsync"/>, or because the session can no longer authenticate.</summary>
        public event Action<Exception?>? Closed;

        public HubState State
        {
            get { lock (_gate) { return _state; } }
        }

        /// <summary>Registers what to do when the server calls <paramref name="method"/>. Register before starting.</summary>
        public void On<T>(string method, Action<T> handler) =>
            _handlers[method] = arguments => handler(arguments[0].ToObject<T>(Json.Serializer)!);

        public async Task StartAsync(CancellationToken cancellationToken = default)
        {
            CancellationTokenSource lifetime;
            lock (_gate)
            {
                if (_state != HubState.Disconnected)
                {
                    throw new InvalidOperationException("The connection is already started.");
                }

                _state = HubState.Connecting;
                lifetime = _lifetime = new CancellationTokenSource();
            }

            try
            {
                await ConnectAsync(lifetime.Token, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                lock (_gate)
                {
                    _state = HubState.Disconnected;
                }

                lifetime.Cancel();
                throw;
            }

            SetState(HubState.Connected);
            _ = RunAsync(lifetime.Token);
        }

        public async Task StopAsync()
        {
            CancellationTokenSource? lifetime;
            IWebSocketConnection? socket;
            lock (_gate)
            {
                if (_state == HubState.Disconnected)
                {
                    return;
                }

                lifetime = _lifetime;
                socket = _socket;
                _lifetime = null;
                _socket = null;
                _state = HubState.Disconnected;
            }

            lifetime?.Cancel();
            if (socket != null)
            {
                try
                {
                    await socket.CloseAsync(CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // Already gone; nothing else to release.
                }

                socket.Dispose();
            }

            FailPending(new OperationCanceledException("The connection was stopped."));
            Raise(() => Closed?.Invoke(null));
        }

        /// <summary>Calls a hub method and returns its result. Fails if the connection drops before the answer.</summary>
        public async Task<T> InvokeAsync<T>(string method, object?[] arguments, CancellationToken cancellationToken = default)
        {
            var result = await InvokeCoreAsync(method, arguments, cancellationToken).ConfigureAwait(false);
            return result is null ? default! : result.ToObject<T>(Json.Serializer)!;
        }

        public Task InvokeAsync(string method, object?[] arguments, CancellationToken cancellationToken = default) =>
            InvokeCoreAsync(method, arguments, cancellationToken);

        private async Task<JToken?> InvokeCoreAsync(string method, object?[] arguments, CancellationToken cancellationToken)
        {
            var socket = CurrentSocket() ?? throw new InvalidOperationException("The hub is not connected.");
            var id = Interlocked.Increment(ref _invocationId).ToString(CultureInfo.InvariantCulture);
            var completion = new TaskCompletionSource<JToken?>();
            _pending[id] = completion;
            try
            {
                var message = new JObject
                {
                    ["type"] = 1,
                    ["invocationId"] = id,
                    ["target"] = method,
                    ["arguments"] = JArray.FromObject(arguments, Json.Serializer),
                };
                await socket.SendAsync(Frame(message), cancellationToken).ConfigureAwait(false);
                using (cancellationToken.Register(() => completion.TrySetCanceled()))
                {
                    return await completion.Task.ConfigureAwait(false);
                }
            }
            finally
            {
                _pending.TryRemove(id, out _);
            }
        }

        private async Task ConnectAsync(CancellationToken lifetime, CancellationToken cancellationToken)
        {
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(lifetime, cancellationToken))
            {
                var token = await _accessTokenProvider(linked.Token).ConfigureAwait(false);
                var socket = _socketFactory();
                try
                {
                    await socket.ConnectAsync(WithToken(_hubUrl, token), linked.Token).ConfigureAwait(false);
                    await socket.SendAsync("{\"protocol\":\"json\",\"version\":1}" + RecordSeparator, linked.Token).ConfigureAwait(false);

                    var handshake = await socket.ReceiveAsync(linked.Token).ConfigureAwait(false)
                        ?? throw new HubException("The server closed the connection during the handshake.");
                    var records = handshake.Split(new[] { RecordSeparator }, StringSplitOptions.RemoveEmptyEntries);
                    var answer = JObject.Parse(records[0]);
                    if (answer["error"] != null)
                    {
                        throw new HubException("Handshake refused: " + answer.Value<string>("error"));
                    }

                    lock (_gate)
                    {
                        // Stopped while connecting: do not resurrect the connection.
                        lifetime.ThrowIfCancellationRequested();
                        _socket = socket;
                        _lastReceived = _clock();
                    }

                    // A server message can arrive in the same frame as the handshake answer.
                    foreach (var record in records.Skip(1))
                    {
                        Dispatch(record);
                    }
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            }
        }

        /// <summary>Reads until the connection drops, then reconnects; until stopped.</summary>
        private async Task RunAsync(CancellationToken lifetime)
        {
            while (!lifetime.IsCancellationRequested)
            {
                var error = await ReceiveUntilClosedAsync(lifetime).ConfigureAwait(false);
                if (lifetime.IsCancellationRequested)
                {
                    return;
                }

                FailPending(new HubException("The connection was lost.", error));
                var old = CurrentSocket();
                lock (_gate)
                {
                    _socket = null;
                }

                old?.Dispose();
                SetState(HubState.Reconnecting);
                Raise(() => Reconnecting?.Invoke(error));

                if (!await ReconnectAsync(lifetime).ConfigureAwait(false))
                {
                    return;
                }
            }
        }

        private async Task<Exception?> ReceiveUntilClosedAsync(CancellationToken lifetime)
        {
            var socket = CurrentSocket();
            if (socket is null)
            {
                return null;
            }

            using (var connection = CancellationTokenSource.CreateLinkedTokenSource(lifetime))
            {
                var keepAlive = KeepAliveAsync(socket, connection);
                try
                {
                    while (true)
                    {
                        var text = await socket.ReceiveAsync(connection.Token).ConfigureAwait(false);
                        if (text is null)
                        {
                            return null;
                        }

                        lock (_gate)
                        {
                            _lastReceived = _clock();
                        }

                        foreach (var record in text.Split(new[] { RecordSeparator }, StringSplitOptions.RemoveEmptyEntries))
                        {
                            var close = Dispatch(record);
                            if (close != null)
                            {
                                return close;
                            }
                        }
                    }
                }
                catch (Exception exception)
                {
                    return exception is OperationCanceledException && !lifetime.IsCancellationRequested
                        ? new TimeoutException("The server stopped answering.")
                        : exception;
                }
                finally
                {
                    connection.Cancel();
                    await keepAlive.ConfigureAwait(false);
                }
            }
        }

        /// <summary>Pings the server every 15 s, and gives up on it after 30 s of silence.</summary>
        private async Task KeepAliveAsync(IWebSocketConnection socket, CancellationTokenSource connection)
        {
            try
            {
                while (!connection.IsCancellationRequested)
                {
                    await _delay(KeepAliveInterval, connection.Token).ConfigureAwait(false);
                    DateTimeOffset lastReceived;
                    lock (_gate)
                    {
                        lastReceived = _lastReceived;
                    }

                    if (_clock() - lastReceived > ServerTimeout)
                    {
                        connection.Cancel();
                        return;
                    }

                    await socket.SendAsync("{\"type\":6}" + RecordSeparator, connection.Token).ConfigureAwait(false);
                }
            }
            catch (Exception)
            {
                // Cancelled, or the send failed because the socket is gone: the receive loop sees the same thing.
                connection.Cancel();
            }
        }

        private async Task<bool> ReconnectAsync(CancellationToken lifetime)
        {
            for (var attempt = 0; !lifetime.IsCancellationRequested; attempt++)
            {
                try
                {
                    await _delay(ReconnectDelays[Math.Min(attempt, ReconnectDelays.Length - 1)], lifetime).ConfigureAwait(false);
                    await ConnectAsync(lifetime, CancellationToken.None).ConfigureAwait(false);
                    SetState(HubState.Connected);
                    Raise(() => Reconnected?.Invoke());
                    return true;
                }
                catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
                {
                    return false;
                }
                catch (LiveforgeException exception) when (exception.IsUnauthorized)
                {
                    // Signed out, or the session could not be renewed: retrying cannot help.
                    lock (_gate)
                    {
                        _state = HubState.Disconnected;
                        _lifetime = null;
                    }

                    Raise(() => Closed?.Invoke(exception));
                    return false;
                }
                catch (Exception)
                {
                    // Server or network still down: keep trying with the longest delay.
                }
            }

            return false;
        }

        /// <summary>Handles one protocol record. Returns the error if the server closed the connection.</summary>
        private HubException? Dispatch(string record)
        {
            var message = JObject.Parse(record);
            switch (message.Value<int>("type"))
            {
                case 1: // Invocation: the server calls a client method.
                    var target = message.Value<string>("target") ?? "";
                    if (_handlers.TryGetValue(target, out var handler))
                    {
                        var arguments = (JArray?)message["arguments"] ?? new JArray();
                        Raise(() => handler(arguments));
                    }

                    return null;

                case 3: // Completion of one of our invocations.
                    var id = message.Value<string>("invocationId");
                    if (id != null && _pending.TryGetValue(id, out var completion))
                    {
                        var error = message.Value<string>("error");
                        if (error != null)
                        {
                            completion.TrySetException(new HubException(error));
                        }
                        else
                        {
                            completion.TrySetResult(message["result"]);
                        }
                    }

                    return null;

                case 7: // Close.
                    var reason = message.Value<string>("error");
                    return new HubException(reason ?? "The server closed the connection.");

                default: // 6 = ping; anything newer is ignored, as the protocol requires.
                    return null;
            }
        }

        private void FailPending(Exception error)
        {
            foreach (var pending in _pending.Values)
            {
                pending.TrySetException(error);
            }
        }

        private IWebSocketConnection? CurrentSocket()
        {
            lock (_gate)
            {
                return _socket;
            }
        }

        private void SetState(HubState state)
        {
            lock (_gate)
            {
                if (_state != HubState.Disconnected)
                {
                    _state = state;
                }
            }
        }

        private void Raise(Action action)
        {
            if (_context is null)
            {
                try
                {
                    action();
                }
                catch (Exception exception)
                {
                    // A game bug in a handler must not take the connection down.
                    HandlerFailed?.Invoke(exception);
                }
            }
            else
            {
                _context.Post(_ => action(), null);
            }
        }

        private static string Frame(JObject message) => message.ToString(Formatting.None) + RecordSeparator;

        internal static Uri WithToken(Uri hubUrl, string accessToken)
        {
            var builder = new UriBuilder(hubUrl)
            {
                Scheme = hubUrl.Scheme == "https" ? "wss" : hubUrl.Scheme == "http" ? "ws" : hubUrl.Scheme,
            };
            if ((builder.Port == 443 && builder.Scheme == "wss") || (builder.Port == 80 && builder.Scheme == "ws"))
            {
                builder.Port = -1;
            }

            var query = builder.Query.TrimStart('?');
            builder.Query = (query.Length > 0 ? query + "&" : "") + "access_token=" + Uri.EscapeDataString(accessToken);
            return builder.Uri;
        }

        public void Dispose()
        {
            _ = StopAsync();
        }
    }

    /// <summary>A hub call failed, or the connection dropped.</summary>
    public sealed class HubException : Exception
    {
        private const string ServerErrorMarker = "HubException: ";

        public HubException(string message, Exception? innerException = null)
            : base(message, innerException)
        {
            // The server reports "An unexpected error occurred invoking 'X' on the server. HubException: <code>".
            var marker = message.LastIndexOf(ServerErrorMarker, StringComparison.Ordinal);
            Code = marker >= 0 ? message.Substring(marker + ServerErrorMarker.Length) : null;
        }

        /// <summary>The server's error code (e.g. <c>leaderboards.not_found</c>); null if the connection failed instead.</summary>
        public string? Code { get; }
    }
}
