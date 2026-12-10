using System.Text.RegularExpressions;
using Liveforge.Domain.Common;

namespace Liveforge.Domain.Leaderboards;

/// <summary>URL-friendly identifier of a leaderboard, e.g. <c>endless-run</c>. Used in routes and Redis keys.</summary>
public sealed partial record LeaderboardKey
{
    public const int MinLength = 3;
    public const int MaxLength = 40;

    private LeaderboardKey(string value) => Value = value;

    public string Value { get; }

    public static Result<LeaderboardKey> Create(string? input)
    {
        if (string.IsNullOrEmpty(input) || input.Length is < MinLength or > MaxLength || !Pattern().IsMatch(input))
        {
            return LeaderboardErrors.InvalidKey;
        }

        return new LeaderboardKey(input);
    }

    public static LeaderboardKey FromTrusted(string value) => new(value);

    public override string ToString() => Value;

    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex Pattern();
}
