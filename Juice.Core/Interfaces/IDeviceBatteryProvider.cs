using Juice.Core.Models;

namespace Juice.Core.Interfaces;

public interface IDeviceBatteryProvider
{
    Task<IReadOnlyList<DeviceBatteryInfo>> GetDevicesAsync(CancellationToken cancellationToken = default);
}
