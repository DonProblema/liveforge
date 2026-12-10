using Liveforge.Domain.Players;

namespace Liveforge.UnitTests.Domain;

public sealed class GuestPlayerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    private static Player NewGuest() => Player.CreateGuest(DisplayName.Create("Guest-123456").Value, Now);

    [Fact]
    public void CreateGuest_HasNoCredentials()
    {
        var guest = NewGuest();

        guest.IsGuest.ShouldBeTrue();
        guest.Email.ShouldBeNull();
        guest.PasswordHash.ShouldBeNull();
    }

    [Fact]
    public void LinkCredentials_UpgradesTheGuestKeepingItsId()
    {
        var guest = NewGuest();
        var originalId = guest.Id;

        var result = guest.LinkCredentials(Email.Create("ana@example.com").Value, "hash");

        result.IsSuccess.ShouldBeTrue();
        guest.IsGuest.ShouldBeFalse();
        guest.Id.ShouldBe(originalId);
    }

    [Fact]
    public void LinkCredentials_WhenAlreadyLinked_Fails()
    {
        var guest = NewGuest();
        guest.LinkCredentials(Email.Create("ana@example.com").Value, "hash");

        var result = guest.LinkCredentials(Email.Create("other@example.com").Value, "hash2");

        result.Error.ShouldBe(PlayerErrors.AlreadyLinked);
        guest.Email!.Value.ShouldBe("ana@example.com");
    }

    [Theory]
    [InlineData("3f2b8c1e-0a4d-4c6b-9e2f-7d8a1b5c6e90", true)]
    [InlineData("A1B2C3D4E5F6", true)]
    [InlineData("short", false)]
    [InlineData("has spaces in it", false)]
    [InlineData(null, false)]
    public void DeviceId_Validation(string? input, bool expected)
    {
        DeviceId.Create(input).IsSuccess.ShouldBe(expected);
    }
}
