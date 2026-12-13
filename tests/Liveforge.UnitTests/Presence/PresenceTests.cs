using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Application.Abstractions.Presence;
using Liveforge.Application.Presence;
using Liveforge.Domain.Players;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Liveforge.UnitTests.Presence;

public sealed class PresenceTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero));
    private readonly FakePresenceStore _store = new();
    private readonly PresenceTracker _tracker;
    private readonly Guid _player = Guid.CreateVersion7();

    public PresenceTests() =>
        _tracker = new PresenceTracker(_store, _clock, Options.Create(new PresenceOptions()), NullLogger<PresenceTracker>.Instance);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FirstConnection_MarksThePlayerOnline_ForOneTtl()
    {
        await _tracker.ConnectedAsync(_player, Ct);

        var (players, expiresAt) = _store.Touches.ShouldHaveSingleItem();
        players.ShouldBe([_player]);
        expiresAt.ShouldBe(_clock.GetUtcNow() + new PresenceOptions().Ttl);
        _tracker.LocalPlayerCount.ShouldBe(1);
    }

    [Fact]
    public async Task ExtraConnections_DoNotTouchTheStore_AndOnlyTheLastDisconnectLeaves()
    {
        await _tracker.ConnectedAsync(_player, Ct);
        await _tracker.ConnectedAsync(_player, Ct);
        await _tracker.DisconnectedAsync(_player, Ct);

        _store.Touches.Count.ShouldBe(1);
        _store.Leaves.ShouldBeEmpty();

        await _tracker.DisconnectedAsync(_player, Ct);

        _store.Leaves.ShouldBe([_player]);
        _tracker.LocalPlayerCount.ShouldBe(0);
    }

    [Fact]
    public async Task Heartbeat_RenewsEveryLocalPlayerInOneCall()
    {
        var other = Guid.CreateVersion7();
        await _tracker.ConnectedAsync(_player, Ct);
        await _tracker.ConnectedAsync(other, Ct);
        _clock.Advance(TimeSpan.FromSeconds(15));

        await _tracker.HeartbeatAsync(Ct);

        var (players, expiresAt) = _store.Touches[^1];
        players.ShouldBe([_player, other], ignoreOrder: true);
        expiresAt.ShouldBe(_clock.GetUtcNow() + new PresenceOptions().Ttl);
    }

    [Fact]
    public async Task Heartbeat_WithNoPlayers_DoesNothing()
    {
        await _tracker.HeartbeatAsync(Ct);

        _store.Touches.ShouldBeEmpty();
    }

    [Fact]
    public async Task StoreOutage_NeverFailsAConnection_AndTheHeartbeatRestoresPresence()
    {
        _store.Down = true;
        await _tracker.ConnectedAsync(_player, Ct);
        await _tracker.HeartbeatAsync(Ct);
        _tracker.LocalPlayerCount.ShouldBe(1);

        _store.Down = false;
        await _tracker.HeartbeatAsync(Ct);

        _store.Touches.ShouldHaveSingleItem().Players.ShouldBe([_player]);
    }

    [Fact]
    public async Task Shutdown_TakesEveryLocalPlayerOffline()
    {
        var other = Guid.CreateVersion7();
        await _tracker.ConnectedAsync(_player, Ct);
        await _tracker.ConnectedAsync(_player, Ct);
        await _tracker.ConnectedAsync(other, Ct);

        await _tracker.LeaveAllAsync(Ct);

        _store.Leaves.ShouldBe([_player, other], ignoreOrder: true);
        _tracker.LocalPlayerCount.ShouldBe(0);
    }

    [Fact]
    public async Task ConcurrentConnectsAndDisconnects_EndBalanced()
    {
        await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => _tracker.ConnectedAsync(_player, Ct)));
        await Task.WhenAll(Enumerable.Range(0, 49).Select(_ => _tracker.DisconnectedAsync(_player, Ct)));

        _tracker.LocalPlayerCount.ShouldBe(1);
        _store.Touches.Count.ShouldBe(1);
        _store.Leaves.ShouldBeEmpty();
    }

    [Fact]
    public void Options_RequireATtlOfAtLeastTwoHeartbeats()
    {
        var options = new PresenceOptions { HeartbeatInterval = TimeSpan.FromSeconds(30), Ttl = TimeSpan.FromSeconds(45) };

        options.Validate(new System.ComponentModel.DataAnnotations.ValidationContext(options)).ShouldNotBeEmpty();
        new PresenceOptions().Validate(new System.ComponentModel.DataAnnotations.ValidationContext(options)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Lobby_ReturnsTheCountAndNamedPlayers_SkippingUnknownOnes()
    {
        var known = Guid.CreateVersion7();
        var deleted = Guid.CreateVersion7();
        _store.Online.AddRange([known, deleted]);
        var players = new FakeNames(new Dictionary<Guid, string> { [known] = "Ada" });

        var lobby = (await new GetLobbyHandler(_store, players, _clock).HandleAsync(10, Ct)).Value;

        lobby.OnlineCount.ShouldBe(2);
        lobby.Players.ShouldBe([new OnlinePlayer(known, "Ada")]);
    }

    [Fact]
    public async Task Presence_ForAListOfPlayers_SaysWhoIsOnline()
    {
        var offline = Guid.CreateVersion7();
        _store.Online.Add(_player);

        var result = (await new GetPresenceHandler(_store, _clock).HandleAsync([_player, offline, _player], Ct)).Value;

        result.ShouldBe([new PlayerPresence(_player, true), new PlayerPresence(offline, false)]);
    }

    [Fact]
    public async Task Presence_ForTooManyPlayers_IsRejected()
    {
        var ids = Enumerable.Range(0, GetPresenceHandler.MaxPlayers + 1).Select(_ => Guid.CreateVersion7()).ToList();

        (await new GetPresenceHandler(_store, _clock).HandleAsync(ids, Ct)).Error.ShouldBe(PresenceErrors.TooManyPlayers);
    }

    [Fact]
    public async Task Queries_DuringAStoreOutage_AreUnavailable()
    {
        _store.Down = true;

        (await new GetPresenceHandler(_store, _clock).HandleAsync([_player], Ct)).Error.ShouldBe(PresenceErrors.Unavailable);
        (await new GetLobbyHandler(_store, new FakeNames([]), _clock).HandleAsync(10, Ct)).Error.ShouldBe(PresenceErrors.Unavailable);
    }

    private sealed class FakePresenceStore : IPresenceStore
    {
        public bool Down { get; set; }

        public List<(IReadOnlyCollection<Guid> Players, DateTimeOffset ExpiresAt)> Touches { get; } = [];

        public List<Guid> Leaves { get; } = [];

        public List<Guid> Online { get; } = [];

        public Task<IReadOnlyList<Guid>> TouchAsync(
            string instanceId, IReadOnlyCollection<Guid> playerIds, DateTimeOffset now, DateTimeOffset expiresAt, CancellationToken cancellationToken)
        {
            ThrowIfDown();
            lock (Touches)
            {
                Touches.Add((playerIds.ToList(), expiresAt));
            }

            return Task.FromResult<IReadOnlyList<Guid>>(playerIds.ToList());
        }

        public Task<bool> LeaveAsync(string instanceId, Guid playerId, DateTimeOffset now, CancellationToken cancellationToken)
        {
            ThrowIfDown();
            lock (Leaves)
            {
                Leaves.Add(playerId);
            }

            return Task.FromResult(true);
        }

        public Task<long> CountOnlineAsync(DateTimeOffset now, CancellationToken cancellationToken)
        {
            ThrowIfDown();
            return Task.FromResult((long)Online.Count);
        }

        public Task<IReadOnlyList<Guid>> GetOnlineAsync(DateTimeOffset now, int limit, CancellationToken cancellationToken)
        {
            ThrowIfDown();
            return Task.FromResult<IReadOnlyList<Guid>>(Online.Take(limit).ToList());
        }

        public Task<IReadOnlySet<Guid>> FilterOnlineAsync(IReadOnlyCollection<Guid> playerIds, DateTimeOffset now, CancellationToken cancellationToken)
        {
            ThrowIfDown();
            return Task.FromResult<IReadOnlySet<Guid>>(playerIds.Where(Online.Contains).ToHashSet());
        }

        public Task<long?> SweepAsync(DateTimeOffset now, TimeSpan interval, CancellationToken cancellationToken) =>
            Task.FromResult<long?>(null);

        private void ThrowIfDown()
        {
            if (Down)
            {
                throw new PresenceStoreUnavailableException("down");
            }
        }
    }

    private sealed class FakeNames(Dictionary<Guid, string> names) : IPlayerRepository
    {
        public Task<IReadOnlyDictionary<Guid, string>> GetDisplayNamesAsync(IReadOnlyCollection<Guid> playerIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<Guid, string>>(names.Where(n => playerIds.Contains(n.Key)).ToDictionary());

        public Task<Player?> GetByIdAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Player?> GetByEmailAsync(Email email, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> EmailExistsAsync(Email email, CancellationToken cancellationToken) => throw new NotSupportedException();

        public void Add(Player player) => throw new NotSupportedException();
    }
}
