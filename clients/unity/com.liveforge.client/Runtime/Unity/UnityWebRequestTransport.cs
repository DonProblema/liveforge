#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine.Networking;

namespace Liveforge.Client.Unity
{
    /// <summary>
    /// HTTP through <see cref="UnityWebRequest"/>: works on every platform Unity builds for, WebGL included (where it
    /// becomes the browser's fetch). Call from the main thread, as with any UnityWebRequest.
    /// </summary>
    public sealed class UnityWebRequestTransport : IHttpTransport
    {
        /// <summary>Seconds before a request is abandoned; it then counts as a network error.</summary>
        public int TimeoutSeconds { get; set; } = 30;

        public async Task<HttpResponse> SendAsync(HttpRequest request, CancellationToken cancellationToken)
        {
            using (var web = new UnityWebRequest(request.Url, request.Method))
            {
                web.downloadHandler = new DownloadHandlerBuffer();
                web.timeout = TimeoutSeconds;
                if (request.Body != null)
                {
                    web.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(request.Body)) { contentType = "application/json" };
                    web.SetRequestHeader("Content-Type", "application/json");
                }

                foreach (var header in request.Headers)
                {
                    web.SetRequestHeader(header.Key, header.Value);
                }

                var done = new TaskCompletionSource<bool>();
                web.SendWebRequest().completed += _ => done.TrySetResult(true);
                using (cancellationToken.Register(web.Abort))
                {
                    await done.Task;
                }

                cancellationToken.ThrowIfCancellationRequested();
                if (web.result == UnityWebRequest.Result.ConnectionError || web.result == UnityWebRequest.Result.DataProcessingError)
                {
                    // No answer from the server (offline, DNS, timeout, refused by CORS in a browser).
                    throw new IOException(web.error ?? "The request failed.");
                }

                var headers = web.GetResponseHeaders() ?? new Dictionary<string, string>();
                return new HttpResponse((int)web.responseCode, web.downloadHandler.text ?? "", headers);
            }
        }
    }
}
