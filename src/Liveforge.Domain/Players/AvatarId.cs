using System.Text.RegularExpressions;
using Liveforge.Domain.Common;

namespace Liveforge.Domain.Players;

/// <summary>
/// Identifier of one of the game's built-in avatars (e.g. <c>knight_02</c>).
/// Avatars are references to client assets, never user-supplied URLs, so there is no
/// user-generated image content to moderate and no URL to abuse.
/// </summary>
public sealed partial record AvatarId
{
    public const int MaxLength = 32;

    public static readonly AvatarId Default = new("default");

    private AvatarId(string value) => Value = value;

    public string Value { get; }

    public static Result<AvatarId> Create(string? input)
    {
        if (string.IsNullOrEmpty(input) || input.Length > MaxLength || !Pattern().IsMatch(input))
        {
            return PlayerErrors.InvalidAvatar;
        }

        return new AvatarId(input);
    }

    public static AvatarId FromTrusted(string value) => new(value);

    public override string ToString() => Value;

    [GeneratedRegex("^[a-z0-9_]+$")]
    private static partial Regex Pattern();
}
