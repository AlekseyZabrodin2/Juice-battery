using Juice.Core.Enums;

namespace Juice.Core.Models;

public sealed record DeviceBatteryInfo
{
    public required string DeviceId { get; init; }

    public required string Name { get; init; }

    public required BatteryDeviceType DeviceType { get; init; }

    public required BatteryConnectionType ConnectionType { get; init; }

    public DeviceConnectionState ConnectionState { get; init; }

    public int? BatteryLevel { get; init; }

    public BatteryStatus Status { get; init; }

    public DateTimeOffset LastUpdated { get; init; }

    public string? Manufacturer { get; init; }

    public string? Model { get; init; }
}
