using System.Text.Json.Serialization;
using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Domain.Matchmaking;

namespace Liveforge.Application.Matchmaking;

public enum TicketStatus
{
    Searching,
    Matched,
}

/// <param name="Search">The search in progress, while <c>Searching</c>.</param>
/// <param name="Duel">The duel to start, once <c>Matched</c>.</param>
public sealed record TicketView(
    [property: JsonConverter(typeof(JsonStringEnumConverter<TicketStatus>))] TicketStatus Status, SearchView? Search, DuelView? Duel);

/// <param name="RatingGap">How far from <paramref name="Rating"/> an opponent is accepted right now; grows with the wait.</param>
/// <param name="ExpiresAt">The search is dropped then, unless the client polls the ticket (or joins again) before.</param>
public sealed record SearchView(string Leaderboard, int Rating, int RatingGap, DateTimeOffset QueuedAt, DateTimeOffset ExpiresAt);

/// <param name="StartBy">Whoever has not started by then forfeits.</param>
public sealed record DuelView(
    Guid DuelId,
    string Leaderboard,
    [property: JsonConverter(typeof(JsonStringEnumConverter<DuelStatus>))] DuelStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset StartBy,
    DuelSideView You,
    DuelSideView Opponent);

/// <param name="Rating">When paired.</param>
/// <param name="HasForfeited">They gave up: any accepted score beats them.</param>
/// <param name="Score">Only once settled: neither player gets to see the score to beat while they can still play.</param>
public sealed record DuelSideView(
    Guid PlayerId,
    string DisplayName,
    int Rating,
    bool HasStarted,
    bool HasForfeited,
    long? Score,
    [property: JsonConverter(typeof(JsonStringEnumConverter<DuelResult>))] DuelResult? Result,
    int? RatingChange);

/// <param name="IsProvisional">Few duels so far: the rating still moves fast.</param>
public sealed record RatingView(string Leaderboard, int Rating, bool IsProvisional, int Wins, int Losses, int Draws);

public sealed class DuelViewFactory(IPlayerRepository players, ILeaderboardRepository leaderboards)
{
    /// <summary>The duel as <paramref name="playerId"/> sees it.</summary>
    public async Task<DuelView> CreateAsync(Duel duel, Guid playerId, CancellationToken cancellationToken) =>
        (await CreateForBothAsync(duel, cancellationToken))[playerId];

    public async Task<IReadOnlyDictionary<Guid, DuelView>> CreateForBothAsync(Duel duel, CancellationToken cancellationToken)
    {
        var leaderboard = await leaderboards.GetByIdAsync(duel.LeaderboardId, cancellationToken)
            ?? throw new InvalidOperationException($"Duel {duel.Id} references a missing leaderboard.");
        var names = await players.GetDisplayNamesAsync([.. duel.Players.Select(p => p.PlayerId)], cancellationToken);

        return duel.Players.ToDictionary(p => p.PlayerId, p => new DuelView(
            duel.Id, leaderboard.Key.Value, duel.Status, duel.CreatedAt, duel.StartBy, Side(p), Side(duel.OpponentOf(p.PlayerId))));

        DuelSideView Side(DuelPlayer p) => new(
            p.PlayerId, names.GetValueOrDefault(p.PlayerId, ""), p.Rating, p.MatchId is not null, p.HasForfeited, p.Score, p.Result, p.RatingChange);
    }
}
