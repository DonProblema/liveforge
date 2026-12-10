using Liveforge.Domain.Common;

namespace Liveforge.Domain.Economy;

public static class EconomyErrors
{
    public static readonly Error InvalidIdempotencyKey =
        Error.Validation(
            "economy.invalid_idempotency_key",
            $"An Idempotency-Key header of {IdempotencyKey.MinLength}-{IdempotencyKey.MaxLength} visible ASCII characters is required (a UUID works).");

    public static readonly Error IdempotencyKeyReused =
        Error.Unprocessable("economy.idempotency_key_reused", "This Idempotency-Key was already used for a different purchase.");

    public static readonly Error OfferNotFound =
        Error.NotFound("economy.offer_not_found", "The store offer does not exist or is no longer available.");

    public static readonly Error InsufficientFunds =
        Error.Conflict("economy.insufficient_funds", "Not enough currency for this purchase.");

    public static readonly Error ItemLimitReached =
        Error.Conflict("economy.item_limit_reached", "The player already owns the maximum quantity of this item.");

    public static readonly Error InvalidAmount =
        Error.Validation("economy.invalid_amount", "Amounts must be positive.");

    public static readonly Error ConcurrentUpdate =
        Error.Conflict(
            "economy.concurrent_update",
            "The wallet kept changing during the purchase. Retry with the same Idempotency-Key; it will not charge twice.");
}
