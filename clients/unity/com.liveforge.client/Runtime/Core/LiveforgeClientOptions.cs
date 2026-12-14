#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Liveforge.Client
{
    public sealed class LiveforgeClientOptions
    {
        public LiveforgeClientOptions(string baseUrl)
        {
            if (string.IsNullOrWhiteSpace(baseUrl))
            {
                throw new ArgumentException("The API base URL is required, e.g. https://api.example.com", nameof(baseUrl));
            }

            BaseUrl = baseUrl;
        }

        /// <summary>The API root, e.g. <c>http://localhost:8080</c>.</summary>
        public string BaseUrl { get; }

        /// <summary>Prefix of every key written to the <see cref="ISessionStore"/>. Use one per environment.</summary>
        public string StoreKeyPrefix { get; set; } = "liveforge.";

        /// <summary>The current time; replaceable in tests.</summary>
        public Func<DateTimeOffset> Clock { get; set; } = () => DateTimeOffset.UtcNow;

        /// <summary>
        /// How to wait (retry backoff, hub keep-alive, reconnect). <see cref="Task.Delay(TimeSpan, CancellationToken)"/>
        /// by default; Unity passes <c>Awaitable.WaitForSecondsAsync</c>, which also works in WebGL builds.
        /// </summary>
        public Func<TimeSpan, CancellationToken, Task> Delay { get; set; } = (delay, cancellationToken) => Task.Delay(delay, cancellationToken);
    }
}
