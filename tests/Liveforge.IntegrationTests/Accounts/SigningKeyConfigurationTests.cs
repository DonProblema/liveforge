using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Options;

namespace Liveforge.IntegrationTests.Accounts;

public sealed class SigningKeyConfigurationTests(LiveforgeApiFactory factory)
{
    [Fact]
    public void Startup_InProductionWithoutSigningKey_FailsFast()
    {
        using var production = factory.WithWebHostBuilder(builder => builder.UseEnvironment("Production"));

        var exception = Should.Throw<OptionsValidationException>(() => production.CreateClient());

        exception.Message.ShouldContain("SigningKeyPem is not configured");
    }
}
