using Juice.Core.Enums;
using Juice.Core.Models;

namespace Juice.Core.Services;

public enum BatteryAlertLevel
{
    None = 0,
    Low = 1,
    Critical = 2
}

public sealed record BatteryAlert(string DeviceId, string DeviceName, BatteryAlertLevel Level, int BatteryLevel);

/// <summary>
/// Decides when a low-battery notification should be shown.
/// Each device is announced once per level, so a cycle every 60 seconds never repeats the same alert.
/// The alert re-arms when the device charges or recovers above <c>LowThreshold + Hysteresis</c>.
/// Stale values (device not connected) are never evaluated, so a last known 5% does not trigger an alert.
/// </summary>
public sealed class BatteryAlertPolicy
{
    private readonly Dictionary<string, BatteryAlertLevel> _announced = new(StringComparer.Ordinal);

    public BatteryAlertPolicy(int lowThreshold = 20, int criticalThreshold = 10, int hysteresis = 5)
    {
        if (criticalThreshold <= 0 || criticalThreshold >= lowThreshold || lowThreshold > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(criticalThreshold), "Expected 0 < critical < low <= 100.");
        }

        if (hysteresis < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(hysteresis), hysteresis, "Hysteresis cannot be negative.");
        }

        LowThreshold = lowThreshold;
        CriticalThreshold = criticalThreshold;
        Hysteresis = hysteresis;
    }

    public int LowThreshold { get; }

    public int CriticalThreshold { get; }

    public int Hysteresis { get; }

    public IReadOnlyList<BatteryAlert> Evaluate(IReadOnlyList<DeviceBatteryInfo> devices)
    {
        ArgumentNullException.ThrowIfNull(devices);

        var alerts = new List<BatteryAlert>();

        foreach (var device in devices)
        {
            if (device.ConnectionState != DeviceConnectionState.Connected)
            {
                continue;
            }

            if (device.Status is BatteryStatus.Charging or BatteryStatus.Full)
            {
                _announced[device.DeviceId] = BatteryAlertLevel.None;
                continue;
            }

            if (device.BatteryLevel is not { } level)
            {
                continue;
            }

            if (level > LowThreshold + Hysteresis)
            {
                _announced[device.DeviceId] = BatteryAlertLevel.None;
                continue;
            }

            var target = level <= CriticalThreshold
                ? BatteryAlertLevel.Critical
                : level <= LowThreshold
                    ? BatteryAlertLevel.Low
                    : BatteryAlertLevel.None;

            if (target == BatteryAlertLevel.None)
            {
                continue;
            }

            _announced.TryGetValue(device.DeviceId, out var announced);
            if (target > announced)
            {
                _announced[device.DeviceId] = target;
                alerts.Add(new BatteryAlert(device.DeviceId, device.Name, target, level));
            }
        }

        return alerts;
    }
}
