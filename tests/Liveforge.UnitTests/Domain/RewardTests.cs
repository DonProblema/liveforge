using Liveforge.Domain.Economy;
using Liveforge.Domain.Rewards;

namespace Liveforge.UnitTests.Domain;

public sealed class RewardTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = DateOnly.FromDateTime(Now.UtcDateTime);

    [Fact]
    public void Claim_CreditsTheOwnersWallet_AndRemembersTheBalance()
    {
        var playerId = Guid.CreateVersion7();
        var (wallet, _) = Wallet.Open(playerId, Currency.Coins, Now);
        var reward = NewReward(playerId, 250);

        var entry = reward.Claim(wallet, Now.AddMinutes(1));

        entry.IsSuccess.ShouldBeTrue();
        entry.Value.Amount.ShouldBe(250);
        entry.Value.Reason.ShouldBe(LedgerReason.Grant);
        entry.Value.ReferenceId.ShouldBe(reward.Id);
        wallet.Balance.ShouldBe(Wallet.WelcomeGrant + 250);
        reward.IsClaimed.ShouldBeTrue();
        reward.ClaimedAt.ShouldBe(Now.AddMinutes(1));
        reward.BalanceAfter.ShouldBe(wallet.Balance);
    }

    [Fact]
    public void Claim_Twice_PaysOnce()
    {
        var playerId = Guid.CreateVersion7();
        var (wallet, _) = Wallet.Open(playerId, Currency.Coins, Now);
        var reward = NewReward(playerId, 250);
        reward.Claim(wallet, Now);

        reward.Claim(wallet, Now).Error.ShouldBe(RewardErrors.AlreadyClaimed);

        wallet.Balance.ShouldBe(Wallet.WelcomeGrant + 250);
    }

    [Fact]
    public void Claim_IntoAnotherPlayersWallet_IsRefused()
    {
        var (wallet, _) = Wallet.Open(Guid.CreateVersion7(), Currency.Coins, Now);
        var reward = NewReward(Guid.CreateVersion7(), 250);

        reward.Claim(wallet, Now).Error.ShouldBe(RewardErrors.WrongWallet);

        reward.IsClaimed.ShouldBeFalse();
        wallet.Balance.ShouldBe(Wallet.WelcomeGrant);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void Create_WithoutAPositiveAmount_Fails(long amount)
    {
        Reward.Create(Guid.CreateVersion7(), RewardKind.SeasonPrize, "season:x", new Price(Currency.Coins, amount), "Prize", Now)
            .Error.ShouldBe(EconomyErrors.InvalidAmount);
    }

    [Fact]
    public void Create_TruncatesLongDescriptions()
    {
        var reward = Reward.Create(
            Guid.CreateVersion7(), RewardKind.SeasonPrize, "season:x", new Price(Currency.Coins, 1), new string('a', 500), Now).Value;

        reward.Description.Length.ShouldBe(Reward.MaxDescriptionLength);
    }

    [Fact]
    public void SourceKeys_AreStableAndFitTheColumn()
    {
        Reward.DailySourceKey(new DateOnly(2026, 12, 1)).ShouldBe("daily:2026-12-01");

        var seasonKey = Reward.SeasonSourceKey(Guid.CreateVersion7());
        seasonKey.ShouldStartWith("season:");
        seasonKey.Length.ShouldBeLessThanOrEqualTo(Reward.MaxSourceKeyLength);
    }

    [Fact]
    public void Streak_OnConsecutiveDays_Grows_AndAGapRestartsIt()
    {
        var streak = DailyStreak.Start(Guid.CreateVersion7());

        streak.Claim(Today, Now).Value.ShouldBe(1);
        streak.Claim(Today.AddDays(1), Now.AddDays(1)).Value.ShouldBe(2);
        streak.Claim(Today.AddDays(2), Now.AddDays(2)).Value.ShouldBe(3);
        streak.Claim(Today.AddDays(4), Now.AddDays(4)).Value.ShouldBe(1);

        streak.Current.ShouldBe(1);
        streak.Longest.ShouldBe(3);
        streak.LastClaimedOn.ShouldBe(Today.AddDays(4));
    }

    [Fact]
    public void Streak_ClaimingTheSameDayTwice_OrAnEarlierDay_IsRefused()
    {
        var streak = DailyStreak.Start(Guid.CreateVersion7());
        streak.Claim(Today, Now);

        streak.Claim(Today, Now).Error.ShouldBe(RewardErrors.AlreadyClaimedToday);
        streak.Claim(Today.AddDays(-1), Now).Error.ShouldBe(RewardErrors.AlreadyClaimedToday);

        streak.Current.ShouldBe(1);
        streak.HasClaimedOn(Today).ShouldBeTrue();
    }

    [Fact]
    public void Streak_DayIfClaimedOn_PreviewsWithoutChangingAnything()
    {
        var streak = DailyStreak.Start(Guid.CreateVersion7());
        streak.DayIfClaimedOn(Today).ShouldBe(1);
        streak.Claim(Today, Now);

        streak.DayIfClaimedOn(Today).ShouldBe(1);
        streak.DayIfClaimedOn(Today.AddDays(1)).ShouldBe(2);
        streak.DayIfClaimedOn(Today.AddDays(2)).ShouldBe(1);
        streak.Current.ShouldBe(1);
    }

    [Theory]
    [InlineData(1, 50)]
    [InlineData(6, 250)]
    [InlineData(7, 500)]
    [InlineData(8, 50)]
    [InlineData(14, 500)]
    public void DailySchedule_CyclesWeekly(int streakDay, long coins)
    {
        DailyRewardSchedule.ForDay(streakDay).ShouldBe(new Price(Currency.Coins, coins));
    }

    [Theory]
    [InlineData(1, 5_000L)]
    [InlineData(3, 2_500L)]
    [InlineData(10, 1_000L)]
    [InlineData(100, 250L)]
    [InlineData(101, null)]
    [InlineData(0, null)]
    public void SeasonPrizes_DependOnTheFinalRank(int rank, long? coins)
    {
        SeasonPrizeTable.ForRank(rank)?.Amount.ShouldBe(coins ?? -1);
        (SeasonPrizeTable.ForRank(rank) is null).ShouldBe(coins is null);
    }

    [Fact]
    public void SeasonPrizeTiers_AreContiguousAndDescending()
    {
        var tiers = SeasonPrizeTable.Tiers;
        tiers[0].FromRank.ShouldBe(1);
        for (var i = 1; i < tiers.Count; i++)
        {
            tiers[i].FromRank.ShouldBe(tiers[i - 1].ToRank + 1);
            tiers[i].Coins.ShouldBeLessThan(tiers[i - 1].Coins);
        }
    }

    private static Reward NewReward(Guid playerId, long coins) =>
        Reward.Create(playerId, RewardKind.SeasonPrize, "season:test", new Price(Currency.Coins, coins), "Test prize", Now).Value;
}
