using Liveforge.Domain.Common;

namespace Liveforge.Domain.Players;

public static class PlayerErrors
{
    public static readonly Error InvalidEmail =
        Error.Validation("players.invalid_email", "The email address is not valid.");

    public static readonly Error InvalidDisplayName =
        Error.Validation(
            "players.invalid_display_name",
            $"Display names must be {DisplayName.MinLength}-{DisplayName.MaxLength} characters: letters, digits, single spaces, '_', '-' or '.'.");

    public static readonly Error InvalidAvatar =
        Error.Validation("players.invalid_avatar", "The avatar id is not valid.");

    public static readonly Error InvalidDeviceId =
        Error.Validation(
            "players.invalid_device_id",
            $"Device ids must be {DeviceId.MinLength}-{DeviceId.MaxLength} characters: letters, digits, '_', '.', ':' or '-'.");

    public static readonly Error AlreadyLinked =
        Error.Conflict("players.already_linked", "This account already has an email and password.");

    public static readonly Error NotFound =
        Error.NotFound("players.not_found", "The player does not exist.");
}
