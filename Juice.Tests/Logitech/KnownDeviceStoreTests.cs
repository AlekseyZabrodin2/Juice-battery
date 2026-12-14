using Juice.Core.Enums;
using Juice.Infrastructure.Logitech;

namespace Juice.Tests.Logitech;

public sealed class KnownDeviceStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "juice-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void SaveThenLoad_RoundTripsDeviceRecord()
    {
        var path = Path.Combine(_directory, "devices.json");
        var store = new JsonLogitechKnownDeviceStore(path);
        var record = new LogitechKnownDeviceRecord(
            ReceiverKey: "bolt:046D:C548:fake",
            SlotIndex: 0x02,
            DeviceId: "logitech:sn:2512ZAL38168",
            Name: "Logitech MX Master 3S",
            Model: "B0340000",
            DeviceType: BatteryDeviceType.Mouse,
            LastBatteryLevel: 100,
            LastBatteryStatus: BatteryStatus.Discharging,
            LastUpdated: new DateTimeOffset(2026, 11, 23, 15, 58, 38, TimeSpan.Zero));

        store.Save([record]);
        var loaded = new JsonLogitechKnownDeviceStore(path).Load();

        var restored = Assert.Single(loaded);
        Assert.Equal(record, restored);
    }

    [Fact]
    public void Load_ReturnsEmpty_WhenFileIsCorrupted()
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "devices.json");
        File.WriteAllText(path, "{ not json");

        var loaded = new JsonLogitechKnownDeviceStore(path).Load();

        Assert.Empty(loaded);
    }

    [Fact]
    public void Save_SkipsWrite_WhenContentIsUnchanged()
    {
        var path = Path.Combine(_directory, "devices.json");
        var store = new JsonLogitechKnownDeviceStore(path);
        var records = Array.Empty<LogitechKnownDeviceRecord>();

        store.Save(records);
        var firstWrite = File.GetLastWriteTimeUtc(path);

        Thread.Sleep(20);
        store.Save(records);

        Assert.Equal(firstWrite, File.GetLastWriteTimeUtc(path));
    }
}
