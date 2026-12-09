using System.Net.Mail;
using Liveforge.Domain.Common;

namespace Liveforge.Domain.Players;

/// <summary>A syntactically valid email address, normalised to lower case so uniqueness is case-insensitive.</summary>
public sealed record Email
{
    public const int MaxLength = 254;

    private Email(string value) => Value = value;

    public string Value { get; }

    public static Result<Email> Create(string? input)
    {
        var candidate = input?.Trim();

        if (string.IsNullOrEmpty(candidate) || candidate.Length > MaxLength
            || !MailAddress.TryCreate(candidate, out var parsed)
            || !string.Equals(parsed.Address, candidate, StringComparison.Ordinal)
            || !parsed.Host.Contains('.', StringComparison.Ordinal))
        {
            return PlayerErrors.InvalidEmail;
        }

        return new Email(candidate.ToLowerInvariant());
    }

    /// <summary>Rehydrates a value that was validated before being persisted.</summary>
    public static Email FromTrusted(string value) => new(value);

    public override string ToString() => Value;
}
