using System.Text.RegularExpressions;
using Liveforge.Domain.Common;

namespace Liveforge.Domain.Players;

/// <summary>
/// The name other players see on leaderboards and in lobbies.
/// 3–20 characters: letters (any script), digits, spaces, '_', '-' and '.'.
/// </summary>
public sealed partial record DisplayName
{
    public const int MinLength = 3;
    public const int MaxLength = 20;

    private DisplayName(string value) => Value = value;

    public string Value { get; }

    public static Result<DisplayName> Create(string? input)
    {
        var candidate = input?.Trim();

        if (string.IsNullOrEmpty(candidate)
            || candidate.Length is < MinLength or > MaxLength
            || !AllowedCharacters().IsMatch(candidate))
        {
            return PlayerErrors.InvalidDisplayName;
        }

        return new DisplayName(candidate);
    }

    public static DisplayName FromTrusted(string value) => new(value);

    public override string ToString() => Value;

    // No consecutive spaces, so names like "a    b" can't be used to impersonate others.
    [GeneratedRegex(@"^[\p{L}\p{N}_.\-]+( [\p{L}\p{N}_.\-]+)*$")]
    private static partial Regex AllowedCharacters();
}
