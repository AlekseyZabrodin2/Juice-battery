using Juice.Core.Enums;
using Juice.Core.Models;
using Juice.Core.Services;

namespace Juice.Tests.Core;

public sealed class BatteryAlertPolicyTests
{
    [Fact]
    public void CrossingLowThreshold_AlertsOnce()
    {
        var policy = new BatteryAlertPolicy();

        var first = policy.Evaluate(Devices(Device("bt:1", 19)));
        var second = policy.Evaluate(Devices(Device("bt:1", 18)));

        var alert = Assert.Single(first);
        Assert.Equal(BatteryAlertLevel.Low, alert.Level);
        Assert.Equal(19, alert.BatteryLevel);
        Assert.Empty(second);
    }

    [Fact]
    public void DroppingToCritical_AlertsAgain_EvenAfterLowAlert()
    {
        var policy = new BatteryAlertPolicy();
        policy.Evaluate(Devices(Device("bt:1", 15)));

        var alerts = policy.Evaluate(Devices(Device("bt:1", 9)));

        var alert = Assert.Single(alerts);
        Assert.Equal(BatteryAlertLevel.Critical, alert.Level);
    }

    [Fact]
    public void AboveThreshold_NoAlert()
    {
        var policy = new BatteryAlertPolicy();

        Assert.Empty(policy.Evaluate(Devices(Device("bt:1", 21))));
        Assert.Empty(policy.Evaluate(Devices(Device("bt:1", 50))));
        Assert.Empty(policy.Evaluate(Devices(Device("bt:1", 100))));
    }

    [Fact]
    public void RecoveryAboveLowPlusHysteresis_RearmsAlert()
    {
        var policy = new BatteryAlertPolicy(hysteresis: 5);
        policy.Evaluate(Devices(Device("bt:1", 18)));

        Assert.Empty(policy.Evaluate(Devices(Device("bt:1", 26))));
        Assert.Single(policy.Evaluate(Devices(Device("bt:1", 19))));
    }

    [Fact]
    public void RecoveryWithinHysteresisBand_DoesNotRearm()
    {
        var policy = new BatteryAlertPolicy(hysteresis: 5);
        policy.Evaluate(Devices(Device("bt:1", 18)));

        Assert.Empty(policy.Evaluate(Devices(Device("bt:1", 22))));
        Assert.Empty(policy.Evaluate(Devices(Device("bt:1", 18))));
    }

    [Fact]
    public void Charging_RearmsAlert()
    {
        var policy = new BatteryAlertPolicy();
        policy.Evaluate(Devices(Device("bt:1", 8)));
        policy.Evaluate(Devices(Device("bt:1", 9, status: BatteryStatus.Charging)));

        Assert.Single(policy.Evaluate(Devices(Device("bt:1", 9))));
    }

    [Theory]
    [InlineData(DeviceConnectionState.Disconnected)]
    [InlineData(DeviceConnectionState.Sleeping)]
    [InlineData(DeviceConnectionState.Unknown)]
    public void StaleValue_IsNeverEvaluated(DeviceConnectionState state)
    {
        var policy = new BatteryAlertPolicy();

        Assert.Empty(policy.Evaluate(Devices(Device("bt:1", 3, state: state))));
    }

    [Fact]
    public void DeviceWithoutBatteryLevel_IsSkipped()
    {
        var policy = new BatteryAlertPolicy();

        Assert.Empty(policy.Evaluate(Devices(Device("bt:1", null))));
    }

    [Fact]
    public void Devices_AreTrackedIndependently()
    {
        var policy = new BatteryAlertPolicy();

        var alerts = policy.Evaluate(Devices(Device("bt:1", 15), Device("logitech:1", 50)));

        var alert = Assert.Single(alerts);
        Assert.Equal("bt:1", alert.DeviceId);
    }

    [Fact]
    public void InvalidThresholds_AreRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new BatteryAlertPolicy(lowThreshold: 10, criticalThreshold: 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => new BatteryAlertPolicy(hysteresis: -1));
    }

    private static IReadOnlyList<DeviceBatteryInfo> Devices(params DeviceBatteryInfo[] devices) => devices;

    private static DeviceBatteryInfo Device(
        string id,
        int? level,
        DeviceConnectionState state = DeviceConnectionState.Connected,
        BatteryStatus status = BatteryStatus.Discharging) => new()
    {
        DeviceId = id,
        Name = id,
        DeviceType = BatteryDeviceType.Headphones,
        ConnectionType = BatteryConnectionType.Bluetooth,
        ConnectionState = state,
        BatteryLevel = level,
        Status = status,
        LastUpdated = DateTimeOffset.UtcNow
    };
}
