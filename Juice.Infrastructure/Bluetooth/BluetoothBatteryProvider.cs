using Juice.Core.Enums;
using Juice.Core.Interfaces;
using Juice.Core.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Juice.Infrastructure.Bluetooth;

/// <summary>
/// Battery of Bluetooth devices as published by Windows (PnP property DEVPKEY_Device_BatteryLevel).
/// Nodes are grouped by Bluetooth address: the battery is on a service node (for example Hands-Free AG),
/// the connection state is on the device node. The address is a stable identifier.
/// </summary>
public sealed class BluetoothBatteryProvider : IDeviceBatteryProvider
{
    // Device node of a classic device (BTHENUM) and of a Bluetooth LE device (BTHLE).
    private const string DeviceNodeMarker = "BLUETOOTHDEVICE";
    private const string LowEnergyDeviceNodeMarker = "BTHLEDEVICE";

    // Bluetooth SIG service classes (16-bit UUIDs) that identify audio devices.
    private static readonly string[] AudioServiceIds = ["1108", "110A", "110B", "110E", "111E", "111F"];

    // Human Interface Device service: keyboards, mice and other HID devices.
    private const string HidServiceId = "1124";

    private readonly IBluetoothPnpSource _source;
    private readonly ILogger<BluetoothBatteryProvider> _logger;
    private readonly IBluetoothKnownDeviceStore? _knownDeviceStore;

    /// <param name="source">Windows PnP source of Bluetooth nodes.</param>
    /// <param name="logger">Optional logger.</param>
    /// <param name="knownDeviceStore">
    /// Optional store of last known battery values. When set, devices that are not visible now
    /// (switched off, out of range, application restarted) are returned as disconnected with their last remembered value.
    /// </param>
    public BluetoothBatteryProvider(
        IBluetoothPnpSource source,
        ILogger<BluetoothBatteryProvider>? logger = null,
        IBluetoothKnownDeviceStore? knownDeviceStore = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        _source = source;
        _logger = logger ?? NullLogger<BluetoothBatteryProvider>.Instance;
        _knownDeviceStore = knownDeviceStore;
    }

