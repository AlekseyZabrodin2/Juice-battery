using Juice.Core.Enums;
using Juice.Core.Models;
using Juice.Infrastructure.Bluetooth;

namespace Juice.Tests.Bluetooth;

public sealed class BluetoothKnownDevicesTests : IDisposable
{
    private const string DeviceId = "bluetooth:84D352157976";

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "juice-bt-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void Restore_RemembersBatteryOfVisibleDevice()
    {
        var now = DateTimeOffset.UtcNow;
        var current = new[] { Device(DeviceId, "JBL Tune 770NC", DeviceConnectionState.Connected, 90, now) };

        var (devices, records, changed) = BluetoothBatteryProvider.RestoreRemembered(current, []);

        Assert.True(changed);
        var record = Assert.Single(records);
        Assert.Equal(DeviceId, record.DeviceId);
        Assert.Equal("JBL Tune 770NC", record.Name);
        Assert.Equal(90, record.BatteryLevel);
        Assert.Equal(now, record.LastUpdated);
        Assert.Single(devices);
    }

    [Fact]
    public void Restore_ReturnsRememberedDeviceAsDisconnected_WhenNotVisible()
    {
        var rememberedAt = DateTimeOffset.UtcNow.AddHours(-3);
        var known = new[] { new BluetoothKnownDeviceRecord(DeviceId, "JBL Tune 770NC", 62, rememberedAt) };

        var (devices, records, changed) = BluetoothBatteryProvider.RestoreRemembered([], known);

        Assert.False(changed);
        Assert.Equal(known, records);

        var device = Assert.Single(devices);
        Assert.Equal(DeviceId, device.DeviceId);
        Assert.Equal("JBL Tune 770NC", device.Name);
        Assert.Equal(BatteryDeviceType.Headphones, device.DeviceType);
        Assert.Equal(BatteryConnectionType.Bluetooth, device.ConnectionType);
        Assert.Equal(DeviceConnectionState.Disconnected, device.ConnectionState);
        Assert.Equal(62, device.BatteryLevel);
        Assert.Equal(rememberedAt, device.LastUpdated);
    }

    [Fact]
    public void Restore_UpdatesRememberedValue_WhenDeviceIsVisibleAgain()
    {
        var now = DateTimeOffset.UtcNow;
        var known = new[] { new BluetoothKnownDeviceRecord(DeviceId, "JBL Tune 770NC", 62, now.AddDays(-1)) };
        var current = new[] { Device(DeviceId, "JBL Tune 770NC", DeviceConnectionState.Connected, 55, now) };

        var (devices, records, changed) = BluetoothBatteryProvider.RestoreRemembered(current, known);

        Assert.True(changed);
        Assert.Equal(55, Assert.Single(records).BatteryLevel);
        var device = Assert.Single(devices);
        Assert.Equal(DeviceConnectionState.Connected, device.ConnectionState);
        Assert.Equal(55, device.BatteryLevel);
    }

    [Fact]
    public void Restore_DoesNotDuplicateVisibleDevice()
    {
        var now = DateTimeOffset.UtcNow;
        var known = new[] { new BluetoothKnownDeviceRecord(DeviceId, "JBL Tune 770NC", 62, now.AddDays(-1)) };
        var current = new[] { Device(DeviceId, "JBL Tune 770NC", DeviceConnectionState.Disconnected, 62, now) };

        var (devices, _, _) = BluetoothBatteryProvider.RestoreRemembered(current, known);

        Assert.Single(devices);
    }

    [Fact]
    public void Restore_KeepsOtherRememberedDevices_AndReportsNoChange_WhenNothingNew()
    {
        var now = DateTimeOffset.UtcNow;
        var known = new[]
        {
            new BluetoothKnownDeviceRecord("bluetooth:AABBCCDDEEFF", "Other", 40, now.AddDays(-2)),
            new BluetoothKnownDeviceRecord(DeviceId, "JBL Tune 770NC", 62, now)
        };
        var current = new[] { Device(DeviceId, "JBL Tune 770NC", DeviceConnectionState.Disconnected, 62, now) };

        var (devices, records, changed) = BluetoothBatteryProvider.RestoreRemembered(current, known);

        Assert.False(changed);
        Assert.Equal(2, records.Count);
        Assert.Equal(2, devices.Count);
        Assert.Contains(devices, d => d.DeviceId == "bluetooth:AABBCCDDEEFF" && d.ConnectionState == DeviceConnectionState.Disconnected);
    }

    [Fact]
    public void Store_RoundTripsRecords_AndReturnsEmptyForMissingFile()
    {
        var path = Path.Combine(_directory, "bluetooth-devices.json");
        var store = new JsonBluetoothKnownDeviceStore(path);

        Assert.Empty(store.Load());

        var records = new[] { new BluetoothKnownDeviceRecord(DeviceId, "JBL Tune 770NC", 90, DateTimeOffset.UtcNow) };
        store.Save(records);

        var loaded = new JsonBluetoothKnownDeviceStore(path).Load();
        Assert.Equal(records, loaded);
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Fact]
    public void Store_ReturnsEmptyForCorruptedFile()
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "bluetooth-devices.json");
        File.WriteAllText(path, "{ not json");

        Assert.Empty(new JsonBluetoothKnownDeviceStore(path).Load());
    }

    private static DeviceBatteryInfo Device(string id, string name, DeviceConnectionState state, int battery, DateTimeOffset at) => new()
    {
        DeviceId = id,
        Name = name,
        DeviceType = BatteryDeviceType.Headphones,
        ConnectionType = BatteryConnectionType.Bluetooth,
        ConnectionState = state,
        BatteryLevel = battery,
        Status = BatteryStatus.NotAvailable,
        LastUpdated = at
    };
}
