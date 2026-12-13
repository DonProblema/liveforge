using System.Buffers.Text;
using System.Security.Cryptography;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Liveforge.Infrastructure.Authentication;

/// <summary>
/// Holds the ES256 key pair. The private key signs access tokens; the public key validates them and is published
/// as a JWKS, so other services (e.g. a dedicated game server) can verify tokens without holding any secret.
/// </summary>
public sealed partial class SigningKeyProvider : IDisposable
{
    private readonly ECDsa _ecdsa;

    public SigningKeyProvider(IOptions<JwtOptions> options, IHostEnvironment environment, ILogger<SigningKeyProvider> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(environment);

        _ecdsa = ECDsa.Create();
        var pem = options.Value.SigningKeyPem;

        if (!string.IsNullOrWhiteSpace(pem))
        {
            _ecdsa.ImportFromPem(pem);
            if (_ecdsa.KeySize != 256)
            {
                throw new InvalidOperationException("Auth:Jwt:SigningKeyPem must be an EC P-256 key (ES256).");
            }
        }
        else if (environment.IsDevelopment() || environment.IsEnvironment("Testing"))
        {
            _ecdsa.GenerateKey(ECCurve.NamedCurves.nistP256);
            LogEphemeralKey(logger);
        }
        else
        {
            throw new InvalidOperationException(
                "Auth:Jwt:SigningKeyPem is not configured. A persistent signing key is required outside Development.");
        }

        SigningKey = new ECDsaSecurityKey(_ecdsa)
        {
            KeyId = ComputeKeyId(_ecdsa),

            // Own provider cache. The shared default caches signature providers by key id, so two hosts in one
            // process holding the same key (tests, or an in-process restart) would share one provider. When the first
            // host disposed its key, the other would keep validating with a disposed key: "signature is invalid".
            CryptoProviderFactory = new CryptoProviderFactory(),
        };
        SigningCredentials = new SigningCredentials(SigningKey, SecurityAlgorithms.EcdsaSha256);
    }

    public ECDsaSecurityKey SigningKey { get; }

    public SigningCredentials SigningCredentials { get; }

    /// <summary>The public half of the key in JWK format (no private parameters).</summary>
    public JsonWebKey PublicJsonWebKey
    {
        get
        {
            var publicKey = new ECDsaSecurityKey(ECDsa.Create(_ecdsa.ExportParameters(includePrivateParameters: false)))
            {
                KeyId = SigningKey.KeyId,
            };
            var jwk = JsonWebKeyConverter.ConvertFromECDsaSecurityKey(publicKey);
            jwk.Use = "sig";
            jwk.Alg = SecurityAlgorithms.EcdsaSha256;
            return jwk;
        }
    }

    public void Dispose() => _ecdsa.Dispose();

    // RFC 7638-style thumbprint of the public key: stable across restarts, changes when the key is rotated.
    private static string ComputeKeyId(ECDsa ecdsa) =>
        Base64Url.EncodeToString(SHA256.HashData(ecdsa.ExportSubjectPublicKeyInfo()))[..16];

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "No JWT signing key configured: using an ephemeral key. Tokens will not survive a restart.")]
    private static partial void LogEphemeralKey(ILogger logger);
}
