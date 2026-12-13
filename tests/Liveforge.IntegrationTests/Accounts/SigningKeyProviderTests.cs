using System.Security.Cryptography;
using Liveforge.Infrastructure.Authentication;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Liveforge.IntegrationTests.Accounts;

public sealed class SigningKeyProviderTests
{
    [Fact]
    public async Task DisposingOneProvider_DoesNotBreakAnotherHoldingTheSameKey()
    {
        // Two hosts in one process with the same key (two instances in tests, or an in-process restart).
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var options = Options.Create(new JwtOptions { SigningKeyPem = key.ExportPkcs8PrivateKeyPem() });
        var environment = new HostingEnvironment { EnvironmentName = Environments.Production };
        var stopping = new SigningKeyProvider(options, environment, NullLogger<SigningKeyProvider>.Instance);
        using var surviving = new SigningKeyProvider(options, environment, NullLogger<SigningKeyProvider>.Instance);

        var handler = new JsonWebTokenHandler();
        var token = handler.CreateToken(new SecurityTokenDescriptor { SigningCredentials = surviving.SigningCredentials, Issuer = "liveforge" });

        // The host that will stop validates first (a player connected to it), then the surviving one.
        (await handler.ValidateTokenAsync(token, Validation(stopping))).IsValid.ShouldBeTrue();
        (await handler.ValidateTokenAsync(token, Validation(surviving))).IsValid.ShouldBeTrue();

        stopping.Dispose();

        var result = await handler.ValidateTokenAsync(token, Validation(surviving));
        result.IsValid.ShouldBeTrue(result.Exception?.Message);
    }

    private static TokenValidationParameters Validation(SigningKeyProvider keys) => new()
    {
        IssuerSigningKey = keys.SigningKey,
        ValidIssuer = "liveforge",
        ValidateAudience = false,
        ValidateLifetime = false,
    };
}
