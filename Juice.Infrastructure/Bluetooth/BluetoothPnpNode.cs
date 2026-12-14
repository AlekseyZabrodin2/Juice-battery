namespace Juice.Infrastructure.Bluetooth;

/// <summary>
/// One PnP device node created by the Bluetooth enumerator (BTHENUM).
/// A single Bluetooth device usually has several nodes (the device itself, Hands-Free AG, AVRCP, ...);
/// the battery is published on a service node, the connection state on the device node.
/// </summary>
public sealed record BluetoothPnpNode(
    string InstanceId,
    string? Address,
    string? FriendlyName,
    bool? IsConnected,
    int? BatteryLevel);
