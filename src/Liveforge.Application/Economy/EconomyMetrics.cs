using System.Diagnostics.Metrics;
using Liveforge.Application.Leaderboards;
using Liveforge.Domain.Economy;

namespace Liveforge.Application.Economy;

public static class EconomyMetrics
{
    private static readonly Meter Meter = new(LeaderboardMetrics.MeterName);

    private static readonly Counter<long> Purchases = Meter.CreateCounter<long>(
        "liveforge.economy.purchases", description: "Purchase requests, by SKU and outcome (completed, replayed or an error code).");

    private static readonly Counter<long> CurrencySpent = Meter.CreateCounter<long>(
        "liveforge.economy.currency_spent", description: "Soft currency spent in the store, by currency.");

    private static readonly Counter<long> PurchaseConflicts = Meter.CreateCounter<long>(
        "liveforge.economy.purchase_conflicts", description: "Purchase attempts retried after a concurrent change to the same wallet.");

    public static void Purchase(string sku, string outcome) =>
        Purchases.Add(1, new("sku", sku), new("outcome", outcome));

    public static void Spent(Price price) =>
        CurrencySpent.Add(price.Amount, new KeyValuePair<string, object?>("currency", price.Currency.ToString()));

    public static void Conflict() => PurchaseConflicts.Add(1);
}
