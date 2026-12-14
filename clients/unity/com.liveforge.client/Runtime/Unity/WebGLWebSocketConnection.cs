#nullable enable
#if UNITY_WEBGL && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using AOT;
using Liveforge.Client.Realtime;

namespace Liveforge.Client.Unity
{
    /// <summary>
    /// The browser's WebSocket, for WebGL builds, where <c>System.Net.WebSockets</c> is not available.
    /// The JavaScript side is <c>Plugins/WebGL/LiveforgeWebSocket.jslib</c>; it calls back on the main thread.
    /// </summary>
    public sealed class WebGLWebSocketConnection : IWebSocketConnection
    {
        private delegate void OpenCallback(int id);
        private delegate void MessageCallback(int id, IntPtr message);
        private delegate void CloseCallback(int id, int code);

        [DllImport("__Internal")]
        private static extern void LiveforgeWs_Init(OpenCallback onOpen, MessageCallback onMessage, CloseCallback onClose);

        // Strings as Unity documents for .jslib plugins: IL2CPP passes them as UTF-8, read with UTF8ToString.
#pragma warning disable CA2101
        [DllImport("__Internal")]
        private static extern int LiveforgeWs_Connect(string url);

        [DllImport("__Internal")]
        private static extern int LiveforgeWs_Send(int id, string message);
#pragma warning restore CA2101

        [DllImport("__Internal")]
        private static extern void LiveforgeWs_Close(int id);

        private static readonly Dictionary<int, WebGLWebSocketConnection> Connections = new Dictionary<int, WebGLWebSocketConnection>();
        private static bool _initialized;

        private readonly Queue<string?> _received = new Queue<string?>();
        private TaskCompletionSource<bool>? _opened;
        private TaskCompletionSource<string?>? _waiting;
        private int _id;
        private bool _closed;

        public Task ConnectAsync(Uri url, CancellationToken cancellationToken)
        {
            if (!_initialized)
            {
                LiveforgeWs_Init(OnOpen, OnMessage, OnClose);
                _initialized = true;
            }

            _opened = new TaskCompletionSource<bool>();
            _id = LiveforgeWs_Connect(url.AbsoluteUri);
            Connections[_id] = this;
            cancellationToken.Register(() =>
            {
                if (_opened.TrySetCanceled())
                {
                    LiveforgeWs_Close(_id);
                }
            });
            return _opened.Task;
        }

        public Task SendAsync(string message, CancellationToken cancellationToken)
        {
            if (_closed || LiveforgeWs_Send(_id, message) == 0)
            {
                throw new InvalidOperationException("The WebSocket is not open.");
            }

            return Task.CompletedTask;
        }

        public Task<string?> ReceiveAsync(CancellationToken cancellationToken)
        {
            if (_received.Count > 0)
            {
                return Task.FromResult(_received.Dequeue());
            }

            if (_closed)
            {
                return Task.FromResult<string?>(null);
            }

            var waiting = _waiting = new TaskCompletionSource<string?>();
            var registration = cancellationToken.Register(() => waiting.TrySetCanceled());
            // One receive per message on a long-lived token: release each registration, or they pile up.
            waiting.Task.ContinueWith(_ => registration.Dispose(), TaskContinuationOptions.ExecuteSynchronously);
            return waiting.Task;
        }

        public Task CloseAsync(CancellationToken cancellationToken)
        {
            LiveforgeWs_Close(_id);
            return Task.CompletedTask;
        }

        public void Dispose()
        {
            if (!_closed)
            {
                LiveforgeWs_Close(_id);
            }
        }

        private void Deliver(string? message)
        {
            var waiting = _waiting;
            _waiting = null;
            if (waiting is null || !waiting.TrySetResult(message))
            {
                _received.Enqueue(message);
            }
        }

        [MonoPInvokeCallback(typeof(OpenCallback))]
        private static void OnOpen(int id)
        {
            if (Connections.TryGetValue(id, out var connection))
            {
                connection._opened?.TrySetResult(true);
            }
        }

        [MonoPInvokeCallback(typeof(MessageCallback))]
        private static void OnMessage(int id, IntPtr message)
        {
            if (Connections.TryGetValue(id, out var connection))
            {
                connection.Deliver(Marshal.PtrToStringUTF8(message));
            }
        }

        [MonoPInvokeCallback(typeof(CloseCallback))]
        private static void OnClose(int id, int code)
        {
            if (!Connections.TryGetValue(id, out var connection))
            {
                return;
            }

            Connections.Remove(id);
            connection._closed = true;
            if (connection._opened != null && connection._opened.TrySetException(new HubException("Could not connect (WebSocket code " + code + ").")))
            {
                return;
            }

            connection.Deliver(null);
        }
    }
}
#endif
