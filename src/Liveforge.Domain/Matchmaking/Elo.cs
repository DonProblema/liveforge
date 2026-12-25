namespace Liveforge.Domain.Matchmaking;

public enum DuelResult
{
    Win,
    Loss,
    Draw,
    /// <summary>Nobody posted a valid score, so there is nothing to rate.</summary>
    NoContest,
}

/// <summary>
/// The Elo system: the rating gap predicts who should win, and a player gains or loses in proportion to how much the
/// result surprised that prediction. Beating someone far below you is worth almost nothing.
/// </summary>
public static class Elo
{
    public const int InitialRating = 1000;
    public const int MinRating = 0;

    /// <summary>A 400 point gap means the stronger player is expected to win about 10 times out of 11.</summary>
    private const double Scale = 400;

    /// <summary>Expected score of a player, between 0 (certain loss) and 1 (certain win); 0.5 for equals.</summary>
    public static double ExpectedScore(int rating, int opponentRating) =>
        1 / (1 + Math.Pow(10, (opponentRating - rating) / Scale));

    /// <param name="kFactor">The most one duel can move a rating.</param>
    public static int Change(int rating, int opponentRating, DuelResult result, int kFactor)
    {
        var actual = result switch
        {
            DuelResult.Win => 1.0,
            DuelResult.Draw => 0.5,
            DuelResult.Loss => 0.0,
            _ => throw new ArgumentOutOfRangeException(nameof(result), result, "Only a decided duel changes ratings."),
        };

        return (int)Math.Round(kFactor * (actual - ExpectedScore(rating, opponentRating)), MidpointRounding.AwayFromZero);
    }
}
