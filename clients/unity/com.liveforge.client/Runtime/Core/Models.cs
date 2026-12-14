#nullable enable
using System;
using System.Collections.Generic;

// Plain classes with public setters: what Newtonsoft.Json and IL2CPP handle best. Property names follow the API
// (camelCase on the wire). Shapes mirror the server's views one to one.
namespace Liveforge.Client
{
    public sealed class AuthTokens
    {
        public Guid PlayerId { get; set; }
        public string AccessToken { get; set; } = "";
        public DateTimeOffset AccessTokenExpiresAt { get; set; }
        public string RefreshToken { get; set; } = "";
        public DateTimeOffset RefreshTokenExpiresAt { get; set; }
    }

    internal sealed class GuestSession
    {
        public AuthTokens Tokens { get; set; } = new AuthTokens();

        /// <summary>Sent once, when the guest account is created. Required with the device id from then on.</summary>
        public string? DeviceSecret { get; set; }
    }

    public sealed class PlayerProfile
    {
        public Guid Id { get; set; }
        public string DisplayName { get; set; } = "";
        public string AvatarId { get; set; } = "";
        public DateTimeOffset CreatedAt { get; set; }
        public string? Email { get; set; }
        public bool IsGuest { get; set; }
    }

    public enum SortOrder { HigherIsBetter, LowerIsBetter }

    public enum ResetSchedule { Weekly, Monthly }

    public enum SeasonStatus { Active, Closed }

    public sealed class LeaderboardSummary
    {
        public string Key { get; set; } = "";
        public string Name { get; set; } = "";
        public SortOrder SortOrder { get; set; }
        public ResetSchedule ResetSchedule { get; set; }
        public DateTimeOffset CurrentSeasonEndsAt { get; set; }
    }

    public sealed class SeasonView
    {
        public int Number { get; set; }
        public DateTimeOffset StartsAt { get; set; }
        public DateTimeOffset EndsAt { get; set; }
        public SeasonStatus Status { get; set; }
    }

    public sealed class LeaderboardRow
    {
        public int Rank { get; set; }
        public Guid PlayerId { get; set; }
        public string DisplayName { get; set; } = "";
        public long Score { get; set; }
    }

    public sealed class LeaderboardPage
    {
        public string Key { get; set; } = "";
        public string Name { get; set; } = "";
        public SortOrder SortOrder { get; set; }
        public SeasonView Season { get; set; } = new SeasonView();
        public List<LeaderboardRow> Entries { get; set; } = new List<LeaderboardRow>();
    }

    public sealed class PlayerStanding
    {
        public string Key { get; set; } = "";
        public SeasonView Season { get; set; } = new SeasonView();
        public LeaderboardRow Player { get; set; } = new LeaderboardRow();
        public List<LeaderboardRow> Neighbours { get; set; } = new List<LeaderboardRow>();
    }

    /// <summary>A match the server started. Keep it until the run ends: the result must be signed with its key.</summary>
    public sealed class MatchTicket
    {
        public Guid MatchId { get; set; }
        public string Leaderboard { get; set; } = "";

        /// <summary>Per-match HMAC key, URL-safe Base64. Never send it anywhere; it only signs this match's result.</summary>
        public string SigningKey { get; set; } = "";
        public DateTimeOffset StartedAt { get; set; }
        public DateTimeOffset ExpiresAt { get; set; }

        /// <summary>Results of shorter runs are rejected (<c>matches.too_short</c>).</summary>
        public int MinDurationSeconds { get; set; }
    }

    public sealed class MatchResult
    {
        public Guid MatchId { get; set; }
        public string Leaderboard { get; set; } = "";
        public long Score { get; set; }
        public int SeasonNumber { get; set; }
        public bool IsPersonalBest { get; set; }

        /// <summary>Current rank, if the ranking was reachable.</summary>
        public int? Rank { get; set; }
        public long? BestScore { get; set; }
    }

    public enum Currency { Coins }

    public sealed class WalletBalance
    {
        public Currency Currency { get; set; }
        public long Balance { get; set; }
    }

    public sealed class StoreOffer
    {
        public string Sku { get; set; } = "";
        public string Name { get; set; } = "";
        public string ItemKey { get; set; } = "";
        public int Quantity { get; set; }
        public Currency Currency { get; set; }
        public long Price { get; set; }
        public int? MaxOwned { get; set; }
    }

