using Juice.Core.Models;

namespace Juice.Core.Interfaces;

public interface IBatteryMonitorService
{
    /// <summary>Raised after every monitoring cycle, including manual refreshes. Called on a background thread.</summary>
    event EventHandler<BatterySnapshot>? SnapshotChanged;

    /// <summary>Latest snapshot, or null before the first cycle completes.</summary>
    BatterySnapshot? Current { get; }

    /// <summary>Starts the periodic loop. The first cycle runs immediately. Calling it again has no effect.</summary>
    void Start();

    /// <summary>Runs one cycle now. Waits if another cycle is running.</summary>
    Task RefreshAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Refreshes one device by id. Providers that do not own the id are skipped.
    /// If no provider claims the device, falls back to a full <see cref="RefreshAsync"/>.
    /// </summary>
    Task RefreshDeviceAsync(string deviceId, CancellationToken cancellationToken = default);

    /// <summary>Stops the periodic loop and waits for the current cycle to finish or be cancelled.</summary>
    Task StopAsync();

    /// <summary>Polling interval used by the periodic loop.</summary>
    TimeSpan Interval { get; }

    /// <summary>Changes the polling interval. If the loop is running it is restarted, which runs a cycle immediately.</summary>
    Task SetIntervalAsync(TimeSpan interval, CancellationToken cancellationToken = default);
}
