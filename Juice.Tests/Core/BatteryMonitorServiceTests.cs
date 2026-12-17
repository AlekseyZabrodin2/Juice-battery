using Juice.Core.Enums;
using Juice.Core.Interfaces;
using Juice.Core.Models;
using Juice.Core.Services;

namespace Juice.Tests.Core;

public sealed class BatteryMonitorServiceTests
{
    [Fact]
    public async Task RefreshAsync_MergesDevicesFromAllProviders()
    {
        var logitech = new FakeProvider(_ => Task.FromResult(Devices(Device("logitech:sn:1", 80))));
        var bluetooth = new FakeProvider(_ => Task.FromResult(Devices(Device("bluetooth:AA", 90))));
        var service = new BatteryMonitorService(new IDeviceBatteryProvider[] { logitech, bluetooth });

        await service.RefreshAsync();

        Assert.NotNull(service.Current);
        var snapshot = service.Current;
        Assert.Equal(new[] { "bluetooth:AA", "logitech:sn:1" }, snapshot.Devices.Select(d => d.DeviceId));
        Assert.Empty(snapshot.ProviderErrors);
    }

    [Fact]
    public async Task RefreshAsync_DeduplicatesByDeviceId_KeepingNewestRecord()
    {
        var older = Device("bluetooth:AA", 50, DateTimeOffset.UtcNow.AddMinutes(-5));
        var newer = Device("bluetooth:AA", 90, DateTimeOffset.UtcNow);
        var first = new FakeProvider(_ => Task.FromResult(Devices(older)));
        var second = new FakeProvider(_ => Task.FromResult(Devices(newer)));
        var service = new BatteryMonitorService(new IDeviceBatteryProvider[] { first, second });

        await service.RefreshAsync();

        var device = Assert.Single(service.Current!.Devices);
        Assert.Equal(90, device.BatteryLevel);
    }

    [Fact]
    public async Task RefreshAsync_KeepsLastKnownDevices_WhenProviderFails()
    {
        var calls = 0;
        var provider = new FakeProvider(_ =>
        {
            calls++;
            return calls == 1
                ? Task.FromResult(Devices(Device("bluetooth:AA", 90)))
                : Task.FromException<IReadOnlyList<DeviceBatteryInfo>>(new InvalidOperationException("HID busy"));
        });
        var service = new BatteryMonitorService(new IDeviceBatteryProvider[] { provider });

        await service.RefreshAsync();
        await service.RefreshAsync();

        var snapshot = service.Current!;
        var device = Assert.Single(snapshot.Devices);
        Assert.Equal("bluetooth:AA", device.DeviceId);
        Assert.Equal(90, device.BatteryLevel);
        Assert.Contains("HID busy", Assert.Single(snapshot.ProviderErrors));
    }

    [Fact]
    public async Task RefreshAsync_TimedOutProvider_KeepsPreviousDevicesAndReportsError()
    {
        var calls = 0;
        var provider = new FakeProvider(async ct =>
        {
            calls++;
            if (calls == 1)
            {
                return Devices(Device("logitech:sn:1", 100));
            }

            await Task.Delay(Timeout.Infinite, ct);
            return Devices();
        });
        var service = new BatteryMonitorService(
            new IDeviceBatteryProvider[] { provider },
            providerTimeout: TimeSpan.FromMilliseconds(100));

        await service.RefreshAsync();
        await service.RefreshAsync();

        var snapshot = service.Current!;
        Assert.Single(snapshot.Devices);
        Assert.Contains("превышено время ожидания", Assert.Single(snapshot.ProviderErrors));
    }

    [Fact]
    public async Task RefreshAsync_DropsDevice_WhenProviderSucceedsWithoutIt()
    {
        var calls = 0;
        var provider = new FakeProvider(_ =>
        {
            calls++;
            return Task.FromResult(calls == 1
                ? Devices(Device("bluetooth:AA", 90))
                : Devices());
        });
        var service = new BatteryMonitorService(new IDeviceBatteryProvider[] { provider });

        await service.RefreshAsync();
        await service.RefreshAsync();

        Assert.Empty(service.Current!.Devices);
        Assert.Empty(service.Current.ProviderErrors);
    }

    [Fact]
    public async Task RefreshAsync_RaisesSnapshotChanged_ForEachCycle()
    {
        var provider = new FakeProvider(_ => Task.FromResult(Devices(Device("bluetooth:AA", 90))));
        var service = new BatteryMonitorService(new IDeviceBatteryProvider[] { provider });
        var raised = new List<BatterySnapshot>();
        service.SnapshotChanged += (_, snapshot) => raised.Add(snapshot);

        await service.RefreshAsync();
        await service.RefreshAsync();

        Assert.Equal(2, raised.Count);
        Assert.Same(service.Current, raised[^1]);
    }

    [Fact]
    public async Task Start_RunsFirstCycleImmediately_AndStopEndsLoop()
    {
        var published = new TaskCompletionSource();
        var provider = new FakeProvider(_ => Task.FromResult(Devices(Device("bluetooth:AA", 90))));
        var service = new BatteryMonitorService(
            new IDeviceBatteryProvider[] { provider },
            interval: TimeSpan.FromHours(1));
        service.SnapshotChanged += (_, _) => published.TrySetResult();

        service.Start();
        await published.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.NotNull(service.Current);
        await service.StopAsync();
    }

