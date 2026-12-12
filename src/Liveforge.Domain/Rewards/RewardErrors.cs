using Liveforge.Domain.Common;

namespace Liveforge.Domain.Rewards;

public static class RewardErrors
{
    public static readonly Error NotFound =
        Error.NotFound("rewards.not_found", "The reward does not exist.");

    public static readonly Error AlreadyClaimed =
        Error.Conflict("rewards.already_claimed", "The reward was already claimed.");

    public static readonly Error AlreadyClaimedToday =
        Error.Conflict("rewards.daily_already_claimed", "Today's daily reward was already claimed.");

    public static readonly Error WrongWallet =
        Error.Validation("rewards.wrong_wallet", "The reward must be credited to its owner's wallet in its currency.");

    public static readonly Error ConcurrentUpdate =
        Error.Conflict("rewards.concurrent_update", "The reward kept changing while it was claimed. Retry; it will not pay twice.");
}
