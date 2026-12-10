using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Domain.Players;
using Microsoft.EntityFrameworkCore;

namespace Liveforge.Infrastructure.Persistence.Repositories;

internal sealed class DeviceCredentialRepository(LiveforgeDbContext dbContext) : IDeviceCredentialRepository
{
    public Task<DeviceCredential?> GetByDeviceIdAsync(DeviceId deviceId, CancellationToken cancellationToken) =>
        dbContext.DeviceCredentials.SingleOrDefaultAsync(d => d.DeviceId == deviceId, cancellationToken);

    public void Add(DeviceCredential credential) => dbContext.DeviceCredentials.Add(credential);
}
