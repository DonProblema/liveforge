using System.Collections.Concurrent;
using System.Threading.Channels;
using Liveforge.Client.Realtime;
using Newtonsoft.Json.Linq;

namespace Liveforge.UnitTests.Client;

public sealed class HubConnectionTests
{
    private const char Rs = '\u001e';
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private readonly ConcurrentQueue<FakeWebSocket> _sockets = new();
    private readonly Channel<TimeSpan> _delays = Channel.CreateUnbounded<TimeSpan>();
    private int _tokens;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private HubConnection NewConnection(Func<TimeSpan, CancellationToken, Task>? delay = null) => new(
        new Uri("https://api.test/hubs/leaderboards"),
        _ => Task.FromResult("token-" + Interlocked.Increment(ref _tokens)),
        () =>
        {
            var socket = new FakeWebSocket();
            _sockets.Enqueue(socket);
            return socket;
        },
        delay ?? ((wait, cancellationToken) =>
        {
            _delays.Writer.TryWrite(wait);
            // Keep-alive waits forever here; reconnect delays (shorter) pass at once.
            return wait >= TimeSpan.FromSeconds(15) ? Task.Delay(Timeout.Infinite, cancellationToken) : Task.CompletedTask;
        }));

    [Fact]
    public async Task Start_ConnectsWithTheAccessToken_AndShakesHands()
    {
        using var connection = NewConnection();

        await connection.StartAsync(Ct);

        var socket = _sockets.Single();
        socket.Url!.ToString().ShouldBe("wss://api.test/hubs/leaderboards?access_token=token-1");
        (await socket.SentAsync()).ShouldBe("{\"protocol\":\"json\",\"version\":1}" + Rs);
        connection.State.ShouldBe(HubState.Connected);
    }

    [Fact]
    public async Task Start_Fails_WhenTheServerRefusesTheHandshake()
    {
        using var connection = new HubConnection(
            new Uri("http://api.test/hubs/lobby"), _ => Task.FromResult("t"),
            () => new FakeWebSocket("{\"error\":\"Requested protocol 'json' is not available.\"}" + Rs),
            (_, _) => Task.CompletedTask);

        var error = await Should.ThrowAsync<HubException>(() => connection.StartAsync(Ct));

        error.Message.ShouldContain("Handshake refused");
        connection.State.ShouldBe(HubState.Disconnected);
    }

    [Fact]
    public async Task Invoke_SendsTheCall_AndReturnsTheResult()
    {
        using var connection = NewConnection();
        await connection.StartAsync(Ct);
        var socket = _sockets.Single();
        await socket.SentAsync();

        var call = connection.InvokeAsync<int>("Add", [2, 3], Ct);
        var sent = JObject.Parse((await socket.SentAsync()).TrimEnd(Rs));
        sent["type"]!.Value<int>().ShouldBe(1);
        sent["target"]!.Value<string>().ShouldBe("Add");
        sent["arguments"]!.ToObject<int[]>().ShouldBe([2, 3]);
        socket.Push($"{{\"type\":3,\"invocationId\":\"{sent["invocationId"]}\",\"result\":5}}{Rs}");

        (await call.WaitAsync(Wait, Ct)).ShouldBe(5);
    }

    [Fact]
    public async Task Invoke_SurfacesTheServersErrorCode()
    {
        using var connection = NewConnection();
        await connection.StartAsync(Ct);
        var socket = _sockets.Single();
        await socket.SentAsync();

        var call = connection.InvokeAsync<int>("WatchLeaderboard", ["nope"], Ct);
        var sent = JObject.Parse((await socket.SentAsync()).TrimEnd(Rs));
        socket.Push($"{{\"type\":3,\"invocationId\":\"{sent["invocationId"]}\",\"error\":\"An unexpected error occurred invoking 'WatchLeaderboard' on the server. HubException: leaderboards.not_found\"}}{Rs}");

        (await Should.ThrowAsync<HubException>(() => call.WaitAsync(Wait, Ct))).Code.ShouldBe("leaderboards.not_found");
    }

