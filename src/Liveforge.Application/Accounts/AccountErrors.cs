using Liveforge.Domain.Common;

namespace Liveforge.Application.Accounts;

public static class AccountErrors
{
    public const int MinPasswordLength = 8;
    public const int MaxPasswordLength = 128;

    public static readonly Error EmailTaken =
        Error.Conflict("accounts.email_taken", "An account with this email already exists.");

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
