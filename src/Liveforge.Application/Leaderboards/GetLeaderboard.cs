using Liveforge.Application.Abstractions.Leaderboards;
using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Domain.Common;
using Liveforge.Domain.Leaderboards;

namespace Liveforge.Application.Leaderboards;

/// <param name="SeasonNumber">A past season, or <c>null</c> for the current one.</param>
public sealed record GetLeaderboardQuery(string? Key, int Top = LeaderboardQueryLimits.DefaultTop, int? SeasonNumber = null);

/// <param name="Range">How many rows above and below the player to include.</param>
public sealed record GetPlayerStandingQuery(
    string? Key, Guid PlayerId, int Range = LeaderboardQueryLimits.DefaultRange, int? SeasonNumber = null);

public sealed class GetLeaderboardHandler(LeaderboardQueryContext context)
{
    public async Task<Result<LeaderboardPage>> HandleAsync(GetLeaderboardQuery query, CancellationToken cancellationToken)
    {
        if (query.Top is < 1 or > LeaderboardQueryLimits.MaxTop)
        {
            return LeaderboardQueryContext.InvalidTop;
        }

        var target = await context.ResolveAsync(query.Key, query.SeasonNumber, cancellationToken);
        if (!target.IsSuccess)
        {
            return target.Error;
        }

        var (leaderboard, season) = target.Value;
        var entries = await context.Reader.GetRangeAsync(season, leaderboard.SortOrder, 0, query.Top, cancellationToken);
        var rows = await context.ToRowsAsync(entries, cancellationToken);

        return new LeaderboardPage(leaderboard.Key.Value, leaderboard.Name, leaderboard.SortOrder, SeasonView.From(season), rows);
    }
}

public sealed class GetPlayerStandingHandler(LeaderboardQueryContext context)
{
    public async Task<Result<PlayerStanding>> HandleAsync(GetPlayerStandingQuery query, CancellationToken cancellationToken)
    {
        if (query.Range is < 0 or > LeaderboardQueryLimits.MaxRange)
        {
            return LeaderboardQueryContext.InvalidRange;
        }

        var target = await context.ResolveAsync(query.Key, query.SeasonNumber, cancellationToken);
        if (!target.IsSuccess)
        {
            return target.Error;
        }

        var (leaderboard, season) = target.Value;
        var me = await context.Reader.GetEntryAsync(season, leaderboard.SortOrder, query.PlayerId, cancellationToken);
        if (me is null)
        {
            return LeaderboardErrors.PlayerNotRanked;
        }

        var offset = Math.Max(0, me.Rank - 1 - query.Range);
        var count = me.Rank - offset + query.Range;
        var neighbours = await context.Reader.GetRangeAsync(season, leaderboard.SortOrder, offset, count, cancellationToken);
        var rows = await context.ToRowsAsync(neighbours, cancellationToken);
        var myRow = rows.FirstOrDefault(r => r.PlayerId == query.PlayerId)
                    ?? (await context.ToRowsAsync([me], cancellationToken))[0];

        return new PlayerStanding(leaderboard.Key.Value, SeasonView.From(season), myRow, rows);
    }
}

/// <summary>Shared plumbing for leaderboard queries: resolving the season and attaching display names.</summary>
public sealed class LeaderboardQueryContext(
    ILeaderboardRepository leaderboards,
    ISeasonRepository seasons,
    IPlayerRepository players,
    RankingReader reader,
    TimeProvider timeProvider)
{
    public static readonly Error InvalidTop =
        Error.Validation("leaderboards.invalid_top", $"'top' must be between 1 and {LeaderboardQueryLimits.MaxTop}.");

    public static readonly Error InvalidRange =
        Error.Validation("leaderboards.invalid_range", $"'range' must be between 0 and {LeaderboardQueryLimits.MaxRange}.");

    public RankingReader Reader => reader;

    public async Task<Result<(Leaderboard Leaderboard, Season Season)>> ResolveAsync(
        string? rawKey, int? seasonNumber, CancellationToken cancellationToken)
    {
        var key = LeaderboardKey.Create(rawKey);
        if (!key.IsSuccess)
        {
            return key.Error;
        }

        var leaderboard = await leaderboards.GetByKeyAsync(key.Value, cancellationToken);
        if (leaderboard is null)
        {
            return LeaderboardErrors.NotFound;
        }

        if (seasonNumber is { } number)
        {
            var past = await seasons.GetByNumberAsync(leaderboard.Id, number, cancellationToken);
            return past is null ? LeaderboardErrors.SeasonNotFound : (leaderboard, past);
        }

        var now = timeProvider.GetUtcNow();
        var current = await seasons.GetOrOpenAsync(leaderboard, leaderboard.SeasonWindowAt(now), now, cancellationToken);
        return (leaderboard, current);
    }

    public async Task<IReadOnlyList<LeaderboardRow>> ToRowsAsync(IReadOnlyList<RankedEntry> entries, CancellationToken cancellationToken)
    {
        if (entries.Count == 0)
        {
            return [];
        }

        var names = await players.GetDisplayNamesAsync(entries.Select(e => e.PlayerId).ToList(), cancellationToken);
        return entries
            .Select(e => new LeaderboardRow(e.Rank, e.PlayerId, names.GetValueOrDefault(e.PlayerId, "Unknown player"), e.Score))
            .ToList();
    }
}
