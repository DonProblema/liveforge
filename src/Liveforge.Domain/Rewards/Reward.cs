using Liveforge.Domain.Common;
using Liveforge.Domain.Economy;

namespace Liveforge.Domain.Rewards;

public enum RewardKind
{
    DailyLogin,
    SeasonPrize,
}

/// <summary>
/// Currency owed to a player: an item in their reward inbox until claimed, then a record of the payout.
/// <para>
/// (player, <see cref="SourceKey"/>) is unique: one daily reward per day, one prize per season. Granting the same
/// reward twice, by a retry, a crash and rerun or two instances at once, creates it once. Claiming credits the wallet
/// and writes a ledger entry that references the reward, so every payout is traceable to its cause.
/// </para>
/// </summary>
public sealed class Reward
{
    public const int MaxSourceKeyLength = 64;
    public const int MaxDescriptionLength = 160;

    private Reward(
        Guid id, Guid playerId, RewardKind kind, string sourceKey, Currency currency, long amount, string description, DateTimeOffset now)
    {
        Id = id;
        PlayerId = playerId;
        Kind = kind;
        SourceKey = sourceKey;
        Currency = currency;
        Amount = amount;
        Description = description;
        CreatedAt = now;
    }

    // Required by EF Core for materialisation.
    private Reward()
    {
        SourceKey = null!;
        Description = null!;
    }

    public Guid Id { get; private set; }

    public Guid PlayerId { get; private set; }

    public RewardKind Kind { get; private set; }

    /// <summary>What the reward is for, e.g. <c>daily:2026-12-12</c> or <c>season:{season id}</c>. Unique per player.</summary>
    public string SourceKey { get; private set; }

    public Currency Currency { get; private set; }

    public long Amount { get; private set; }

    public string Description { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? ClaimedAt { get; private set; }

    /// <summary>The wallet balance right after this reward was paid, kept so a repeated claim gets the same answer.</summary>
    public long? BalanceAfter { get; private set; }

    public bool IsClaimed => ClaimedAt is not null;

    public static string DailySourceKey(DateOnly day) => $"daily:{day:yyyy-MM-dd}";

    public static string SeasonSourceKey(Guid seasonId) => $"season:{seasonId:N}";

    public static Result<Reward> Create(
        Guid playerId, RewardKind kind, string sourceKey, Price prize, string description, DateTimeOffset now)
    {
        if (prize.Amount <= 0)
        {
            return EconomyErrors.InvalidAmount;
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(sourceKey);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(sourceKey.Length, MaxSourceKeyLength, nameof(sourceKey));
        ArgumentException.ThrowIfNullOrWhiteSpace(description);

        var text = description.Length > MaxDescriptionLength ? description[..MaxDescriptionLength] : description;
        return new Reward(Guid.CreateVersion7(now), playerId, kind, sourceKey, prize.Currency, prize.Amount, text, now);
    }

    /// <summary>Pays the reward into the owner's wallet. Returns the ledger entry to store with it.</summary>
    public Result<LedgerEntry> Claim(Wallet wallet, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(wallet);

        if (IsClaimed)
        {
            return RewardErrors.AlreadyClaimed;
        }

        if (wallet.PlayerId != PlayerId || wallet.Currency != Currency)
        {
            return RewardErrors.WrongWallet;
        }

        var credit = wallet.Credit(Amount, LedgerReason.Grant, Id, now);
        if (!credit.IsSuccess)
        {
            return credit.Error;
        }

        ClaimedAt = now;
        BalanceAfter = wallet.Balance;
        return credit.Value;
    }
}
