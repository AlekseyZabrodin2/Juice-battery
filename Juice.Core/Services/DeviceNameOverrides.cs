using Juice.Core.Models;

namespace Juice.Core.Services;

/// <summary>Applies user-given device names (<see cref="ApplicationSettings.CustomDeviceNames"/>) to monitoring data.</summary>
public static class DeviceNameOverrides
{
    public const int MaxNameLength = 64;

    /// <summary>Trims the input and cuts it to <see cref="MaxNameLength"/>. Returns null for blank input (meaning: reset).</summary>
    public static string? Normalize(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var trimmed = name.Trim();
        return trimmed.Length <= MaxNameLength ? trimmed : trimmed[..MaxNameLength];
    }

    /// <summary>Returns the devices with <see cref="DeviceBatteryInfo.Name"/> replaced where the user set a name.</summary>
    public static IReadOnlyList<DeviceBatteryInfo> Apply(
        IReadOnlyList<DeviceBatteryInfo> devices,
        IReadOnlyDictionary<string, string> customNames)
    {
        ArgumentNullException.ThrowIfNull(devices);
        ArgumentNullException.ThrowIfNull(customNames);

        if (customNames.Count == 0)
        {
            return devices;
        }

        return devices
            .Select(d => customNames.TryGetValue(d.DeviceId, out var name) ? d with { Name = name } : d)
            .ToList();
    }
}
