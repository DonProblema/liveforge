using Liveforge.Domain.Players;

namespace Liveforge.UnitTests.Domain;

public sealed class PlayerValueObjectTests
{
    [Theory]
    [InlineData("player@example.com", "player@example.com")]
    [InlineData("  Player.One@Example.COM ", "player.one@example.com")]
    public void Email_WhenValid_IsTrimmedAndLowerCased(string input, string expected)
    {
        var result = Email.Create(input);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Value.ShouldBe(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-an-email")]
    [InlineData("player@localhost")]
    [InlineData("Player <player@example.com>")]
    public void Email_WhenInvalid_FailsWithInvalidEmail(string? input)
    {
        var result = Email.Create(input);

        result.IsSuccess.ShouldBeFalse();
        result.Error.ShouldBe(PlayerErrors.InvalidEmail);
    }

    [Theory]
    [InlineData("Ana")]
    [InlineData("Running Worker")]
    [InlineData("xX_Slayer.99-Xx")]
    [InlineData("Jugador Ñandú")]
    public void DisplayName_WhenValid_Succeeds(string input)
    {
        DisplayName.Create(input).IsSuccess.ShouldBeTrue();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("ab")]
    [InlineData("this name is far too long")]
    [InlineData("double  space")]
    [InlineData("<script>")]
    public void DisplayName_WhenInvalid_FailsWithInvalidDisplayName(string? input)
    {
        var result = DisplayName.Create(input);

        result.IsSuccess.ShouldBeFalse();
        result.Error.ShouldBe(PlayerErrors.InvalidDisplayName);
    }

    [Theory]
    [InlineData("knight_02", true)]
    [InlineData("Knight", false)]
    [InlineData("https://evil.example/a.png", false)]
    public void AvatarId_OnlyAcceptsLowercaseAssetIds(string input, bool expected)
    {
        AvatarId.Create(input).IsSuccess.ShouldBe(expected);
    }

    [Fact]
    public void Register_CreatesPlayerWithCredentialsAndDefaultAvatar()
    {
        var now = new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);

        var player = Player.Register(
            Email.Create("ana@example.com").Value, "hash", DisplayName.Create("Ana").Value, now);

        player.HasCredentials.ShouldBeTrue();
        player.AvatarId.ShouldBe(AvatarId.Default);
        player.CreatedAt.ShouldBe(now);
        player.Id.Version.ShouldBe(7);
    }
}
