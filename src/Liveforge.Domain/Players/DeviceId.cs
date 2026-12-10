using System.Text.RegularExpressions;
using Liveforge.Domain.Common;

namespace Liveforge.Domain.Players;

/// <summary>
/// Identifier the client generates once per install (e.g. Unity's <c>SystemInfo.deviceUniqueIdentifier</c> or a GUID
/// kept in local storage). It identifies a device but is <b>not a secret</b>: see <see cref="DeviceCredential"/>.
/// </summary>
public sealed partial record DeviceId
{
    public const int MinLength = 8;
    public const int MaxLength = 128;

    private DeviceId(string value) => Value = value;

    public string Value { get; }

    public static Result<DeviceId> Create(string? input)
    {
        if (string.IsNullOrEmpty(input) || input.Length is < MinLength or > MaxLength || !Pattern().IsMatch(input))
        {
            return PlayerErrors.InvalidDeviceId;
        }

        return new DeviceId(input);
    }

    public static DeviceId FromTrusted(string value) => new(value);

    public override string ToString() => Value;

    [GeneratedRegex(@"^[A-Za-z0-9_.:\-]+$")]
    private static partial Regex Pattern();
}
