using Liveforge.Application.Abstractions.Leaderboards;
using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Application.Abstractions.Realtime;
using Liveforge.Application.Leaderboards;
using Liveforge.Domain.Leaderboards;
using Liveforge.Domain.Players;
using Liveforge.UnitTests.Accounts;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Liveforge.UnitTests.Leaderboards;

internal sealed class LeaderboardsTestContext
{
    public LeaderboardsTestContext()
    {
        Rankings = new FakeRankingStore(Entries);
        Reader = new RankingReader(Rankings, Entries, NullLogger<RankingReader>.Instance);
        Query = new LeaderboardQueryContext(Leaderboards, Seasons, Players, Reader, Clock);
    }

    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));

    public InMemoryLeaderboards Leaderboards { get; } = new();

    public InMemorySeasons Seasons { get; } = new();

    public InMemoryScoreEntries Entries { get; } = new();

    public FakeRankingStore Rankings { get; }

    public RecordingLeaderboardEvents Events { get; } = new();

    public InMemoryPlayers Players { get; } = new();

    public RankingReader Reader { get; }

    public LeaderboardQueryContext Query { get; }

    public RecordScoreHandler RecordScore() =>
        new(Leaderboards, Seasons, Entries, Rankings, Events, Clock, NullLogger<RecordScoreHandler>.Instance);

    public GetLeaderboardHandler GetLeaderboard() => new(Query);

    public GetPlayerStandingHandler GetStanding() => new(Query);

    public CloseEndedSeasonsHandler CloseEndedSeasons() =>
        new(Seasons, Leaderboards, Entries, Rankings, Clock, NullLogger<CloseEndedSeasonsHandler>.Instance);

    public Leaderboard AddLeaderboard(string key = "endless-run", SortOrder order = SortOrder.HigherIsBetter, ScoreRules? rules = null)
    {
        var leaderboard = Leaderboard.Create(LeaderboardKey.Create(key).Value, key, order, ResetSchedule.Weekly, Clock.GetUtcNow(), rules).Value;
        Leaderboards.Add(leaderboard);
        return leaderboard;
    }

    public Guid AddPlayer(string name)
    {
        var player = Player.CreateGuest(DisplayName.Create(name).Value, Clock.GetUtcNow());
        Players.Add(player);
        return player.Id;
    }

    public async Task RecordAsync(Guid playerId, long score, string key = "endless-run")
    {
        var result = await RecordScore().HandleAsync(new RecordScoreCommand(key, playerId, score, Clock.GetUtcNow()), CancellationToken.None);
        result.IsSuccess.ShouldBeTrue();
    }
}

internal sealed class InMemoryLeaderboards : ILeaderboardRepository
{
    private readonly List<Leaderboard> _items = [];

    public Task<Leaderboard?> GetByKeyAsync(LeaderboardKey key, CancellationToken cancellationToken) =>
        Task.FromResult(_items.SingleOrDefault(l => l.Key == key));

    public Task<Leaderboard?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(_items.SingleOrDefault(l => l.Id == id));

    public Task<IReadOnlyList<Leaderboard>> GetAllAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Leaderboard>>(_items);

    public void Add(Leaderboard leaderboard) => _items.Add(leaderboard);
}

internal sealed class InMemorySeasons : ISeasonRepository
{
    public List<Season> Items { get; } = [];

    public Task<Season> GetOrOpenAsync(Leaderboard leaderboard, SeasonWindow window, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var season = Items.SingleOrDefault(s => s.LeaderboardId == leaderboard.Id && s.StartsAt == window.StartsAt);
        if (season is null)
        {
            season = Season.Open(leaderboard, Items.Count(s => s.LeaderboardId == leaderboard.Id) + 1, window, now);
            Items.Add(season);
        }

        return Task.FromResult(season);
    }

    public Task<Season?> GetByNumberAsync(Guid leaderboardId, int number, CancellationToken cancellationToken) =>
        Task.FromResult(Items.SingleOrDefault(s => s.LeaderboardId == leaderboardId && s.Number == number));

    public Task<IReadOnlyList<Season>> GetEndedActiveAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Season>>(Items.Where(s => !s.IsClosed && s.HasEnded(now)).ToList());
}

/// <summary>Reference implementation of the ranking rules: best score per player, ties to the earliest.</summary>
internal sealed class InMemoryScoreEntries : IScoreEntryStore
{
    private readonly Dictionary<(Guid Season, Guid Player), (long Score, DateTimeOffset At)> _best = [];

