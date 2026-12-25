using Liveforge.Domain.Common;

namespace Liveforge.Application.Accounts;

public static class AccountErrors
{
    public const int MinPasswordLength = 8;
    public const int MaxPasswordLength = 128;

    public static readonly Error EmailTaken =
        Error.Conflict("accounts.email_taken", "An account with this email already exists.");

    /// <summary>Unknown device with a secret, known device without one, or a wrong secret: one error for all.</summary>
    public static readonly Error InvalidDeviceCredentials =
        Error.Unauthorized("accounts.invalid_device_credentials", "The device credentials are not valid.");

    /// <summary>Two first sign-ins raced for the same device id; only one of them gets the device secret.</summary>
    public static readonly Error DeviceAlreadyRegistered =
        Error.Conflict("accounts.device_already_registered", "This device is already registered to a guest account.");

    /// <summary>The environment runs with <c>Accounts:GuestsOnly</c>.</summary>
    public static readonly Error GuestsOnly =
        Error.Forbidden("accounts.guests_only", "This server only accepts guests, with the name it gives them.");

    // Length-based policy (NIST SP 800-63B): long passphrases beat composition rules like "one symbol".
    public static readonly Error InvalidPassword =
        Error.Validation(
            "accounts.invalid_password",
            $"Passwords must be between {MinPasswordLength} and {MaxPasswordLength} characters.");

    public static Result ValidatePassword(string? password) =>
        password is { Length: >= MinPasswordLength and <= MaxPasswordLength }
            ? Result.Success()
            : InvalidPassword;
}
