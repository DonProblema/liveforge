namespace Liveforge.Domain.Matchmaking;

/// <summary>A player's level in one game mode. Being good at one mode says little about another, so each has its own.</summary>
public sealed class PlayerRating
{
    /// <summary>Until this many duels, a rating is a guess and moves twice as fast, so new players find their level soon.</summary>
    public const int ProvisionalDuels = 10;

    public const int ProvisionalKFactor = 40;
    public const int KFactor = 20;

    private PlayerRating(Guid playerId, Guid leaderboardId)
    {
        PlayerId = playerId;
        LeaderboardId = leaderboardId;
        Rating = Elo.InitialRating;
    }

    // Required by EF Core for materialisation.
    private PlayerRating()
    {
    }

    public Guid PlayerId { get; private set; }

    public Guid LeaderboardId { get; private set; }

    public int Rating { get; private set; }

    public int Wins { get; private set; }

    public int Losses { get; private set; }

    public int Draws { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public int Duels => Wins + Losses + Draws;

    public bool IsProvisional => Duels < ProvisionalDuels;

    public static PlayerRating Start(Guid playerId, Guid leaderboardId) => new(playerId, leaderboardId);

    /// <summary>
    /// Applies a decided duel. The expectation comes from both ratings when they were paired (what the match was
    /// judged fair on); the change lands on the current rating, which other duels may have moved since.
    /// </summary>
    /// <returns>How much the rating moved.</returns>
    public int Record(DuelResult result, int ratingWhenPaired, int opponentRatingWhenPaired, DateTimeOffset now)
    {
        var change = Elo.Change(ratingWhenPaired, opponentRatingWhenPaired, result, IsProvisional ? ProvisionalKFactor : KFactor);
        var updated = Math.Max(Elo.MinRating, Rating + change);
        change = updated - Rating;
        Rating = updated;
        UpdatedAt = now;

        switch (result)
        {
            case DuelResult.Win:
                Wins++;
                break;
            case DuelResult.Loss:
                Losses++;
                break;
            default:
                Draws++;
                break;
        }

        return change;
    }
}
