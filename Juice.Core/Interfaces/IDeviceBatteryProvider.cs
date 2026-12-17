using Juice.Core.Models;

namespace Juice.Core.Interfaces;

public interface IDeviceBatteryProvider
{
    Task<IReadOnlyList<DeviceBatteryInfo>> GetDevicesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Refreshes a single device when this provider owns it.
    /// Returns <c>null</c> when the device id is not handled by this provider.
    /// </summary>
    Task<DeviceBatteryInfo?> TryRefreshDeviceAsync(
        string deviceId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<DeviceBatteryInfo?>(null);
}
