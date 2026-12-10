namespace Liveforge.Domain.Economy;

public enum LedgerReason
{
    /// <summary>Starting balance when the wallet is opened.</summary>
    WelcomeGrant,
    Purchase,
    /// <summary>Rewards (daily login, season prizes) and other server-side grants.</summary>
    Grant,
}

/// <summary>
/// One movement of currency, append-only. The ledger explains every balance: for each wallet, the sum of its
/// entries equals the balance, and <see cref="BalanceAfter"/> lets an auditor replay it step by step.
/// </summary>
public sealed class LedgerEntry
{
    internal LedgerEntry(
        Guid id, Guid playerId, Currency currency, long amount, long balanceAfter, LedgerReason reason, Guid? referenceId, DateTimeOffset createdAt)
    {
        Id = id;
        PlayerId = playerId;
        Currency = currency;
        Amount = amount;
        BalanceAfter = balanceAfter;
        Reason = reason;
        ReferenceId = referenceId;
        CreatedAt = createdAt;
    }

    // Required by EF Core for materialisation.
    private LedgerEntry()
    {
    }

    public Guid Id { get; private set; }

    /// <summary>
    /// Assigned by the database on insert and strictly increasing: the order of the ledger. Ids and timestamps
    /// cannot order entries created within the same millisecond; this can.
    /// </summary>
    public long Sequence { get; private set; }

    public Guid PlayerId { get; private set; }

    public Currency Currency { get; private set; }

    /// <summary>Positive for credits, negative for debits.</summary>
    public long Amount { get; private set; }

    public long BalanceAfter { get; private set; }

    public LedgerReason Reason { get; private set; }

    /// <summary>What caused the movement, e.g. the purchase id.</summary>
    public Guid? ReferenceId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
}
