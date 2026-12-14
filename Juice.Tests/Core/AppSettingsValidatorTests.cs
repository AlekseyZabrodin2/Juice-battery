using Juice.Core.Models;
using Juice.Core.Services;

namespace Juice.Tests.Core;

public sealed class AppSettingsValidatorTests
{
    [Fact]
    public void DefaultSettings_AreValid()
    {
        Assert.Empty(AppSettingsValidator.Validate(new AppSettings()));
    }

    [Fact]
    public void Validate_ReportsIntervalOutOfRange()
    {
        var settings = WithInterval(5);

        Assert.Single(AppSettingsValidator.Validate(settings));
    }

    [Fact]
    public void Validate_ReportsCriticalNotBelowLow()
    {
        var settings = new AppSettings
        {
            Monitoring = new MonitoringSettings { LowBatteryThreshold = 15, CriticalBatteryThreshold = 15 }
        };

        var error = Assert.Single(AppSettingsValidator.Validate(settings));
        Assert.Contains("ниже порога предупреждения", error);
    }

    [Fact]
    public void Normalize_ClampsValuesIntoRange()
    {
        var settings = new AppSettings
        {
            Monitoring = new MonitoringSettings
            {
                RefreshIntervalSeconds = 1,
                LowBatteryThreshold = 500,
                CriticalBatteryThreshold = -3
            }
        };

        var normalized = AppSettingsValidator.Normalize(settings);

        Assert.Equal(AppSettingsValidator.MinIntervalSeconds, normalized.Monitoring.RefreshIntervalSeconds);
        Assert.Equal(AppSettingsValidator.MaxThreshold, normalized.Monitoring.LowBatteryThreshold);
        Assert.Equal(AppSettingsValidator.MinThreshold, normalized.Monitoring.CriticalBatteryThreshold);
    }

    [Fact]
    public void Normalize_KeepsCriticalBelowLow()
    {
        var settings = new AppSettings
        {
            Monitoring = new MonitoringSettings { LowBatteryThreshold = 12, CriticalBatteryThreshold = 40 }
        };

        var normalized = AppSettingsValidator.Normalize(settings);

        Assert.Equal(11, normalized.Monitoring.CriticalBatteryThreshold);
        Assert.Empty(AppSettingsValidator.Validate(normalized));
    }

    [Fact]
    public void Normalize_LeavesValidSettingsUnchanged()
    {
        var settings = new AppSettings
        {
            Monitoring = new MonitoringSettings { RefreshIntervalSeconds = 120, LowBatteryThreshold = 25, CriticalBatteryThreshold = 5 },
            Application = new ApplicationSettings { StartWithWindows = true, CloseToTray = false }
        };

        Assert.Equal(settings, AppSettingsValidator.Normalize(settings));
    }

    private static AppSettings WithInterval(int seconds) => new()
    {
        Monitoring = new MonitoringSettings { RefreshIntervalSeconds = seconds }
    };
}
