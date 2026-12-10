using Liveforge.Domain.Players;

namespace Liveforge.Application.Abstractions.Persistence;

public interface IDeviceCredentialRepository
{
    Task<DeviceCredential?> GetByDeviceIdAsync(DeviceId deviceId, CancellationToken cancellationToken);

    void Add(DeviceCredential credential);
}
