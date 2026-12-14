using System.ComponentModel.DataAnnotations;

namespace Liveforge.Application.Presence;

public sealed class PresenceOptions : IValidatableObject
{
    public const string SectionName = "Presence";

    /// <summary>How often each instance renews the players it holds.</summary>
    [Range(typeof(TimeSpan), "00:00:00.100", "00:05:00")]
    public TimeSpan HeartbeatInterval { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>
    /// How long a renewal lasts. If an instance dies, its players look online for at most this long. Must cover a few
    /// heartbeats, so one slow renewal does not flicker anyone offline.
    /// </summary>
    [Range(typeof(TimeSpan), "00:00:00.300", "00:15:00")]
    public TimeSpan Ttl { get; set; } = TimeSpan.FromSeconds(45);

    /// <summary>Online-count updates are pushed at most this often, cluster wide.</summary>
    [Range(typeof(TimeSpan), "00:00:00.100", "00:01:00")]
    public TimeSpan BroadcastInterval { get; set; } = TimeSpan.FromSeconds(2);

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Ttl < HeartbeatInterval * 2)
        {
            yield return new ValidationResult("Presence:Ttl must be at least twice Presence:HeartbeatInterval.", [nameof(Ttl)]);
        }
    }
}