    [Fact]
    public async Task ServerCalls_ReachTheirHandlers_EvenSeveralInOneFrame()
    {
        using var connection = NewConnection();
        var counts = Channel.CreateUnbounded<long>();
        connection.On<long>("OnlineCountChanged", count => counts.Writer.TryWrite(count));
        await connection.StartAsync(Ct);

        _sockets.Single().Push(
            $"{{\"type\":6}}{Rs}{{\"type\":1,\"target\":\"OnlineCountChanged\",\"arguments\":[41]}}{Rs}{{\"type\":1,\"target\":\"onlinecountchanged\",\"arguments\":[42]}}{Rs}");

        (await counts.Reader.ReadAsync(Ct).AsTask().WaitAsync(Wait, Ct)).ShouldBe(41);
        (await counts.Reader.ReadAsync(Ct).AsTask().WaitAsync(Wait, Ct)).ShouldBe(42);
    }

    [Fact]
    public async Task AFailingHandler_DoesNotDropTheConnection()
    {
        using var connection = NewConnection();
        var failures = Channel.CreateUnbounded<Exception>();
        var counts = Channel.CreateUnbounded<long>();
        connection.HandlerFailed += exception => failures.Writer.TryWrite(exception);
        connection.On<long>("Boom", _ => throw new InvalidOperationException("game bug"));
        connection.On<long>("OnlineCountChanged", count => counts.Writer.TryWrite(count));
        await connection.StartAsync(Ct);

        _sockets.Single().Push($"{{\"type\":1,\"target\":\"Boom\",\"arguments\":[1]}}{Rs}{{\"type\":1,\"target\":\"OnlineCountChanged\",\"arguments\":[7]}}{Rs}");

        (await failures.Reader.ReadAsync(Ct).AsTask().WaitAsync(Wait, Ct)).Message.ShouldBe("game bug");
        (await counts.Reader.ReadAsync(Ct).AsTask().WaitAsync(Wait, Ct)).ShouldBe(7);
        connection.State.ShouldBe(HubState.Connected);
    }

    [Fact]
    public async Task ADroppedConnection_Reconnects_WithAFreshToken_AndFailsCallsInFlight()
    {
        using var connection = NewConnection();
        var reconnecting = new TaskCompletionSource();
        var reconnected = new TaskCompletionSource();
        connection.Reconnecting += _ => reconnecting.TrySetResult();
        connection.Reconnected += () => reconnected.TrySetResult();
        await connection.StartAsync(Ct);
        var first = _sockets.Single();
        await first.SentAsync();
        var call = connection.InvokeAsync<int>("Slow", [], Ct);
        await first.SentAsync();

        first.CloseFromServer();

        await Should.ThrowAsync<HubException>(() => call.WaitAsync(Wait, Ct));
        await reconnecting.Task.WaitAsync(Wait, Ct);
        await reconnected.Task.WaitAsync(Wait, Ct);
        _sockets.Count.ShouldBe(2);
        _sockets.Last().Url!.Query.ShouldBe("?access_token=token-2");
        connection.State.ShouldBe(HubState.Connected);
    }

    [Fact]
    public async Task AServerCloseMessage_AlsoTriggersAReconnect()
    {
        using var connection = NewConnection();
        var reconnecting = new TaskCompletionSource<Exception?>();
        connection.Reconnecting += error => reconnecting.TrySetResult(error);
        await connection.StartAsync(Ct);

        _sockets.Single().Push($"{{\"type\":7,\"error\":\"Server shutting down\",\"allowReconnect\":true}}{Rs}");

        (await reconnecting.Task.WaitAsync(Wait, Ct))!.Message.ShouldBe("Server shutting down");
    }

