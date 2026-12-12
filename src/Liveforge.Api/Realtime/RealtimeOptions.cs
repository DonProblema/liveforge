using System.ComponentModel.DataAnnotations;

namespace Liveforge.Api.Realtime;

internal sealed class RealtimeOptions
{
    public const string SectionName = "Realtime";

    /// <summary>
    /// The top of a leaderboard is pushed at most this often. Under load the top can change many times a second;
    /// clients need the latest state, not every intermediate one.
    /// </summary>
    [Range(typeof(TimeSpan), "00:00:00.050", "00:01:00")]
    public TimeSpan TopChangesInterval { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Events waiting to be turned into notifications before new ones are dropped.</summary>
    [Range(100, 1_000_000)]
    public int QueueCapacity { get; set; } = 10_000;
}
