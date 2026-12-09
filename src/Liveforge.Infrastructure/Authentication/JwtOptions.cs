using System.ComponentModel.DataAnnotations;

namespace Liveforge.Infrastructure.Authentication;

public sealed class JwtOptions
{
    public const string SectionName = "Auth:Jwt";

    [Required]
    public string Issuer { get; set; } = "liveforge";

    [Required]
    public string Audience { get; set; } = "liveforge-game";

    /// <summary>Short on purpose: access tokens can't be revoked, so their lifetime bounds the damage of a leak.</summary>
    [Range(typeof(TimeSpan), "00:01:00", "01:00:00")]
    public TimeSpan AccessTokenLifetime { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>
    /// PKCS#8 PEM of an EC P-256 private key (ES256). Required outside Development/Testing; supply it from a
    /// secret store (e.g. Azure Key Vault), never from appsettings.json.
    /// Generate one with: <c>openssl genpkey -algorithm EC -pkeyopt ec_paramgen_curve:P-256</c>.
    /// </summary>
    public string? SigningKeyPem { get; set; }
}
