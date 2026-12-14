using Juice.Core.Enums;
using Juice.Infrastructure.Bluetooth;
using Juice.Infrastructure.Logitech;

namespace Juice.Tests.KnownDevices;

public sealed class KnownDevicesFileTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "juice-known-" + Guid.NewGuid().ToString("N"));

    private string DevicesFile => Path.Combine(_directory, "devices.json");

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void LogitechAndBluetooth_KeepTheirRecords_InOneFile()
    {
        var mouse = MakeMouse();
        var headphones = MakeHeadphones();

        new JsonLogitechKnownDeviceStore(DevicesFile).Save(new[] { mouse });
        new JsonBluetoothKnownDeviceStore(DevicesFile).Save(new[] { headphones });

        Assert.Equal(new[] { mouse }, new JsonLogitechKnownDeviceStore(DevicesFile).Load());
        Assert.Equal(new[] { headphones }, new JsonBluetoothKnownDeviceStore(DevicesFile).Load());
    }

    [Fact]
    public void Save_OfOneSection_DoesNotTouchTheOther()
    {
        var mouse = MakeMouse();
        new JsonLogitechKnownDeviceStore(DevicesFile).Save(new[] { mouse });

        new JsonBluetoothKnownDeviceStore(DevicesFile).Save(new[] { MakeHeadphones() });
        new JsonBluetoothKnownDeviceStore(DevicesFile).Save(Array.Empty<BluetoothKnownDeviceRecord>());

        Assert.Equal(new[] { mouse }, new JsonLogitechKnownDeviceStore(DevicesFile).Load());
        Assert.Empty(new JsonBluetoothKnownDeviceStore(DevicesFile).Load());
    }

    [Fact]
    public void OldFormat_BareArrayOfLogitechRecords_IsReadAsLogitechSection_AndMigratedOnSave()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(DevicesFile, """
            [
              {
                "ReceiverKey": "bolt:046D:C548:fake",
                "SlotIndex": 2,
                "DeviceId": "logitech:sn:2512ZAL38168",
                "Name": "Logitech MX Master 3S",
                "Model": "B0340000",
                "DeviceType": "Mouse",
                "LastBatteryLevel": 100,
                "LastBatteryStatus": "Discharging",
                "LastUpdated": "2026-11-23T15:58:38+00:00"
              }
            ]
            """);

        var loaded = new JsonLogitechKnownDeviceStore(DevicesFile).Load();
        Assert.Single(loaded);
        Assert.Equal("logitech:sn:2512ZAL38168", loaded[0].DeviceId);

        new JsonBluetoothKnownDeviceStore(DevicesFile).Save(new[] { MakeHeadphones() });

        Assert.Equal(loaded, new JsonLogitechKnownDeviceStore(DevicesFile).Load());
        Assert.Single(new JsonBluetoothKnownDeviceStore(DevicesFile).Load());

        var content = File.ReadAllText(DevicesFile);
        Assert.Contains("\"Logitech\"", content);
        Assert.Contains("\"Bluetooth\"", content);
    }

    [Fact]
    public void CorruptedFile_LoadsEmpty_AndIsOverwrittenOnSave()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(DevicesFile, "{ not json");

        Assert.Empty(new JsonLogitechKnownDeviceStore(DevicesFile).Load());
        Assert.Empty(new JsonBluetoothKnownDeviceStore(DevicesFile).Load());

        var headphones = MakeHeadphones();
        new JsonBluetoothKnownDeviceStore(DevicesFile).Save(new[] { headphones });

        Assert.Equal(new[] { headphones }, new JsonBluetoothKnownDeviceStore(DevicesFile).Load());
    }

    private static LogitechKnownDeviceRecord MakeMouse() => new(
        ReceiverKey: "bolt:046D:C548:fake",
        SlotIndex: 0x02,
        DeviceId: "logitech:sn:2512ZAL38168",
        Name: "Logitech MX Master 3S",
        Model: "B0340000",
        DeviceType: BatteryDeviceType.Mouse,
        LastBatteryLevel: 100,
        LastBatteryStatus: BatteryStatus.Discharging,
        LastUpdated: new DateTimeOffset(2026, 11, 23, 15, 58, 38, TimeSpan.Zero));

    private static BluetoothKnownDeviceRecord MakeHeadphones() => new(
        "bluetooth:84D352157976",
        "JBL Tune 770NC",
        90,
        new DateTimeOffset(2026, 11, 23, 19, 51, 30, TimeSpan.Zero));
}