    [Fact]
    public async Task KeepAlive_PingsTheServer_AndGivesUpOnASilentOne()
    {
        var now = DateTimeOffset.UtcNow;
        var keepAliveTicks = Channel.CreateUnbounded<TaskCompletionSource>();
        using var connection = new HubConnection(
            new Uri("http://api.test/hubs/lobby"), _ => Task.FromResult("t"),
            () =>
            {
                var socket = new FakeWebSocket();
                _sockets.Enqueue(socket);
                return socket;
            },
            async (wait, cancellationToken) =>
            {
                if (wait < TimeSpan.FromSeconds(15))
                {
                    await Task.Delay(Timeout.Infinite, cancellationToken); // Hold reconnects: this test checks the drop.
                }

                var tick = new TaskCompletionSource();
                keepAliveTicks.Writer.TryWrite(tick);
                await tick.Task.WaitAsync(cancellationToken);
            },
            () => now);
        var reconnecting = new TaskCompletionSource<Exception?>();
        connection.Reconnecting += error => reconnecting.TrySetResult(error);
        await connection.StartAsync(Ct);
        var socket = _sockets.Single();
        await socket.SentAsync();

        now += TimeSpan.FromSeconds(15);
        (await keepAliveTicks.Reader.ReadAsync(Ct)).SetResult();
        (await socket.SentAsync()).ShouldBe("{\"type\":6}" + Rs);

        now += TimeSpan.FromSeconds(16); // 31 s without hearing from the server.
        (await keepAliveTicks.Reader.ReadAsync(Ct)).SetResult();

        (await reconnecting.Task.WaitAsync(Wait, Ct)).ShouldBeOfType<TimeoutException>();
    }

    [Fact]
    public async Task Stop_ClosesTheSocket_AndRaisesClosed()
    {
        using var connection = NewConnection();
        var closed = new TaskCompletionSource<Exception?>();
        connection.Closed += error => closed.TrySetResult(error);
        await connection.StartAsync(Ct);

        await connection.StopAsync();

        (await closed.Task.WaitAsync(Wait, Ct)).ShouldBeNull();
        _sockets.Single().ClosedByClient.ShouldBeTrue();
        connection.State.ShouldBe(HubState.Disconnected);
        _sockets.Count.ShouldBe(1);
    }

    [Fact]
    public void HubUrls_UseWebSocketSchemes()
    {
        HubConnection.WithToken(new Uri("http://localhost:8080/hubs/lobby"), "a b").AbsoluteUri
            .ShouldBe("ws://localhost:8080/hubs/lobby?access_token=a%20b");
        HubConnection.WithToken(new Uri("https://api.example.com/hubs/lobby"), "t").AbsoluteUri
            .ShouldBe("wss://api.example.com/hubs/lobby?access_token=t");
    }

    /// <summary>A server end that answers the handshake, then sends what the test pushes.</summary>
    private sealed class FakeWebSocket(string handshakeAnswer = "{}\u001e") : IWebSocketConnection
    {
        private readonly Channel<string?> _incoming = Channel.CreateUnbounded<string?>();
        private readonly Channel<string> _sent = Channel.CreateUnbounded<string>();

        public Uri? Url { get; private set; }

        public bool ClosedByClient { get; private set; }

        public Task ConnectAsync(Uri url, CancellationToken cancellationToken)
        {
            Url = url;
            _incoming.Writer.TryWrite(handshakeAnswer);
            return Task.CompletedTask;
        }

        public Task SendAsync(string message, CancellationToken cancellationToken)
        {
            _sent.Writer.TryWrite(message);
            return Task.CompletedTask;
        }

        public async Task<string?> ReceiveAsync(CancellationToken cancellationToken) =>
            await _incoming.Reader.ReadAsync(cancellationToken);

        public Task CloseAsync(CancellationToken cancellationToken)
        {
            ClosedByClient = true;
            return Task.CompletedTask;
        }

        public void Push(string frame) => _incoming.Writer.TryWrite(frame);

        public void CloseFromServer() => _incoming.Writer.TryWrite(null);

        public async Task<string> SentAsync() =>
            await _sent.Reader.ReadAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(Wait);

        public void Dispose()
        {
        }
    }
}