    /// <summary><c>Unknown</c> stands for reasons added to the server after this SDK version.</summary>
    public enum LedgerReason { WelcomeGrant, Purchase, Grant, Unknown }

    public sealed class LedgerEntry
    {
        public Guid Id { get; set; }
        public long Sequence { get; set; }
        public Currency Currency { get; set; }

        /// <summary>Positive for credits, negative for debits.</summary>
        public long Amount { get; set; }
        public long BalanceAfter { get; set; }
        public LedgerReason Reason { get; set; }
        public Guid? ReferenceId { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
    }

    public sealed class LedgerPage
    {
        public List<LedgerEntry> Entries { get; set; } = new List<LedgerEntry>();

        /// <summary>Pass to the next call to get older entries; null on the last page.</summary>
        public long? NextBefore { get; set; }
    }

    public sealed class InventoryItem
    {
        public string ItemKey { get; set; } = "";
        public int Quantity { get; set; }
        public DateTimeOffset AcquiredAt { get; set; }
    }

    public sealed class PurchaseReceipt
    {
        public Guid PurchaseId { get; set; }
        public string Sku { get; set; } = "";
        public string ItemKey { get; set; } = "";
        public int Quantity { get; set; }
        public Currency Currency { get; set; }
        public long Price { get; set; }
        public long BalanceAfter { get; set; }
        public int QuantityOwnedAfter { get; set; }
        public DateTimeOffset PurchasedAt { get; set; }

        /// <summary>True when this answered a retry of an earlier purchase: nothing new was charged.</summary>
        public bool IsReplay { get; set; }
    }

    /// <summary><c>Unknown</c> stands for kinds added to the server after this SDK version.</summary>
    public enum RewardKind { DailyLogin, SeasonPrize, Unknown }

    public sealed class RewardView
    {
        public Guid Id { get; set; }
        public RewardKind Kind { get; set; }
        public string Description { get; set; } = "";
        public Currency Currency { get; set; }
        public long Amount { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset? ClaimedAt { get; set; }
    }

    public sealed class RewardClaim
    {
        public Guid RewardId { get; set; }
        public RewardKind Kind { get; set; }
        public Currency Currency { get; set; }
        public long Amount { get; set; }
        public long BalanceAfter { get; set; }
        public DateTimeOffset ClaimedAt { get; set; }

        /// <summary>False when it had already been claimed: this call paid nothing.</summary>
        public bool ClaimedNow { get; set; }
    }

    public sealed class DailyClaim
    {
        public int StreakDay { get; set; }
        public RewardClaim Reward { get; set; } = new RewardClaim();
        public DateTimeOffset NextClaimAt { get; set; }
    }

    public sealed class DailyRewardStatus
    {
        public int CurrentStreak { get; set; }
        public int LongestStreak { get; set; }
        public bool ClaimedToday { get; set; }
        public int NextStreakDay { get; set; }
        public long NextAmount { get; set; }
        public DateTimeOffset NextClaimAt { get; set; }

        /// <summary>Coins per day of the weekly cycle.</summary>
        public List<long> Schedule { get; set; } = new List<long>();
    }

    public sealed class OnlinePlayer
    {
        public Guid PlayerId { get; set; }
        public string DisplayName { get; set; } = "";
    }

    public sealed class LobbyView
    {
        public long OnlineCount { get; set; }
        public List<OnlinePlayer> Players { get; set; } = new List<OnlinePlayer>();
    }

    public sealed class PlayerPresence
    {
        public Guid PlayerId { get; set; }
        public bool IsOnline { get; set; }
    }

    /// <summary>Someone beat the player's best and pushed them down a place.</summary>
    public sealed class OvertakenNotification
    {
        public string Leaderboard { get; set; } = "";
        public int SeasonNumber { get; set; }
        public int YourRank { get; set; }
        public long YourScore { get; set; }
        public LeaderboardRow By { get; set; } = new LeaderboardRow();
    }

    internal sealed class ProblemDetails
    {
        public string? Title { get; set; }
        public string? Detail { get; set; }
        public int? Status { get; set; }
        public string? Code { get; set; }
    }
}
