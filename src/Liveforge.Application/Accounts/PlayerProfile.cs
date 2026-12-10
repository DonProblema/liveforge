using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Domain.Common;
using Liveforge.Domain.Players;

namespace Liveforge.Application.Accounts;

public sealed record PlayerProfile(
    Guid Id, string DisplayName, string AvatarId, DateTimeOffset CreatedAt, string? Email, bool IsGuest)
{
    public static PlayerProfile From(Player player) =>
        new(player.Id, player.DisplayName.Value, player.AvatarId.Value, player.CreatedAt, player.Email?.Value, player.IsGuest);
}

public sealed class GetPlayerProfileHandler(IPlayerRepository players)
{
    public async Task<Result<PlayerProfile>> HandleAsync(Guid playerId, CancellationToken cancellationToken)
    {
        var player = await players.GetByIdAsync(playerId, cancellationToken);
        return player is null ? PlayerErrors.NotFound : PlayerProfile.From(player);
    }
}

/// <summary>Partial update: <c>null</c> fields are left unchanged.</summary>
public sealed record UpdatePlayerProfileCommand(Guid PlayerId, string? DisplayName, string? AvatarId);

public sealed class UpdatePlayerProfileHandler(IPlayerRepository players, IUnitOfWork unitOfWork)
{
    public async Task<Result<PlayerProfile>> HandleAsync(UpdatePlayerProfileCommand command, CancellationToken cancellationToken)
    {
        var player = await players.GetByIdAsync(command.PlayerId, cancellationToken);
        if (player is null)
        {
            return PlayerErrors.NotFound;
        }

        if (command.DisplayName is not null)
        {
            var displayName = DisplayName.Create(command.DisplayName);
            if (!displayName.IsSuccess)
            {
                return displayName.Error;
            }

            player.Rename(displayName.Value);
        }

        if (command.AvatarId is not null)
        {
            var avatarId = AvatarId.Create(command.AvatarId);
            if (!avatarId.IsSuccess)
            {
                return avatarId.Error;
            }

            player.ChangeAvatar(avatarId.Value);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return PlayerProfile.From(player);
    }
}
