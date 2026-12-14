using Liveforge.Client;
using DomainSignature = Liveforge.Domain.Matches.MatchSignature;

namespace Liveforge.UnitTests.Client;

public sealed class ClientJsonTests
{
    [Fact]
    public void MatchSignature_MatchesTheServers()
    {
        var key = DomainSignature.NewKey();
        var matchId = Guid.NewGuid();

        foreach (var score in new[] { 0L, 7L, 123_456_789L, long.MaxValue })
        {
            MatchSignature.Compute(Base64Url.Encode(key), matchId, score).ShouldBe(DomainSignature.Compute(key, matchId, score));
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(32)]
    public void Base64Url_RoundTrips_WithoutPadding(int length)
    {
        var bytes = Enumerable.Range(0, length).Select(i => (byte)(250 - i)).ToArray();

        var encoded = Base64Url.Encode(bytes);

        encoded.ShouldNotContain("=");
        encoded.ShouldNotContain("+");
        encoded.ShouldNotContain("/");
        Base64Url.Decode(encoded).ShouldBe(bytes);
    }

    [Fact]
    public void EnumValuesAddedToTheServerLater_ReadAsUnknown()
    {
        var reward = Json.Deserialize<RewardView>("{\"kind\":\"TournamentPrize\",\"amount\":10}");

        reward.Kind.ShouldBe(RewardKind.Unknown);
        reward.Amount.ShouldBe(10);
    }

    [Fact]
    public void Models_ReadTheApisCamelCaseJson()
    {
        var page = Json.Deserialize<LeaderboardPage>(
            "{\"key\":\"endless\",\"sortOrder\":\"LowerIsBetter\",\"season\":{\"number\":3,\"endsAt\":\"2026-12-21T00:00:00+00:00\"},\"entries\":[{\"rank\":1,\"playerId\":\"0193c0de-0000-7000-8000-000000000001\",\"displayName\":\"Ana\",\"score\":42}]}");

        page.SortOrder.ShouldBe(SortOrder.LowerIsBetter);
        page.Season.Number.ShouldBe(3);
        page.Season.EndsAt.ShouldBe(new DateTimeOffset(2026, 12, 21, 0, 0, 0, TimeSpan.Zero));
        page.Entries.Single().DisplayName.ShouldBe("Ana");
        page.Entries.Single().Score.ShouldBe(42);
    }
}
