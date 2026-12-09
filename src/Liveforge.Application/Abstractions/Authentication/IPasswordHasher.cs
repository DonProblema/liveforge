namespace Liveforge.Application.Abstractions.Authentication;

public enum PasswordVerification
{
    Failed,
    Success,
    /// <summary>Correct password, but hashed with outdated parameters: store a fresh hash.</summary>
    SuccessRehashNeeded,
}

public interface IPasswordHasher
{
    string Hash(string password);

    PasswordVerification Verify(string passwordHash, string password);
}
