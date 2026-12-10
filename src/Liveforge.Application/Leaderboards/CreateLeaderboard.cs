using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Domain.Common;
using Liveforge.Domain.Leaderboards;

namespace Liveforge.Application.Leaderboards;

/// <param name="Rules">Plausibility limits for submitted scores; <see cref="ScoreRules.Default"/> when omitted.</param>
public sealed record CreateLeaderboardCommand(
    string? Key, string? Name, SortOrder SortOrder, ResetSchedule ResetSchedule, ScoreRules? Rules = null);

/// <summary>Used by seeding and tests today; the admin panel (phase 2) will expose it.</summary>
public sealed class CreateLeaderboardHandler(ILeaderboardRepository leaderboards, IUnitOfWork unitOfWork, TimeProvider timeProvider)
{
    public async Task<Result<LeaderboardSummary>> HandleAsync(CreateLeaderboardCommand command, CancellationToken cancellationToken)
    {
        var key = LeaderboardKey.Create(command.Key);
        if (!key.IsSuccess)
        {
            return key.Error;
        }

        var now = timeProvider.GetUtcNow();
        var leaderboard = Leaderboard.Create(key.Value, command.Name, command.SortOrder, command.ResetSchedule, now, command.Rules);
        if (!leaderboard.IsSuccess)
        {
            return leaderboard.Error;
        }

        leaderboards.Add(leaderboard.Value);

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (UniqueConstraintViolationException)
        {
            return LeaderboardErrors.KeyTaken;
        }

        return ListLeaderboardsHandler.Summarise(leaderboard.Value, now);
    }
}
