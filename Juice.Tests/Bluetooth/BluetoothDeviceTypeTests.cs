using Juice.Core.Enums;
using Juice.Core.Models;
using Juice.Infrastructure.Bluetooth;

namespace Juice.Tests.Bluetooth;

public sealed class BluetoothDeviceTypeTests
{
    private const string HandsFreeService = @"BTHENUM\{0000111E-0000-1000-8000-00805F9B34FB}_VID&00010ECB_PID&20B7\7&1C84507E&0&84D352157976_C00000000";
    private const string HidService = @"BTHENUM\{00001124-0000-1000-8000-00805F9B34FB}_VID&0002046D_PID&B019\8&2A3B&0&E5F0A1B2C3D4_C00000000";
    private const string AvrcpService = @"BTHENUM\{0000110E-0000-1000-8000-00805F9B34FB}_VID&00010ECB_PID&20B7\7&1C84507E&0&84D352157976_C00000000";

    [Fact]
    public void ClassifyDevice_AudioService_IsHeadphones()
    {
        var nodes = new[] { Node(HandsFreeService, "84D352157976", "JBL Tune 770NC Hands-Free AG", 90) };

        Assert.Equal(BatteryDeviceType.Headphones, BluetoothBatteryProvider.ClassifyDevice(nodes, "JBL Tune 770NC"));
    }

    [Fact]
    public void ClassifyDevice_HidServiceWithMouseName_IsMouse()
    {
        var nodes = new[] { Node(HidService, "E5F0A1B2C3D4", "MX Master 3S", 80) };

        Assert.Equal(BatteryDeviceType.Mouse, BluetoothBatteryProvider.ClassifyDevice(nodes, "MX Master 3S"));
    }

    [Fact]
    public void ClassifyDevice_HidServiceWithKeyboardName_IsKeyboard()
    {
        var nodes = new[] { Node(HidService, "E5F0A1B2C3D4", "Logitech K380 Keyboard", 60) };

        Assert.Equal(BatteryDeviceType.Keyboard, BluetoothBatteryProvider.ClassifyDevice(nodes, "Logitech K380 Keyboard"));
    }

    [Fact]
    public void ClassifyDevice_HidServiceWithUnknownName_IsOther()
    {
        var nodes = new[] { Node(HidService, "E5F0A1B2C3D4", "Some Gadget", 50) };

        Assert.Equal(BatteryDeviceType.Other, BluetoothBatteryProvider.ClassifyDevice(nodes, "Some Gadget"));
    }

    [Fact]
    public void BuildDevices_ShowsMouseWithBattery_AsMouse()
    {
        var nodes = new[]
        {
            Node(@"BTHENUM\DEV_E5F0A1B2C3D4\7&1&0&BLUETOOTHDEVICE_E5F0A1B2C3D4", "E5F0A1B2C3D4", "MX Master 3S", null, isConnected: true),
            Node(HidService, "E5F0A1B2C3D4", "MX Master 3S HID", 80)
        };

        var device = Assert.Single(BluetoothBatteryProvider.BuildDevices(nodes, DateTimeOffset.UtcNow));

        Assert.Equal(BatteryDeviceType.Mouse, device.DeviceType);
        Assert.Equal(80, device.BatteryLevel);
        Assert.Equal(DeviceConnectionState.Connected, device.ConnectionState);
    }

    [Fact]
    public void BuildDevices_IgnoresServiceOnlyNodesWithoutBattery()
    {
        var nodes = new[] { Node(AvrcpService, "84D352157976", "AVRCP", null) };

        Assert.Empty(BluetoothBatteryProvider.BuildDevices(nodes, DateTimeOffset.UtcNow));
    }

    [Fact]
    public void RestoreRemembered_KeepsRememberedType_ForDeviceNotVisibleNow()
    {
        var known = new[]
        {
            new BluetoothKnownDeviceRecord("bluetooth:E5F0A1B2C3D4", "MX Master 3S", 70, DateTimeOffset.UtcNow, BatteryDeviceType.Mouse)
        };

        var (devices, _, _) = BluetoothBatteryProvider.RestoreRemembered([], known);

        var device = Assert.Single(devices);
        Assert.Equal(BatteryDeviceType.Mouse, device.DeviceType);
        Assert.Equal(DeviceConnectionState.Disconnected, device.ConnectionState);
    }

    [Fact]
    public void RecordWithoutType_DefaultsToHeadphones()
    {
        var record = new BluetoothKnownDeviceRecord("bluetooth:84D352157976", "JBL", 90, DateTimeOffset.UtcNow);

        Assert.Equal(BatteryDeviceType.Headphones, record.DeviceType);
    }

    private static BluetoothPnpNode Node(string instanceId, string address, string name, int? battery, bool? isConnected = null) =>
        new(instanceId, address, name, isConnected, battery);
}
