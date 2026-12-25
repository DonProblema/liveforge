using Liveforge.Application.Matchmaking;

namespace Liveforge.Application.Abstractions.Realtime;

/// <summary>
/// Tells players about their duels as it happens. Best effort: implementations must return immediately and never
/// throw. A client that misses a message finds the same information by polling its ticket or its duel.
/// </summary>
public interface IMatchmakingEvents
{
    void MatchFound(Guid playerId, DuelView duel);

    void DuelSettled(Guid playerId, DuelView duel);
}

/// <summary>For hosts that push nothing live (tools, tests): every event is ignored.</summary>
public sealed class NoMatchmakingEvents : IMatchmakingEvents
{
    public static readonly NoMatchmakingEvents Instance = new();

    public void MatchFound(Guid playerId, DuelView duel)
    {
    }

    public void DuelSettled(Guid playerId, DuelView duel)
    {
    }
}
