using Juice.Core.Enums;
using Juice.Core.Models;
using Juice.Core.Services;

namespace Juice.Tests.Core;

public sealed class DeviceNameOverridesTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("  Рабочая мышь  ", "Рабочая мышь")]
    public void Normalize_TrimsAndTreatsBlankAsReset(string? input, string? expected)
    {
        Assert.Equal(expected, DeviceNameOverrides.Normalize(input));
    }

    [Fact]
    public void Normalize_CutsNameToMaxLength()
    {
        var result = DeviceNameOverrides.Normalize(new string('a', DeviceNameOverrides.MaxNameLength + 20));

        Assert.Equal(DeviceNameOverrides.MaxNameLength, result!.Length);
    }

    [Fact]
    public void Apply_ReplacesNameOnlyForListedDevices()
    {
        var devices = new List<DeviceBatteryInfo>
        {
            Device("mouse-a", "Logitech MX Master 3S"),
            Device("mouse-b", "Logitech G305")
        };
        var names = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["mouse-a"] = "Рабочая мышь"
        };

        var result = DeviceNameOverrides.Apply(devices, names);

        Assert.Equal("Рабочая мышь", result[0].Name);
        Assert.Equal("Logitech G305", result[1].Name);
    }

    [Fact]
    public void Apply_WithoutOverrides_ReturnsSameList()
    {
        var devices = new List<DeviceBatteryInfo> { Device("mouse-a", "Logitech MX Master 3S") };

        var result = DeviceNameOverrides.Apply(devices, new Dictionary<string, string>());

        Assert.Same(devices, result);
    }

    [Fact]
    public void Validator_DropsBlankNamesAndKeepsValidOnes()
    {
        var settings = new AppSettings
        {
            Application = new ApplicationSettings
            {
                CustomDeviceNames = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["mouse-a"] = "  Рабочая мышь  ",
                    ["mouse-b"] = "   ",
                    [" "] = "Без ключа"
                }
            }
        };

        var normalized = AppSettingsValidator.Normalize(settings);

        var names = normalized.Application.CustomDeviceNames;
        Assert.Single(names);
        Assert.Equal("Рабочая мышь", names["mouse-a"]);
    }

    private static DeviceBatteryInfo Device(string id, string name) => new()
    {
        DeviceId = id,
        Name = name,
        DeviceType = BatteryDeviceType.Mouse,
        ConnectionType = BatteryConnectionType.Bluetooth
    };
}
