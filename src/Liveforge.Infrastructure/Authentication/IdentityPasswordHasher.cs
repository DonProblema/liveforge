using Liveforge.Application.Abstractions.Authentication;
using Liveforge.Domain.Players;
using Microsoft.AspNetCore.Identity;
using AppPasswordVerification = Liveforge.Application.Abstractions.Authentication.PasswordVerification;

namespace Liveforge.Infrastructure.Authentication;

/// <summary>
/// Adapter over ASP.NET Core Identity's hasher (PBKDF2-HMAC-SHA512, 100k iterations, versioned format).
/// Only the hasher is used, not Identity's user store, cookies or UI: a game backend doesn't need them.
/// </summary>
internal sealed class IdentityPasswordHasher : IPasswordHasher
{
    private readonly PasswordHasher<Player> _hasher = new();

    // The user argument is unused by the default implementation.
    public string Hash(string password) => _hasher.HashPassword(null!, password);

    public AppPasswordVerification Verify(string passwordHash, string password) =>
        _hasher.VerifyHashedPassword(null!, passwordHash, password) switch
        {
            PasswordVerificationResult.Success => AppPasswordVerification.Success,
            PasswordVerificationResult.SuccessRehashNeeded => AppPasswordVerification.SuccessRehashNeeded,
            _ => AppPasswordVerification.Failed,
        };
}
