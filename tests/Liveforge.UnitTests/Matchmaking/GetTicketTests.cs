using Liveforge.Application.Abstractions.Matchmaking;
using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Application.Matchmaking;
using Liveforge.Domain.Leaderboards;
using Liveforge.Domain.Matches;
using Liveforge.Domain.Matchmaking;
using Liveforge.Domain.Players;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Liveforge.UnitTests.Matchmaking;

/// <summary>
/// A player polls while their duel is being saved. The claim (Redis) comes before the duel (Postgres), so a poll can
/// land in between, or have the duel appear halfway through. It must never answer "you are not searching".
/// </summary>
public sealed class GetTicketTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero));
    private readonly Leaderboard _leaderboard;
    private readonly Duel _duel;
    private readonly Guid _player = Guid.CreateVersion7();

    public GetTicketTests()
    {
        var now = _clock.GetUtcNow();
        _leaderboard = Leaderboard.Create(LeaderboardKey.Create("duel-test").Value, "Duel test", SortOrder.HigherIsBetter, ResetSchedule.Weekly, now).Value;
        _duel = Duel.Create(
            Guid.NewGuid(),
            _leaderboard.Id,
            new WaitingPlayer(Guid.NewGuid(), _player, 1000, now),
            new WaitingPlayer(Guid.NewGuid(), Guid.CreateVersion7(), 1000, now),
            now,
            TimeSpan.FromSeconds(60));
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(0, TicketStatus.Matched)] // Saved before the poll.
    [InlineData(1, TicketStatus.Searching)] // Saved after its first query...
    [InlineData(2, TicketStatus.Searching)] // ...or later: the next poll finds it.
    public async Task PollingWhileTheDuelIsBeingSaved_NeverSaysNotQueued(int queriesBeforeItIsSaved, TicketStatus expected)
    {
        var handler = new GetTicketHandler(
            new ClaimedTicketStore(new QueueTicket(Guid.NewGuid(), _player, _leaderboard.Id, 1000, _clock.GetUtcNow(), _duel.Id)),
            new SingleLeaderboard(_leaderboard),
            new DuelSavedAfter(_duel, queriesBeforeItIsSaved),
            new DuelViewFactory(new NoNames(), new SingleLeaderboard(_leaderboard)),
            _clock,
            Options.Create(new MatchmakingOptions()));

        var ticket = await handler.HandleAsync(_player, Ct);

        ticket.IsSuccess.ShouldBeTrue(ticket.Error?.Code);
        ticket.Value.Status.ShouldBe(expected);
    }

    private sealed class DuelSavedAfter(Duel duel, int queries) : IDuelRepository
    {
        private int _queries;

        private Duel? Next() => _queries++ >= queries ? duel : null;

        public Task<Duel?> GetAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(Next());

        public Task<Duel?> GetAwaitingStartAsync(Guid playerId, DateTimeOffset now, CancellationToken cancellationToken) => Task.FromResult(Next());

        public Task<IReadOnlyList<Guid>> GetSettleableAsync(DateTimeOffset now, int limit, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> AnyOpenAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<MatchSession>> GetMatchesAsync(Duel duel, CancellationToken cancellationToken) => throw new NotSupportedException();

        public void Add(Duel duel) => throw new NotSupportedException();
    }

    private sealed class ClaimedTicketStore(QueueTicket ticket) : IMatchmakingStore
    {
        public Task<QueueTicket?> RenewAsync(Guid playerId, TimeSpan lease, CancellationToken cancellationToken) => Task.FromResult<QueueTicket?>(ticket);

        public Task<QueueTicket> EnqueueAsync(QueueTicket ticket, TimeSpan lease, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<CancelOutcome> CancelAsync(Guid playerId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> TryBeginTickAsync(TimeSpan interval, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<Guid>> GetModesAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<WaitingPlayer>> GetWaitingAsync(Guid leaderboardId, int limit, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> TryClaimAsync(Guid leaderboardId, Pair pair, Guid duelId, TimeSpan holdFor, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task ConfirmAsync(Pair pair, Guid duelId, TimeSpan keepFor, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task ReturnAsync(Guid leaderboardId, Pair pair, Guid duelId, TimeSpan lease, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task ForgetDuelAsync(Guid playerId, Guid duelId, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class SingleLeaderboard(Leaderboard leaderboard) : ILeaderboardRepository
    {
        public Task<Leaderboard?> GetByIdAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult<Leaderboard?>(leaderboard);

        public Task<Leaderboard?> GetByKeyAsync(LeaderboardKey key, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<Leaderboard>> GetAllAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public void Add(Leaderboard leaderboard) => throw new NotSupportedException();
    }

    private sealed class NoNames : IPlayerRepository
    {
        public Task<IReadOnlyDictionary<Guid, string>> GetDisplayNamesAsync(IReadOnlyCollection<Guid> playerIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<Guid, string>>(new Dictionary<Guid, string>());

        public Task<Player?> GetByIdAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Player?> GetByEmailAsync(Email email, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> EmailExistsAsync(Email email, CancellationToken cancellationToken) => throw new NotSupportedException();

        public void Add(Player player) => throw new NotSupportedException();
    }
}
