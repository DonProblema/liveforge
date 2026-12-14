#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Liveforge.Client
{
    /// <summary>
    /// Entry point of the SDK. One instance per game session; it is safe to call from several async flows at once.
    /// <code>
    /// var client = new LiveforgeClient(new LiveforgeClientOptions("https://api.example.com"), transport, store);
    /// await client.SignInAsync();                       // resumes, or creates a guest on first launch
    /// var match = await client.Matches.StartAsync("endless-distance");
    /// // ... play ...
    /// var result = await client.Matches.SubmitAsync(match, score);
    /// </code>
    /// </summary>
    public sealed class LiveforgeClient
    {
        private readonly ApiConnection _api;

        public LiveforgeClient(LiveforgeClientOptions options, IHttpTransport transport, ISessionStore store)
        {
            if (options is null) throw new ArgumentNullException(nameof(options));
            if (transport is null) throw new ArgumentNullException(nameof(transport));
            if (store is null) throw new ArgumentNullException(nameof(store));

            Options = options;
            _api = new ApiConnection(options, transport, store);
            _api.SessionChanged += tokens => SessionChanged?.Invoke(tokens != null);
            Players = new PlayersApi(_api);
            Leaderboards = new LeaderboardsApi(_api);
            Matches = new MatchesApi(_api);
            Economy = new EconomyApi(_api);
            Rewards = new RewardsApi(_api);
            Presence = new PresenceApi(_api);
        }

        /// <summary>Raised with <c>true</c> when the player signs in (or the session is renewed), <c>false</c> when signed out.</summary>
        public event Action<bool>? SessionChanged;

        public LiveforgeClientOptions Options { get; }

        public bool IsSignedIn => _api.Tokens != null;

        public Guid? PlayerId => _api.Tokens?.PlayerId;

        /// <summary>True when this device holds guest credentials, i.e. the account is not (only) email-based.</summary>
        public bool HasGuestCredentials => _api.StoredValue(StoreKeys.DeviceSecret) != null;

        public PlayersApi Players { get; }

        public LeaderboardsApi Leaderboards { get; }

        public MatchesApi Matches { get; }

        public EconomyApi Economy { get; }

        public RewardsApi Rewards { get; }

        public PresenceApi Presence { get; }

        /// <summary>For the realtime hubs: a fresh access token, renewed first if it is about to expire.</summary>
        public Task<string> GetAccessTokenAsync(CancellationToken cancellationToken = default) => _api.GetAccessTokenAsync(cancellationToken);

        /// <summary>The API root the hubs live under.</summary>
        public Uri BaseUrl => _api.BaseUrl;

        /// <summary>
        /// What a game calls at startup. Resumes the stored session if it is still valid; otherwise signs in with
        /// this device's guest credentials; on the very first launch creates a guest account.
        /// </summary>
        public async Task SignInAsync(CancellationToken cancellationToken = default)
        {
            var refreshToken = _api.StoredValue(StoreKeys.RefreshToken);
            if (refreshToken != null && await _api.TryRefreshAsync(refreshToken, cancellationToken).ConfigureAwait(false))
            {
                return;
            }

            await SignInAsGuestAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Signs in as this device's guest, creating the guest the first time. The device secret the server returns
        /// once is kept in the session store: losing it means losing the guest account, so link an email
        /// (<see cref="LinkAccountAsync"/>) before the player changes devices.
        /// </summary>
        public async Task SignInAsGuestAsync(CancellationToken cancellationToken = default)
        {
            if (await _api.TrySignInAsGuestAgainAsync(cancellationToken).ConfigureAwait(false))
            {
                return;
            }

            if (_api.StoredValue(StoreKeys.DeviceSecret) != null)
            {
                // The server no longer accepts this device's credentials. Do not quietly create a new account over
                // the old one: the game should tell the player (and offer an email sign-in).
                throw new LiveforgeException(401, "client.guest_credentials_rejected",
                    "This device's guest credentials were rejected. Sign in with email, or sign out to start a new guest.");
            }

            // A fresh device id per attempt, stored only with its secret. Creation is not retried: if the answer is
            // lost, that id now belongs to an account whose secret we never saw, so the next attempt needs a new one.
            var deviceId = "lf-" + Guid.NewGuid().ToString("N");
            var session = await _api.SendAsync<GuestSession>(
                "POST", "api/v1/auth/guest", new GuestRequest(deviceId, null), authenticated: false, retryable: false, cancellationToken)
                .ConfigureAwait(false);
            if (session.DeviceSecret is null)
            {
                throw new LiveforgeException(500, "client.unexpected_response", "The server created no device secret for a new guest.");
            }

            _api.Store(StoreKeys.DeviceId, deviceId);
            _api.Store(StoreKeys.DeviceSecret, session.DeviceSecret);
            _api.SetTokens(session.Tokens);
        }

        public async Task RegisterAsync(string email, string password, string displayName, CancellationToken cancellationToken = default)
        {
            var tokens = await _api.SendAsync<AuthTokens>(
                "POST", "api/v1/auth/register", new { email, password, displayName }, authenticated: false, retryable: false, cancellationToken)
                .ConfigureAwait(false);
            _api.SetTokens(tokens);
        }

        public async Task LoginAsync(string email, string password, CancellationToken cancellationToken = default)
        {
            var tokens = await _api.SendAsync<AuthTokens>(
                "POST", "api/v1/auth/login", new { email, password }, authenticated: false, retryable: false, cancellationToken)
                .ConfigureAwait(false);
            _api.SetTokens(tokens);
        }

        /// <summary>Adds an email and password to the signed-in guest, keeping all progress.</summary>
        public Task<PlayerProfile> LinkAccountAsync(string email, string password, CancellationToken cancellationToken = default) =>
            _api.SendAsync<PlayerProfile>(
                "POST", "api/v1/auth/link", new { email, password }, authenticated: true, retryable: false, cancellationToken);

        /// <summary>
        /// Ends the session on the server and forgets it here. With <paramref name="forgetDevice"/>, also forgets
        /// the guest credentials: an unlinked guest account can then never be recovered.
        /// </summary>
        public async Task SignOutAsync(bool forgetDevice = false, CancellationToken cancellationToken = default)
        {
            var tokens = _api.Tokens;
            try
            {
                if (tokens != null)
                {
                    await _api.SendAsync(
                        "POST", "api/v1/auth/logout", new { refreshToken = tokens.RefreshToken }, authenticated: true, retryable: true, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
            catch (LiveforgeException)
            {
                // Signing out locally must work offline too; the refresh token simply expires on the server.
            }
            finally
            {
                if (forgetDevice)
                {
                    _api.Forget(StoreKeys.DeviceId);
                    _api.Forget(StoreKeys.DeviceSecret);
                }

                _api.SetTokens(null);
            }
        }

        private sealed class GuestRequest
        {
            public GuestRequest(string deviceId, string? deviceSecret)
            {
                DeviceId = deviceId;
                DeviceSecret = deviceSecret;
            }

            public string DeviceId { get; }

            public string? DeviceSecret { get; }
        }

        internal static string Query(params (string Name, object? Value)[] parameters)
        {
            var parts = parameters
                .Where(p => p.Value != null)
                .Select(p => p.Name + "=" + Uri.EscapeDataString(Convert.ToString(p.Value, CultureInfo.InvariantCulture) ?? ""))
                .ToList();
            return parts.Count == 0 ? "" : "?" + string.Join("&", parts);
        }
    }

    public sealed class PlayersApi
    {
        private readonly ApiConnection _api;

        internal PlayersApi(ApiConnection api) => _api = api;

        public Task<PlayerProfile> GetMeAsync(CancellationToken cancellationToken = default) =>
            _api.SendAsync<PlayerProfile>("GET", "api/v1/players/me", null, authenticated: true, retryable: true, cancellationToken);

        public Task<PlayerProfile> UpdateMeAsync(string? displayName, string? avatarId, CancellationToken cancellationToken = default) =>
            _api.SendAsync<PlayerProfile>(
                "PATCH", "api/v1/players/me", new { displayName, avatarId }, authenticated: true, retryable: true, cancellationToken);
    }

    public sealed class LeaderboardsApi
    {
        private readonly ApiConnection _api;

        internal LeaderboardsApi(ApiConnection api) => _api = api;

        public Task<List<LeaderboardSummary>> ListAsync(CancellationToken cancellationToken = default) =>
            _api.SendAsync<List<LeaderboardSummary>>("GET", "api/v1/leaderboards", null, authenticated: false, retryable: true, cancellationToken);

        /// <param name="top">1–100.</param>
        /// <param name="season">A past season's number; null for the current one.</param>
        public Task<LeaderboardPage> GetTopAsync(string key, int top = 10, int? season = null, CancellationToken cancellationToken = default) =>
            _api.SendAsync<LeaderboardPage>(
                "GET", "api/v1/leaderboards/" + Uri.EscapeDataString(key) + LiveforgeClient.Query(("top", top), ("season", season)),
                null, authenticated: false, retryable: true, cancellationToken);

        /// <summary>The player's rank and the <paramref name="range"/> players above and below.</summary>
        public Task<PlayerStanding> GetMyStandingAsync(string key, int range = 5, int? season = null, CancellationToken cancellationToken = default) =>
            _api.SendAsync<PlayerStanding>(
                "GET", "api/v1/leaderboards/" + Uri.EscapeDataString(key) + "/me" + LiveforgeClient.Query(("range", range), ("season", season)),
                null, authenticated: true, retryable: true, cancellationToken);
    }

    public sealed class MatchesApi
    {
        private readonly ApiConnection _api;

        internal MatchesApi(ApiConnection api) => _api = api;

        /// <summary>
        /// Starts a run. Not retried automatically: a lost answer would leave an orphan match, harmless but counted
        /// against the player's match rate limit. Call again if it fails.
        /// </summary>
        public Task<MatchTicket> StartAsync(string leaderboard, CancellationToken cancellationToken = default) =>
            _api.SendAsync<MatchTicket>("POST", "api/v1/matches", new { leaderboard }, authenticated: true, retryable: false, cancellationToken);

        /// <summary>
        /// Signs and submits the run's score. Safe to call again with the same ticket and score (e.g. after a
        /// connection drop): the server records it once and answers the same.
        /// </summary>
        public Task<MatchResult> SubmitAsync(MatchTicket ticket, long score, CancellationToken cancellationToken = default)
        {
            if (ticket is null) throw new ArgumentNullException(nameof(ticket));

            var signature = MatchSignature.Compute(ticket.SigningKey, ticket.MatchId, score);
            return _api.SendAsync<MatchResult>(
                "POST", "api/v1/matches/" + ticket.MatchId.ToString("D") + "/result", new { score, signature },
                authenticated: true, retryable: true, cancellationToken);
        }
    }

    public sealed class EconomyApi
    {
        private const string IdempotencyKeyHeader = "Idempotency-Key";
        private const string ReplayedHeader = "Idempotent-Replayed";
        private readonly ApiConnection _api;

        internal EconomyApi(ApiConnection api) => _api = api;

        public Task<List<StoreOffer>> GetOffersAsync(CancellationToken cancellationToken = default) =>
            _api.SendAsync<List<StoreOffer>>("GET", "api/v1/store/offers", null, authenticated: false, retryable: true, cancellationToken);

        /// <summary>
        /// Buys an offer. Retried safely: every attempt carries the same idempotency key, so the player is charged
        /// at most once. To make a purchase survive an app restart, create the key yourself, persist it until the
        /// call succeeds, and pass it here.
        /// </summary>
        public async Task<PurchaseReceipt> PurchaseAsync(string sku, string? idempotencyKey = null, CancellationToken cancellationToken = default)
        {
            var headers = new Dictionary<string, string> { [IdempotencyKeyHeader] = idempotencyKey ?? Guid.NewGuid().ToString("N") };
            var response = await _api.SendAsync(
                "POST", "api/v1/store/purchases", new { sku }, authenticated: true, retryable: true, cancellationToken, headers)
                .ConfigureAwait(false);
            var receipt = Json.Deserialize<PurchaseReceipt>(response.Body);
            receipt.IsReplay = response.Headers.TryGetValue(ReplayedHeader, out var replayed)
                && string.Equals(replayed, "true", StringComparison.OrdinalIgnoreCase);
            return receipt;
        }

        public Task<List<WalletBalance>> GetWalletAsync(CancellationToken cancellationToken = default) =>
            _api.SendAsync<List<WalletBalance>>("GET", "api/v1/players/me/wallet", null, authenticated: true, retryable: true, cancellationToken);

        /// <param name="before">A page's <see cref="LedgerPage.NextBefore"/>, for older entries.</param>
        public Task<LedgerPage> GetLedgerAsync(long? before = null, int? limit = null, CancellationToken cancellationToken = default) =>
            _api.SendAsync<LedgerPage>(
                "GET", "api/v1/players/me/ledger" + LiveforgeClient.Query(("before", before), ("limit", limit)),
                null, authenticated: true, retryable: true, cancellationToken);

        public Task<List<InventoryItem>> GetInventoryAsync(CancellationToken cancellationToken = default) =>
            _api.SendAsync<List<InventoryItem>>("GET", "api/v1/players/me/inventory", null, authenticated: true, retryable: true, cancellationToken);
    }

    public sealed class RewardsApi
    {
        private readonly ApiConnection _api;

        internal RewardsApi(ApiConnection api) => _api = api;

        public Task<DailyRewardStatus> GetDailyStatusAsync(CancellationToken cancellationToken = default) =>
            _api.SendAsync<DailyRewardStatus>("GET", "api/v1/rewards/daily", null, authenticated: true, retryable: true, cancellationToken);

        /// <summary>Claims today's login reward. Safe to retry: a second claim the same day pays nothing and says so.</summary>
        public Task<DailyClaim> ClaimDailyAsync(CancellationToken cancellationToken = default) =>
            _api.SendAsync<DailyClaim>("POST", "api/v1/rewards/daily/claim", null, authenticated: true, retryable: true, cancellationToken);

        /// <summary>Rewards waiting to be claimed (e.g. season prizes).</summary>
        public Task<List<RewardView>> ListPendingAsync(CancellationToken cancellationToken = default) =>
            _api.SendAsync<List<RewardView>>("GET", "api/v1/rewards", null, authenticated: true, retryable: true, cancellationToken);

        public Task<RewardClaim> ClaimAsync(Guid rewardId, CancellationToken cancellationToken = default) =>
            _api.SendAsync<RewardClaim>(
                "POST", "api/v1/rewards/" + rewardId.ToString("D") + "/claim", null, authenticated: true, retryable: true, cancellationToken);
    }

    public sealed class PresenceApi
    {
        private readonly ApiConnection _api;

        internal PresenceApi(ApiConnection api) => _api = api;

        /// <summary>How many players are online, and a sample of who.</summary>
        public Task<LobbyView> GetLobbyAsync(int? size = null, CancellationToken cancellationToken = default) =>
            _api.SendAsync<LobbyView>(
                "GET", "api/v1/presence/lobby" + LiveforgeClient.Query(("size", size)), null, authenticated: true, retryable: true, cancellationToken);

        /// <summary>Online status of up to 100 players (e.g. the rows of a leaderboard).</summary>
        public Task<List<PlayerPresence>> GetAsync(IEnumerable<Guid> playerIds, CancellationToken cancellationToken = default) =>
            _api.SendAsync<List<PlayerPresence>>(
                "GET", "api/v1/presence?" + string.Join("&", playerIds.Select(id => "playerIds=" + id.ToString("D"))),
                null, authenticated: true, retryable: true, cancellationToken);
    }
}
