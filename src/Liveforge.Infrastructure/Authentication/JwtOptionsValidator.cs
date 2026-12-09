using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Liveforge.Infrastructure.Authentication;

/// <summary>
/// Fails at startup, not on the first login, when a deployed environment has no persistent signing key.
/// An ephemeral key there would silently log every player out on each restart and break multi-instance setups.
/// </summary>
internal sealed class JwtOptionsValidator(IHostEnvironment environment) : IValidateOptions<JwtOptions>
{
    public ValidateOptionsResult Validate(string? name, JwtOptions options)
    {
        var ephemeralKeyAllowed = environment.IsDevelopment() || environment.IsEnvironment("Testing");

        return string.IsNullOrWhiteSpace(options.SigningKeyPem) && !ephemeralKeyAllowed
            ? ValidateOptionsResult.Fail(
                $"{JwtOptions.SectionName}:SigningKeyPem is not configured. A persistent signing key is required in '{environment.EnvironmentName}'.")
            : ValidateOptionsResult.Success;
    }
}
