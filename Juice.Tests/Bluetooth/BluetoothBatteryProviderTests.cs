using Juice.Core.Enums;
using Juice.Infrastructure.Bluetooth;

namespace Juice.Tests.Bluetooth;

public sealed class BluetoothBatteryProviderTests
{
    private const string DeviceNodeId = @"BTHENUM\DEV_84D352157976\7&1C84507E&0&BLUETOOTHDEVICE_84D352157976";
    private const string HandsFreeNodeId = @"BTHENUM\{0000111E-0000-1000-8000-00805F9B34FB}_VID&00010ECB_PID&20B7\7&1C84507E&0&84D352157976_C00000000";
    private const string AvrcpNodeId = @"BTHENUM\{0000110E-0000-1000-8000-00805F9B34FB}_VID&00010ECB_PID&20B7\7&1C84507E&0&84D352157976_C00000000";

    [Fact]
    public void BuildDevices_TakesBatteryFromServiceNode_AndConnectionFromDeviceNode()
    {
        var nodes = new[]
        {
            new BluetoothPnpNode(DeviceNodeId, "84D352157976", "JBL Tune 770NC", IsConnected: true, BatteryLevel: null),
            new BluetoothPnpNode(HandsFreeNodeId, "84D352157976", "JBL Tune 770NC Hands-Free AG", IsConnected: false, BatteryLevel: 90),
            new BluetoothPnpNode(AvrcpNodeId, "84D352157976", "Транспорт AVRCP JBL Tune 770NC", IsConnected: null, BatteryLevel: null)
        };

        var device = Assert.Single(BluetoothBatteryProvider.BuildDevices(nodes, DateTimeOffset.UtcNow));

        Assert.Equal("bluetooth:84D352157976", device.DeviceId);
        Assert.Equal("JBL Tune 770NC", device.Name);
        Assert.Equal(BatteryDeviceType.Headphones, device.DeviceType);
        Assert.Equal(BatteryConnectionType.Bluetooth, device.ConnectionType);
        Assert.Equal(DeviceConnectionState.Connected, device.ConnectionState);
        Assert.Equal(90, device.BatteryLevel);
    }

    [Fact]
    public void BuildDevices_SkipsDevicesWithoutBatteryProperty()
    {
        var nodes = new[]
        {
            new BluetoothPnpNode(DeviceNodeId, "84D352157976", "JBL Tune 770NC", IsConnected: true, BatteryLevel: null),
            new BluetoothPnpNode(AvrcpNodeId, "84D352157976", "Транспорт AVRCP", IsConnected: null, BatteryLevel: null)
        };

        Assert.Empty(BluetoothBatteryProvider.BuildDevices(nodes, DateTimeOffset.UtcNow));
    }

    [Fact]
    public void BuildDevices_ReportsDisconnected_WhenDeviceNodeSaysNotConnected()
    {
        var nodes = new[]
        {
            new BluetoothPnpNode(DeviceNodeId, "84D352157976", "JBL Tune 770NC", IsConnected: false, BatteryLevel: null),
            new BluetoothPnpNode(HandsFreeNodeId, "84D352157976", "JBL Tune 770NC Hands-Free AG", IsConnected: null, BatteryLevel: 85)
        };

        var device = Assert.Single(BluetoothBatteryProvider.BuildDevices(nodes, DateTimeOffset.UtcNow));

        Assert.Equal(DeviceConnectionState.Disconnected, device.ConnectionState);
        Assert.Equal(85, device.BatteryLevel);
    }

    [Fact]
    public void BuildDevices_SeparatesDifferentBluetoothAddresses()
    {
        var nodes = new[]
        {
            new BluetoothPnpNode(HandsFreeNodeId, "84D352157976", "JBL Tune 770NC Hands-Free AG", IsConnected: null, BatteryLevel: 90),
            new BluetoothPnpNode(@"BTHENUM\{0000111E-0000-1000-8000-00805F9B34FB}_VID&0002_PID&0001\other", "AABBCCDDEEFF", "Other AG", IsConnected: null, BatteryLevel: 40)
        };

        var devices = BluetoothBatteryProvider.BuildDevices(nodes, DateTimeOffset.UtcNow);

        Assert.Equal(2, devices.Count);
        Assert.Contains(devices, d => d.DeviceId == "bluetooth:84D352157976" && d.BatteryLevel == 90);
        Assert.Contains(devices, d => d.DeviceId == "bluetooth:AABBCCDDEEFF" && d.BatteryLevel == 40);
    }

    [Fact]
    public void BuildDevices_IgnoresNodesWithoutAddress()
    {
        var nodes = new[]
        {
            new BluetoothPnpNode(HandsFreeNodeId, null, "Anonymous", IsConnected: null, BatteryLevel: 77)
        };

        Assert.Empty(BluetoothBatteryProvider.BuildDevices(nodes, DateTimeOffset.UtcNow));
    }
}
