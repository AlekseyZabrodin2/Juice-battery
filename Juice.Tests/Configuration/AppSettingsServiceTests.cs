using Juice.Core.Models;
using Juice.Infrastructure.Configuration;

namespace Juice.Tests.Configuration;

public sealed class AppSettingsServiceTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "juice_settings_tests", Guid.NewGuid().ToString("N"));

    private string FilePath => Path.Combine(_directory, "settings.json");

    [Fact]
    public void MissingFile_YieldsDefaults()
    {
        var service = new AppSettingsService(FilePath);

        Assert.Equal(new AppSettings(), service.Current);
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public async Task Save_ThenReload_RestoresSettings()
    {
        var first = new AppSettingsService(FilePath);
        var settings = new AppSettings
        {
            Monitoring = new MonitoringSettings { RefreshIntervalSeconds = 120, LowBatteryThreshold = 30, CriticalBatteryThreshold = 8 },
            Notifications = new NotificationSettings { Enabled = false, NotifyLowBattery = false },
            Application = new ApplicationSettings { StartWithWindows = true, MinimizeToTray = false, CloseToTray = false }
        };

        await first.SaveAsync(settings);
        var reloaded = new AppSettingsService(FilePath);

        Assert.Equal(settings, reloaded.Current);
        Assert.Equal(settings, first.Current);
    }

    [Fact]
    public async Task Save_WritesNormalizedValues()
    {
        var service = new AppSettingsService(FilePath);

        await service.SaveAsync(new AppSettings
        {
            Monitoring = new MonitoringSettings { RefreshIntervalSeconds = 2, LowBatteryThreshold = 20, CriticalBatteryThreshold = 90 }
        });

        Assert.Equal(10, service.Current.Monitoring.RefreshIntervalSeconds);
        Assert.Equal(19, service.Current.Monitoring.CriticalBatteryThreshold);
    }

    [Fact]
    public async Task Save_LeavesNoTemporaryFile()
    {
        var service = new AppSettingsService(FilePath);

        await service.SaveAsync(new AppSettings());

        Assert.True(File.Exists(FilePath));
        Assert.False(File.Exists(FilePath + ".tmp"));
    }

    [Fact]
    public void CorruptFile_YieldsDefaults_WithoutThrowing()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(FilePath, "{ this is not json");

        var service = new AppSettingsService(FilePath);

        Assert.Equal(new AppSettings(), service.Current);
    }

    [Fact]
    public void FileWithOutOfRangeValues_IsRepairedOnLoad()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(FilePath, """
            { "Monitoring": { "RefreshIntervalSeconds": 0, "LowBatteryThreshold": 15, "CriticalBatteryThreshold": 15 } }
            """);

        var service = new AppSettingsService(FilePath);

        Assert.Equal(10, service.Current.Monitoring.RefreshIntervalSeconds);
        Assert.Equal(14, service.Current.Monitoring.CriticalBatteryThreshold);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }
}
