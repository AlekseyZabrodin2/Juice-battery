namespace Juice.Core.Models;

/// <summary>
/// Result of one monitoring cycle: all known devices after merging provider results,
/// plus messages for providers that failed or timed out in this cycle.
/// </summary>
public sealed record BatterySnapshot(
    DateTimeOffset Timestamp,
    IReadOnlyList<DeviceBatteryInfo> Devices,
    IReadOnlyList<string> ProviderErrors);
