namespace Liveforge.Domain.Economy;

/// <summary>
/// Soft currency only: earned in game, never bought with real money. A premium currency would need purchase receipt
/// validation with the app stores, which is out of scope.
/// </summary>
public enum Currency
{
    Coins,
}

public readonly record struct Price(Currency Currency, long Amount);
