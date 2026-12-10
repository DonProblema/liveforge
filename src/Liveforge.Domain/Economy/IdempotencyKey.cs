using Liveforge.Domain.Common;

namespace Liveforge.Domain.Economy;

/// <summary>
/// Client-generated key that identifies one purchase intent. Retrying with the same key never charges twice.
/// Keys are scoped per player.
/// </summary>
public sealed record IdempotencyKey
{
    public const int MinLength = 8;
    public const int MaxLength = 64;

    private IdempotencyKey(string value) => Value = value;

    public string Value { get; }

    public static Result<IdempotencyKey> Create(string? value)
    {
        if (value is null || value.Length is < MinLength or > MaxLength || !value.All(c => c is > ' ' and <= '~'))
        {
            return EconomyErrors.InvalidIdempotencyKey;
        }

        return new IdempotencyKey(value);
    }

    public static IdempotencyKey FromTrusted(string value) => new(value);

    public override string ToString() => Value;
}
