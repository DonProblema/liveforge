#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Liveforge.Client
{
    /// <summary>An HTTP request as the SDK builds it: absolute URL, headers and an optional JSON body.</summary>
    public sealed class HttpRequest
    {
        public HttpRequest(string method, Uri url)
        {
            Method = method;
            Url = url;
        }

        public string Method { get; }

        public Uri Url { get; }

        public IDictionary<string, string> Headers { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>JSON body, or null for none.</summary>
        public string? Body { get; set; }
    }

    public sealed class HttpResponse
    {
        public HttpResponse(int status, string body, IDictionary<string, string>? headers = null)
        {
            Status = status;
            Body = body;
            Headers = new Dictionary<string, string>(headers ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase);
        }

        public int Status { get; }

        public string Body { get; }

        public IReadOnlyDictionary<string, string> Headers { get; }

        public bool IsSuccess => Status >= 200 && Status < 300;
    }

    /// <summary>
    /// Sends HTTP requests. The SDK never touches the network directly, so each platform plugs in what works there:
    /// <see cref="HttpClientTransport"/> on .NET, desktop and mobile; <c>UnityWebRequest</c> in WebGL builds, where
    /// <see cref="HttpClient"/> does not work.
    /// </summary>
    public interface IHttpTransport
    {
        /// <summary>Returns any response the server sent, success or not. Throws only if no response arrived.</summary>
        Task<HttpResponse> SendAsync(HttpRequest request, CancellationToken cancellationToken);
    }

    public sealed class HttpClientTransport : IHttpTransport
    {
        private readonly HttpClient _client;

        public HttpClientTransport(HttpClient client) => _client = client ?? throw new ArgumentNullException(nameof(client));

        public async Task<HttpResponse> SendAsync(HttpRequest request, CancellationToken cancellationToken)
        {
            using var message = new HttpRequestMessage(new HttpMethod(request.Method), request.Url);
            if (request.Body != null)
            {
                message.Content = new StringContent(request.Body, Encoding.UTF8, "application/json");
            }

            foreach (var header in request.Headers)
            {
                message.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }

            using var response = await _client.SendAsync(message, cancellationToken).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            var headers = response.Headers.Concat(response.Content.Headers)
                .GroupBy(h => h.Key, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => string.Join(",", g.SelectMany(h => h.Value)), StringComparer.OrdinalIgnoreCase);
            return new HttpResponse((int)response.StatusCode, body, headers);
        }
    }
}