    [Fact]
    public async Task SetIntervalAsync_ChangesIntervalWhileStopped()
    {
        var service = new BatteryMonitorService(Array.Empty<IDeviceBatteryProvider>());

        await service.SetIntervalAsync(TimeSpan.FromSeconds(120));

        Assert.Equal(TimeSpan.FromSeconds(120), service.Interval);
    }

    [Fact]
    public async Task SetIntervalAsync_WhileRunning_RestartsLoopWithNewInterval()
    {
        var cycles = 0;
        var provider = new FakeProvider(_ =>
        {
            Interlocked.Increment(ref cycles);
            return Task.FromResult(Devices());
        });
        var service = new BatteryMonitorService(new IDeviceBatteryProvider[] { provider }, interval: TimeSpan.FromHours(1));

        service.Start();
        await WaitUntilAsync(() => Volatile.Read(ref cycles) >= 1);

        await service.SetIntervalAsync(TimeSpan.FromHours(2));
        await WaitUntilAsync(() => Volatile.Read(ref cycles) >= 2);

        Assert.Equal(TimeSpan.FromHours(2), service.Interval);
        await service.StopAsync();
    }

    [Fact]
    public async Task RefreshDeviceAsync_UpdatesOnlyClaimedDevice_AndKeepsOthers()
    {
        var logitechCalls = 0;
        var bluetoothCalls = 0;
        var logitech = new FakeProvider(
            _ =>
            {
                logitechCalls++;
                return Task.FromResult(Devices(Device("logitech:sn:1", 80)));
            },
            (id, _) =>
            {
                logitechCalls++;
                return Task.FromResult<DeviceBatteryInfo?>(
                    string.Equals(id, "logitech:sn:1", StringComparison.Ordinal)
                        ? Device("logitech:sn:1", 55)
                        : null);
            });
        var bluetooth = new FakeProvider(
            _ =>
            {
                bluetoothCalls++;
                return Task.FromResult(Devices(Device("bluetooth:AA", 90)));
            },
            (_, _) =>
            {
                bluetoothCalls++;
                return Task.FromResult<DeviceBatteryInfo?>(null);
            });
        var service = new BatteryMonitorService(new IDeviceBatteryProvider[] { logitech, bluetooth });

        await service.RefreshAsync();
        await service.RefreshDeviceAsync("logitech:sn:1");

        var snapshot = service.Current!;
        Assert.Equal(55, snapshot.Devices.Single(d => d.DeviceId == "logitech:sn:1").BatteryLevel);
        Assert.Equal(90, snapshot.Devices.Single(d => d.DeviceId == "bluetooth:AA").BatteryLevel);
        Assert.Equal(2, logitechCalls);
        // Bluetooth is not asked again once Logitech claims the device.
        Assert.Equal(1, bluetoothCalls);
    }

    [Fact]
    public async Task RefreshDeviceAsync_FallsBackToFullRefresh_WhenNoProviderClaimsDevice()
    {
        var fullCalls = 0;
        var provider = new FakeProvider(
            _ =>
            {
                fullCalls++;
                return Task.FromResult(Devices(Device("logitech:sn:1", fullCalls == 1 ? 80 : 70)));
            },
            (_, _) => Task.FromResult<DeviceBatteryInfo?>(null));
        var service = new BatteryMonitorService(new IDeviceBatteryProvider[] { provider });

        await service.RefreshAsync();
        await service.RefreshDeviceAsync("logitech:unknown");

        Assert.Equal(70, Assert.Single(service.Current!.Devices).BatteryLevel);
        Assert.Equal(2, fullCalls);
    }

    [Fact]
    public void Constructor_RejectsNonPositiveInterval()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new BatteryMonitorService(Array.Empty<IDeviceBatteryProvider>(), interval: TimeSpan.Zero));
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (!condition())
        {
            if (DateTimeOffset.UtcNow > deadline)
            {
                throw new TimeoutException("Condition was not met within 5 seconds.");
            }

            await Task.Delay(10);
        }
    }

    private static IReadOnlyList<DeviceBatteryInfo> Devices(params DeviceBatteryInfo[] devices) => devices;

    private static DeviceBatteryInfo Device(string id, int? level, DateTimeOffset? updated = null) => new()
    {
        DeviceId = id,
        Name = id,
        DeviceType = BatteryDeviceType.Mouse,
        ConnectionType = BatteryConnectionType.WirelessReceiver,
        BatteryLevel = level,
        LastUpdated = updated ?? DateTimeOffset.UtcNow
    };

    private sealed class FakeProvider(
        Func<CancellationToken, Task<IReadOnlyList<DeviceBatteryInfo>>> getDevices,
        Func<string, CancellationToken, Task<DeviceBatteryInfo?>>? tryRefresh = null)
        : IDeviceBatteryProvider
    {
        public Task<IReadOnlyList<DeviceBatteryInfo>> GetDevicesAsync(CancellationToken cancellationToken = default) =>
            getDevices(cancellationToken);

        public Task<DeviceBatteryInfo?> TryRefreshDeviceAsync(
            string deviceId,
            CancellationToken cancellationToken = default) =>
            tryRefresh?.Invoke(deviceId, cancellationToken) ?? Task.FromResult<DeviceBatteryInfo?>(null);
    }
}
