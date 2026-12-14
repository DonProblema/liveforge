#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace Liveforge.Client
{
    /// <summary>
    /// Every request goes through here. It keeps the session usable without the game having to think about it:
    /// <list type="bullet">
    /// <item>Access tokens are refreshed shortly before they expire, and once more if the server still says 401.
    /// Concurrent requests share one refresh: refresh tokens rotate, and the server treats reuse as theft.</item>
    /// <item>If the session cannot be refreshed and the player is a guest, it signs in again with the stored device
    /// credentials, so a guest never gets logged out.</item>
    /// <item>Requests that are safe to repeat are retried on network errors and 429/502/503/504, honouring
    /// <c>Retry-After</c>. Requests that are not (starting a match, a first guest sign-in) are never retried.</item>
    /// </list>
    /// <para>
    /// The SDK never uses <c>ConfigureAwait(false)</c>: awaits resume on the caller's context, which in Unity is the
    /// main thread. WebGL builds have no other thread, so a continuation sent to the thread pool would never run.
    /// </para>
    /// </summary>
#pragma warning disable CA1001 // The SemaphoreSlim never allocates a wait handle (only WaitAsync is used): nothing to dispose.
    internal sealed class ApiConnection
#pragma warning restore CA1001
    {
        public const int MaxRetries = 2;
        private static readonly TimeSpan RefreshMargin = TimeSpan.FromSeconds(60);

        private readonly Uri _baseUrl;
        private readonly IHttpTransport _transport;
        private readonly ISessionStore _store;
        private readonly LiveforgeClientOptions _options;
        private readonly SemaphoreSlim _refreshLock = new SemaphoreSlim(1, 1);
        private AuthTokens? _tokens;

        public ApiConnection(LiveforgeClientOptions options, IHttpTransport transport, ISessionStore store)
        {
            _options = options;
            _baseUrl = new Uri(options.BaseUrl.TrimEnd('/') + "/");
            _transport = transport;
            _store = store;
        }

        public event Action<AuthTokens?>? SessionChanged;

        public AuthTokens? Tokens => _tokens;

        public Uri BaseUrl => _baseUrl;

        public string? StoredValue(string name) => _store.Get(_options.StoreKeyPrefix + name);

        public void Store(string name, string value) => _store.Set(_options.StoreKeyPrefix + name, value);

        public void Forget(string name) => _store.Delete(_options.StoreKeyPrefix + name);

        public void SetTokens(AuthTokens? tokens)
        {
            _tokens = tokens;
            if (tokens is null)
            {
                Forget(StoreKeys.RefreshToken);
            }
            else
            {
                Store(StoreKeys.RefreshToken, tokens.RefreshToken);
            }

            SessionChanged?.Invoke(tokens);
        }

        /// <summary>A valid access token, refreshed first if it is about to expire.</summary>
        public async Task<string> GetAccessTokenAsync(CancellationToken cancellationToken)
        {
            var tokens = _tokens ?? throw new LiveforgeException(401, "client.not_signed_in", "Sign in first.");
            if (tokens.AccessTokenExpiresAt - _options.Clock() > RefreshMargin)
            {
                return tokens.AccessToken;
            }

            await RefreshAsync(tokens.AccessToken, cancellationToken);
            return _tokens!.AccessToken;
        }

        public async Task<T> SendAsync<T>(
            string method, string path, object? body, bool authenticated, bool retryable, CancellationToken cancellationToken,
            IDictionary<string, string>? headers = null)
        {
            var response = await SendAsync(method, path, body, authenticated, retryable, cancellationToken, headers);
            return Json.Deserialize<T>(response.Body);
        }

        public async Task<HttpResponse> SendAsync(
            string method, string path, object? body, bool authenticated, bool retryable, CancellationToken cancellationToken,
            IDictionary<string, string>? headers = null)
        {
            var refreshed = false;
            for (var attempt = 0; ; attempt++)
            {
                var request = new HttpRequest(method, new Uri(_baseUrl, path.TrimStart('/')));
                request.Body = body is null ? null : Json.Serialize(body);
                if (headers != null)
                {
                    foreach (var header in headers)
                    {
                        request.Headers[header.Key] = header.Value;
                    }
                }

                string? accessToken = null;
                if (authenticated)
                {
                    accessToken = await GetAccessTokenAsync(cancellationToken);
                    request.Headers["Authorization"] = "Bearer " + accessToken;
                }

                HttpResponse response;
                try
                {
                    response = await _transport.SendAsync(request, cancellationToken);
                }
                catch (Exception exception) when (!(exception is OperationCanceledException) || !cancellationToken.IsCancellationRequested)
                {
                    if (retryable && attempt < MaxRetries)
                    {
                        await _options.Delay(Backoff(attempt), cancellationToken);
                        continue;
                    }

                    throw new LiveforgeException(0, LiveforgeException.NetworkErrorCode, "Could not reach the server: " + exception.Message);
                }

                if (response.IsSuccess)
                {
                    return response;
                }

                // Revoked or expired early (e.g. the signing key was rotated): refresh once and repeat.
                if (response.Status == 401 && authenticated && !refreshed)
                {
                    refreshed = true;
                    await RefreshAsync(accessToken!, cancellationToken);
                    attempt--;
                    continue;
                }

                var error = ToException(response);
                if (retryable && error.IsTransient && attempt < MaxRetries)
                {
                    await _options.Delay(error.RetryAfter ?? Backoff(attempt), cancellationToken);
                    continue;
                }

                throw error;
            }
        }

        /// <summary>
        /// Refreshes the session, unless another request already did since <paramref name="staleAccessToken"/> was
        /// read. Falls back to a guest sign-in with the stored device credentials.
        /// </summary>
        private async Task RefreshAsync(string staleAccessToken, CancellationToken cancellationToken)
        {
            await _refreshLock.WaitAsync(cancellationToken);
            try
            {
                if (_tokens != null && _tokens.AccessToken != staleAccessToken)
                {
                    return; // Someone else refreshed while we waited.
                }

                var refreshToken = _tokens?.RefreshToken ?? StoredValue(StoreKeys.RefreshToken);
                if (refreshToken != null && await TryRefreshAsync(refreshToken, cancellationToken))
                {
                    return;
                }

                if (!await TrySignInAsGuestAgainAsync(cancellationToken))
                {
                    SetTokens(null);
                    throw new LiveforgeException(401, "client.session_expired", "The session expired. Sign in again.");
                }
            }
            finally
            {
                _refreshLock.Release();
            }
        }

        /// <summary>
        /// Never retried: the server rotates the refresh token on use, so repeating a request it already answered
        /// would look like a stolen token and end the session.
        /// </summary>
        public async Task<bool> TryRefreshAsync(string refreshToken, CancellationToken cancellationToken)
        {
            try
            {
                var tokens = await SendAsync<AuthTokens>(
                    "POST", "api/v1/auth/refresh", new { refreshToken }, authenticated: false, retryable: false, cancellationToken)
                    ;
                SetTokens(tokens);
                return true;
            }
            catch (LiveforgeException exception) when (exception.Status == 401 || exception.Status == 400)
            {
                return false;
            }
        }

        public async Task<bool> TrySignInAsGuestAgainAsync(CancellationToken cancellationToken)
        {
            var deviceId = StoredValue(StoreKeys.DeviceId);
            var deviceSecret = StoredValue(StoreKeys.DeviceSecret);
            if (deviceId is null || deviceSecret is null)
            {
                return false;
            }

            try
            {
                var session = await SendAsync<GuestSession>(
                    "POST", "api/v1/auth/guest", new { deviceId, deviceSecret }, authenticated: false, retryable: true, cancellationToken)
                    ;
                SetTokens(session.Tokens);
                return true;
            }
            catch (LiveforgeException exception) when (exception.Status == 401)
            {
                return false;
            }
        }

        private static TimeSpan Backoff(int attempt) => TimeSpan.FromMilliseconds(500 * Math.Pow(3, attempt));

        internal static LiveforgeException ToException(HttpResponse response)
        {
            ProblemDetails? problem = null;
            try
            {
                problem = string.IsNullOrWhiteSpace(response.Body) ? null : Json.Deserialize<ProblemDetails>(response.Body);
            }
            catch (JsonException)
            {
                // Not problem details (e.g. a proxy's HTML error page): fall back to the status code.
            }

            TimeSpan? retryAfter = null;
            if (response.Headers.TryGetValue("Retry-After", out var value)
                && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds))
            {
                retryAfter = TimeSpan.FromSeconds(seconds);
            }

            var code = problem?.Code ?? "http." + response.Status.ToString(CultureInfo.InvariantCulture);
            var message = problem?.Detail ?? problem?.Title ?? "The server answered " + response.Status.ToString(CultureInfo.InvariantCulture) + ".";
            return new LiveforgeException(response.Status, code, message, retryAfter);
        }
    }

    internal static class StoreKeys
    {
        public const string DeviceId = "device_id";
        public const string DeviceSecret = "device_secret";
        public const string RefreshToken = "refresh_token";
    }
}