    public Task<IReadOnlyList<DeviceBatteryInfo>> GetDevicesAsync(CancellationToken cancellationToken = default) =>
        Task.Run<IReadOnlyList<DeviceBatteryInfo>>(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var nodes = _source.EnumerateNodes();
            var current = BuildDevices(nodes, DateTimeOffset.UtcNow);

            _logger.LogInformation("Bluetooth: {Nodes} PnP node(s) read, {Devices} device(s) with battery", nodes.Count, current.Count);

            return _knownDeviceStore is null ? current : RememberAndRestore(current);
        }, cancellationToken);

    public Task<DeviceBatteryInfo?> TryRefreshDeviceAsync(
        string deviceId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        if (!deviceId.StartsWith("bluetooth:", StringComparison.Ordinal))
        {
            return Task.FromResult<DeviceBatteryInfo?>(null);
        }

        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var nodes = _source.EnumerateNodes();
            var current = BuildDevices(nodes, DateTimeOffset.UtcNow);
            var live = current.FirstOrDefault(device =>
                string.Equals(device.DeviceId, deviceId, StringComparison.Ordinal));

            if (live is not null)
            {
                if (_knownDeviceStore is not null && live.BatteryLevel is not null)
                {
                    RememberSingle(live);
                }

                _logger.LogInformation("Bluetooth: refreshed {DeviceId} = {Level}%", deviceId, live.BatteryLevel);
                return live;
            }

            if (_knownDeviceStore is null)
            {
                return null;
            }

            BluetoothKnownDeviceRecord? remembered;
            try
            {
                remembered = _knownDeviceStore.Load()
                    .FirstOrDefault(record => string.Equals(record.DeviceId, deviceId, StringComparison.Ordinal));
            }
            catch (IOException ex)
            {
                _logger.LogWarning(ex, "Bluetooth: could not read remembered devices for {DeviceId}", deviceId);
                return null;
            }

            if (remembered is null)
            {
                return null;
            }

            return new DeviceBatteryInfo
            {
                DeviceId = remembered.DeviceId,
                Name = remembered.Name,
                DeviceType = remembered.DeviceType,
                ConnectionType = BatteryConnectionType.Bluetooth,
                ConnectionState = DeviceConnectionState.Disconnected,
                BatteryLevel = remembered.BatteryLevel,
                Status = BatteryStatus.NotAvailable,
                LastUpdated = remembered.LastUpdated
            };
        }, cancellationToken);
    }

    private void RememberSingle(DeviceBatteryInfo device)
    {
        if (device.BatteryLevel is not { } level)
        {
            return;
        }

        try
        {
            var known = _knownDeviceStore!.Load().ToList();
            var index = known.FindIndex(record =>
                string.Equals(record.DeviceId, device.DeviceId, StringComparison.Ordinal));
            var record = new BluetoothKnownDeviceRecord(
                device.DeviceId, device.Name, level, device.LastUpdated, device.DeviceType);
            if (index >= 0)
            {
                known[index] = record;
            }
            else
            {
                known.Add(record);
            }

            _knownDeviceStore.Save(known);
        }
        catch (IOException ex)
        {
            _logger.LogWarning(ex, "Bluetooth: could not save remembered device {DeviceId}", device.DeviceId);
        }
    }

    /// <summary>Pure mapping from PnP nodes to devices. Devices without a battery property are not returned.</summary>
    public static IReadOnlyList<DeviceBatteryInfo> BuildDevices(IReadOnlyList<BluetoothPnpNode> nodes, DateTimeOffset now)
    {
        var devices = new List<DeviceBatteryInfo>();

        foreach (var group in nodes
                     .Where(node => !string.IsNullOrWhiteSpace(node.Address))
                     .GroupBy(node => node.Address!.Trim().ToUpperInvariant(), StringComparer.Ordinal))
        {
            var device = BuildDevice(group.Key, group.ToList(), now);
            if (device is not null)
            {
                devices.Add(device);
            }
        }

        return devices;
    }

    /// <summary>
    /// Derives the device type from the Bluetooth services Windows exposes for the device.
    /// Audio services mean headphones or a headset. The HID service means a keyboard or a mouse,
    /// told apart by the device name. Anything else is <see cref="BatteryDeviceType.Other"/>.
    /// </summary>
    public static BatteryDeviceType ClassifyDevice(IReadOnlyList<BluetoothPnpNode> nodes, string name)
    {
        if (HasService(nodes, AudioServiceIds))
        {
            return BatteryDeviceType.Headphones;
        }

        // Bluetooth LE nodes do not carry the HID service id in their instance id, so any LE node counts as a
        // candidate here; the name decides between keyboard and mouse.
        if (HasService(nodes, [HidServiceId]) || nodes.Any(node => IsLowEnergyNode(node)))
        {
            if (name.Contains("keyboard", StringComparison.OrdinalIgnoreCase)
                || name.Contains("клавиат", StringComparison.OrdinalIgnoreCase))
            {
                return BatteryDeviceType.Keyboard;
            }

            if (name.Contains("mouse", StringComparison.OrdinalIgnoreCase)
                || name.Contains("мыш", StringComparison.OrdinalIgnoreCase)
                || name.Contains("master", StringComparison.OrdinalIgnoreCase))
            {
                return BatteryDeviceType.Mouse;
            }
        }

        return BatteryDeviceType.Other;
    }

    /// <summary>
    /// Updates remembered records with devices that report a battery now and adds remembered devices
    /// that are not visible now as disconnected. Pure function, no I/O.
    /// </summary>
    public static (IReadOnlyList<DeviceBatteryInfo> Devices, IReadOnlyList<BluetoothKnownDeviceRecord> Records, bool Changed) RestoreRemembered(
        IReadOnlyList<DeviceBatteryInfo> current,
        IReadOnlyList<BluetoothKnownDeviceRecord> known)
    {
        var records = new Dictionary<string, BluetoothKnownDeviceRecord>(StringComparer.Ordinal);
        foreach (var record in known)
        {
            records[record.DeviceId] = record;
        }

        var before = new HashSet<BluetoothKnownDeviceRecord>(records.Values);

        foreach (var device in current)
        {
            if (device.BatteryLevel is not { } level)
            {
                continue;
            }

            records[device.DeviceId] = new BluetoothKnownDeviceRecord(
                device.DeviceId, device.Name, level, device.LastUpdated, device.DeviceType);
        }

        var visibleIds = current.Select(device => device.DeviceId).ToHashSet(StringComparer.Ordinal);
        var devices = new List<DeviceBatteryInfo>(current);

        foreach (var record in records.Values
                     .Where(record => !visibleIds.Contains(record.DeviceId))
                     .OrderBy(record => record.DeviceId, StringComparer.Ordinal))
        {
            devices.Add(new DeviceBatteryInfo
            {
                DeviceId = record.DeviceId,
                Name = record.Name,
                DeviceType = record.DeviceType,
                ConnectionType = BatteryConnectionType.Bluetooth,
                ConnectionState = DeviceConnectionState.Disconnected,
                BatteryLevel = record.BatteryLevel,
                Status = BatteryStatus.NotAvailable,
                LastUpdated = record.LastUpdated
            });
        }

        var after = records.Values.OrderBy(record => record.DeviceId, StringComparer.Ordinal).ToList();
        var changed = !before.SetEquals(after);

        return (devices, after, changed);
    }

    private static bool IsLowEnergyNode(BluetoothPnpNode node) =>
        node.InstanceId.Contains("BTHLE", StringComparison.OrdinalIgnoreCase);

    private static bool HasService(IReadOnlyList<BluetoothPnpNode> nodes, IEnumerable<string> serviceIds)
    {
        var serviceIdList = serviceIds.ToList();
        return nodes.Any(node =>
            serviceIdList.Any(id => node.InstanceId.Contains($"{{0000{id}-", StringComparison.OrdinalIgnoreCase)));
    }

    private IReadOnlyList<DeviceBatteryInfo> RememberAndRestore(IReadOnlyList<DeviceBatteryInfo> current)
    {
        IReadOnlyList<BluetoothKnownDeviceRecord> known;
        try
        {
            known = _knownDeviceStore!.Load();
        }
        catch (IOException ex)
        {
            _logger.LogWarning(ex, "Bluetooth: could not read remembered devices");
            known = [];
        }

        var (devices, records, changed) = RestoreRemembered(current, known);

        if (changed)
        {
            try
            {
                _knownDeviceStore!.Save(records);
            }
            catch (IOException ex)
            {
                _logger.LogWarning(ex, "Bluetooth: could not save remembered devices");
            }
        }

        return devices;
    }

    private static DeviceBatteryInfo? BuildDevice(string address, IReadOnlyList<BluetoothPnpNode> nodes, DateTimeOffset now)
    {
        var battery = nodes.Select(node => node.BatteryLevel).FirstOrDefault(level => level is not null);
        if (battery is null)
        {
            return null;
        }

        var deviceNode = nodes.FirstOrDefault(node =>
            node.InstanceId.Contains(DeviceNodeMarker, StringComparison.OrdinalIgnoreCase)
            || node.InstanceId.Contains(LowEnergyDeviceNodeMarker, StringComparison.OrdinalIgnoreCase));
        var name = deviceNode?.FriendlyName
            ?? nodes.Select(node => node.FriendlyName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n))
            ?? address;

        var isConnected = nodes.Any(node => node.IsConnected == true);

        return new DeviceBatteryInfo
        {
            DeviceId = $"bluetooth:{address}",
            Name = name,
            DeviceType = ClassifyDevice(nodes, name),
            ConnectionType = BatteryConnectionType.Bluetooth,
            ConnectionState = isConnected ? DeviceConnectionState.Connected : DeviceConnectionState.Disconnected,
            BatteryLevel = battery,
            Status = BatteryStatus.NotAvailable,
            LastUpdated = now
        };
    }
}
