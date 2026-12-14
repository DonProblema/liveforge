#nullable enable
using System;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Liveforge.Client.Realtime
{
    /// <summary>
    /// A text WebSocket. Like <see cref="IHttpTransport"/>, a seam for platforms: <see cref="ClientWebSocketConnection"/>
    /// everywhere <see cref="ClientWebSocket"/> works; the browser's WebSocket in Unity WebGL builds.
    /// Each instance is used for one connection.
    /// </summary>
    public interface IWebSocketConnection : IDisposable
    {
        Task ConnectAsync(Uri url, CancellationToken cancellationToken);

        Task SendAsync(string message, CancellationToken cancellationToken);

        /// <summary>The next complete text message, or null once the server closed the connection.</summary>
        Task<string?> ReceiveAsync(CancellationToken cancellationToken);

        Task CloseAsync(CancellationToken cancellationToken);
    }

    public sealed class ClientWebSocketConnection : IWebSocketConnection
    {
        private readonly Func<Uri, CancellationToken, Task<WebSocket>> _connect;
        private readonly byte[] _buffer = new byte[8192];
        private readonly SemaphoreSlim _sendLock = new SemaphoreSlim(1, 1);
        private WebSocket? _socket;

        public ClientWebSocketConnection()
            : this(async (url, cancellationToken) =>
            {
                var socket = new ClientWebSocket();
                try
                {
                    await socket.ConnectAsync(url, cancellationToken).ConfigureAwait(false);
                    return socket;
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            })
        {
        }

        /// <summary>Over any <see cref="WebSocket"/>, e.g. an in-memory test server's.</summary>
        public ClientWebSocketConnection(Func<Uri, CancellationToken, Task<WebSocket>> connect) =>
            _connect = connect ?? throw new ArgumentNullException(nameof(connect));

        public async Task ConnectAsync(Uri url, CancellationToken cancellationToken) =>
            _socket = await _connect(url, cancellationToken).ConfigureAwait(false);

        private WebSocket Socket => _socket ?? throw new InvalidOperationException("Not connected.");

        public async Task SendAsync(string message, CancellationToken cancellationToken)
        {
            // ClientWebSocket allows one send at a time; invocations and pings come from different flows.
            await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var bytes = Encoding.UTF8.GetBytes(message);
                await Socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _sendLock.Release();
            }
        }

        public async Task<string?> ReceiveAsync(CancellationToken cancellationToken)
        {
            using (var message = new MemoryStream())
            {
                while (true)
                {
                    var result = await Socket.ReceiveAsync(new ArraySegment<byte>(_buffer), cancellationToken).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        return null;
                    }

                    message.Write(_buffer, 0, result.Count);
                    if (result.EndOfMessage)
                    {
                        return Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);
                    }
                }
            }
        }

        public async Task CloseAsync(CancellationToken cancellationToken)
        {
            if (_socket != null && (_socket.State == WebSocketState.Open || _socket.State == WebSocketState.CloseReceived))
            {
                await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, cancellationToken).ConfigureAwait(false);
            }
        }

        public void Dispose()
        {
            _socket?.Dispose();
            _sendLock.Dispose();
        }
    }
}
