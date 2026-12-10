using Liveforge.Domain.Players;

namespace Liveforge.Application.Abstractions.Persistence;

public interface IPlayerRepository
{
    Task<Player?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    Task<Player?> GetByEmailAsync(Email email, CancellationToken cancellationToken);

    Task<bool> EmailExistsAsync(Email email, CancellationToken cancellationToken);

    /// <summary>Display names for a page of leaderboard rows, in one query.</summary>
    Task<IReadOnlyDictionary<Guid, string>> GetDisplayNamesAsync(IReadOnlyCollection<Guid> playerIds, CancellationToken cancellationToken);

    void Add(Player player);
}