    public HashSet<Guid> ClosedSeasons { get; } = [];

    public int Reads { get; private set; }

    public Task<ScoreWrite> SubmitBestAsync(Season season, SortOrder sortOrder, Guid playerId, long score, DateTimeOffset achievedAt, CancellationToken cancellationToken)
    {
        if (ClosedSeasons.Contains(season.Id))
        {
            return Task.FromResult(ScoreWrite.SeasonClosed);
        }

        var key = (season.Id, playerId);
        var better = !_best.TryGetValue(key, out var current)
            || (sortOrder == SortOrder.HigherIsBetter ? score > current.Score : score < current.Score);
        if (better)
        {
            _best[key] = (score, achievedAt);
        }

        return Task.FromResult(better ? ScoreWrite.Improved : ScoreWrite.NotImproved);
    }

    public Task<IReadOnlyList<RankedEntry>> GetRangeAsync(Season season, SortOrder sortOrder, int offset, int count, CancellationToken cancellationToken)
    {
        Reads++;
        return Task.FromResult<IReadOnlyList<RankedEntry>>(Ranked(season, sortOrder).Skip(offset).Take(count).ToList());
    }

    public Task<RankedEntry?> GetEntryAsync(Season season, SortOrder sortOrder, Guid playerId, CancellationToken cancellationToken)
    {
        Reads++;
        return Task.FromResult(Ranked(season, sortOrder).SingleOrDefault(e => e.PlayerId == playerId));
    }

    public Task<bool> CloseSeasonAsync(Season season, SortOrder sortOrder, DateTimeOffset now, CancellationToken cancellationToken) =>
        Task.FromResult(ClosedSeasons.Add(season.Id));

    public IEnumerable<RankedEntry> Ranked(Season season, SortOrder sortOrder)
    {
        var rows = _best.Where(kv => kv.Key.Season == season.Id);
        var ordered = sortOrder == SortOrder.HigherIsBetter
            ? rows.OrderByDescending(kv => kv.Value.Score)
            : rows.OrderBy(kv => kv.Value.Score);

        return ordered.ThenBy(kv => kv.Value.At)
            .Select((kv, index) => new RankedEntry(index + 1, kv.Key.Player, kv.Value.Score));
    }
}

/// <summary>Serves from the reference ranking, or throws as if Redis were down.</summary>
internal sealed class FakeRankingStore(InMemoryScoreEntries source) : IRankingStore
{
    public bool IsDown { get; set; }

    public int Records { get; private set; }

    public List<Guid> RetiredSeasons { get; } = [];

    /// <summary>What the next <see cref="RecordAsync"/> reports; ranks are the real store's job (integration tests).</summary>
    public RankChange? NextChange { get; set; }

    public Task<RankChange?> RecordAsync(
        Season season, SortOrder sortOrder, Guid playerId, long score, DateTimeOffset achievedAt, int maxOvertaken, CancellationToken cancellationToken)
    {
        ThrowIfDown();
        Records++;
        return Task.FromResult(NextChange);
    }

    public Task<IReadOnlyList<RankedEntry>> GetRangeAsync(Season season, SortOrder sortOrder, int offset, int count, CancellationToken cancellationToken)
    {
        ThrowIfDown();
        return Task.FromResult<IReadOnlyList<RankedEntry>>(source.Ranked(season, sortOrder).Skip(offset).Take(count).ToList());
    }

    public Task<RankedEntry?> GetEntryAsync(Season season, SortOrder sortOrder, Guid playerId, CancellationToken cancellationToken)
    {
        ThrowIfDown();
        return Task.FromResult(source.Ranked(season, sortOrder).SingleOrDefault(e => e.PlayerId == playerId));
    }

    public Task RetireAsync(Season season, TimeSpan retainFor, CancellationToken cancellationToken)
    {
        ThrowIfDown();
        RetiredSeasons.Add(season.Id);
        return Task.CompletedTask;
    }

    private void ThrowIfDown()
    {
        if (IsDown)
        {
            throw new RankingStoreUnavailableException("Redis is down (simulated).");
        }
    }
}

internal sealed class RecordingLeaderboardEvents : ILeaderboardEvents
{
    public List<PersonalBestRecorded> Published { get; } = [];

    public void PersonalBestRecorded(PersonalBestRecorded recorded) => Published.Add(recorded);
}
