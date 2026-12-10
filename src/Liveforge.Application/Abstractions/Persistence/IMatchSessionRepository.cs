using Liveforge.Domain.Matches;

namespace Liveforge.Application.Abstractions.Persistence;

public interface IMatchSessionRepository
{
    /// <summary>Tracked for update: saving it again fails with a concurrency conflict if it changed meanwhile.</summary>
    Task<MatchSession?> GetAsync(Guid id, CancellationToken cancellationToken);

    void Add(MatchSession match);
}
