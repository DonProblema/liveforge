using System.ComponentModel.DataAnnotations;
using Liveforge.Domain.Matchmaking;

namespace Liveforge.Application.Matchmaking;

public sealed class MatchmakingOptions : IValidatableObject
{
    public const string SectionName = "Matchmaking";

    /// <summary>How often the queue is paired and finished duels are settled, cluster wide.</summary>
    [Range(typeof(TimeSpan), "00:00:00.100", "00:01:00")]
    public TimeSpan TickInterval { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// How often an instance looks for work when it knows of none: nobody waiting and no duel being played. A player
    /// who starts searching wakes their instance at once, so this only bounds how long a duel left behind by a crashed
    /// instance waits. Longer lets a scale-to-zero database sleep.
    /// </summary>
    [Range(typeof(TimeSpan), "00:00:00.100", "01:00:00")]
    public TimeSpan IdleTickInterval { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long a player stays in the queue without polling their ticket. Short, because a player who left but is still
    /// queued becomes somebody's no-show; long enough to survive a couple of lost polls (clients poll every ~5 s).
    /// </summary>
    [Range(typeof(TimeSpan), "00:00:00.500", "00:05:00")]
    public TimeSpan TicketLease { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>Time to start a duel after being paired, before counting as a no-show.</summary>
    [Range(typeof(TimeSpan), "00:00:01", "00:10:00")]
    public TimeSpan StartWithin { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>The rating gap accepted on arrival.</summary>
    [Range(0, 10_000)]
    public int InitialRatingGap { get; set; } = 50;

    [Range(0, 10_000)]
    public int RatingGapGrowthPerSecond { get; set; } = 10;

    /// <summary>However long they wait, nobody plays someone further away than this (400 is about 10 to 1 odds).</summary>
    [Range(0, 10_000)]
    public int MaxRatingGap { get; set; } = 400;

    public RatingWindow Window => new(InitialRatingGap, RatingGapGrowthPerSecond, MaxRatingGap);

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (IdleTickInterval < TickInterval)
        {
            yield return new ValidationResult(
                "Matchmaking:IdleTickInterval must be at least Matchmaking:TickInterval.", [nameof(IdleTickInterval)]);
        }

        if (MaxRatingGap < InitialRatingGap)
        {
            yield return new ValidationResult(
                "Matchmaking:MaxRatingGap must be at least Matchmaking:InitialRatingGap.", [nameof(MaxRatingGap)]);
        }
    }
}
