using System.ComponentModel.DataAnnotations;

namespace Liveforge.Application.Accounts;

public sealed class SessionOptions
{
    public const string SectionName = "Auth:Sessions";

    /// <summary>How long a refresh token stays valid if unused. Each refresh issues a new one, so active players stay signed in.</summary>
    [Range(typeof(TimeSpan), "00:05:00", "365.00:00:00")]
    public TimeSpan RefreshTokenLifetime { get; set; } = TimeSpan.FromDays(30);
}
