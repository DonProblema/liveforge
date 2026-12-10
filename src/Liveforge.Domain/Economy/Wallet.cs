using Liveforge.Domain.Common;

namespace Liveforge.Domain.Economy;

/// <summary>
/// A player's balance in one currency. The balance only changes through <see cref="Credit"/> and <see cref="Debit"/>,
/// and each change produces the matching <see cref="LedgerEntry"/>, so balance and ledger cannot drift apart.
/// Persisted with optimistic concurrency: two purchases racing on the same coins cannot both spend them.
/// </summary>
public sealed class Wallet
{
    /// <summary>Coins every player starts with, recorded in the ledger as a welcome grant.</summary>
    public const long WelcomeGrant = 1_000;

    private Wallet(Guid playerId, Currency currency, DateTimeOffset now)
    {
        PlayerId = playerId;
        Currency = currency;
        CreatedAt = now;
        UpdatedAt = now;
    }

    // Required by EF Core for materialisation.
    private Wallet()
    {
    }

    public Guid PlayerId { get; private set; }

    public Currency Currency { get; private set; }

    public long Balance { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>Opens a wallet with the welcome grant. Returns the grant's ledger entry with it.</summary>
    public static (Wallet Wallet, LedgerEntry Grant) Open(Guid playerId, Currency currency, DateTimeOffset now)
    {
        var wallet = new Wallet(playerId, currency, now);
        var grant = wallet.Credit(WelcomeGrant, LedgerReason.WelcomeGrant, referenceId: null, now).Value;
        return (wallet, grant);
    }

    public Result<LedgerEntry> Credit(long amount, LedgerReason reason, Guid? referenceId, DateTimeOffset now)
    {
        if (amount <= 0)
        {
            return EconomyErrors.InvalidAmount;
        }

        return Apply(checked(Balance + amount), amount, reason, referenceId, now);
    }

    public Result<LedgerEntry> Debit(long amount, LedgerReason reason, Guid? referenceId, DateTimeOffset now)
    {
        if (amount <= 0)
        {
            return EconomyErrors.InvalidAmount;
        }

        if (amount > Balance)
        {
            return EconomyErrors.InsufficientFunds;
        }

        return Apply(Balance - amount, -amount, reason, referenceId, now);
    }

    private LedgerEntry Apply(long newBalance, long amount, LedgerReason reason, Guid? referenceId, DateTimeOffset now)
    {
        Balance = newBalance;
        UpdatedAt = now;
        return new LedgerEntry(Guid.CreateVersion7(now), PlayerId, Currency, amount, newBalance, reason, referenceId, now);
    }
}
