using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Domain.Common;
using Liveforge.Domain.Rewards;

namespace Liveforge.Application.Rewards;

public sealed class ListPendingRewardsHandler(IRewardRepository rewards)
{
    public const int MaxRewards = 100;

    public async Task<IReadOnlyList<RewardView>> HandleAsync(Guid playerId, CancellationToken cancellationToken) =>
        (await rewards.GetPendingAsync(playerId, MaxRewards, cancellationToken)).Select(RewardView.From).ToList();
}

/// <summary>
/// Pays a reward from the inbox (e.g. a season prize) into the wallet. Claiming twice pays once: the second call
/// returns the first payout. Of two concurrent claims, the loser fails optimistic concurrency, re-reads and replays.
/// </summary>
public sealed class ClaimRewardHandler(
    IRewardRepository rewards,
    IWalletRepository wallets,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
{
    public const int MaxAttempts = 3;

    public async Task<Result<RewardClaim>> HandleAsync(Guid playerId, Guid rewardId, CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            // Another player's reward reads as missing: its existence is not revealed.
            var reward = await rewards.GetAsync(playerId, rewardId, cancellationToken);
            if (reward is null)
            {
                return RewardErrors.NotFound;
            }

            if (reward.IsClaimed)
            {
                RewardMetrics.Claim(reward.Kind, "replayed");
                return RewardClaim.From(reward, claimedNow: false);
            }

            try
            {
                var now = RewardClock.Now(timeProvider);
                var wallet = await wallets.GetOrOpenAsync(playerId, reward.Currency, cancellationToken);
                var credit = reward.Claim(wallet, now);
                if (!credit.IsSuccess)
                {
                    RewardMetrics.Claim(reward.Kind, credit.Error.Code);
                    return credit.Error;
                }

                wallets.AddLedgerEntry(credit.Value);
                await unitOfWork.SaveChangesAsync(cancellationToken);

                RewardMetrics.Claim(reward.Kind, "claimed");
                RewardMetrics.Granted(reward.Kind, reward.Amount);
                return RewardClaim.From(reward, claimedNow: true);
            }
            catch (ConcurrencyConflictException)
            {
                RewardMetrics.Conflict();
            }

            unitOfWork.DiscardChanges();
        }

        return RewardErrors.ConcurrentUpdate;
    }
}
