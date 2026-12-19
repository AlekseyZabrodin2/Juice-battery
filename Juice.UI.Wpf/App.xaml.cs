using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Juice.Core.Enums;
using Juice.Core.Interfaces;
using Juice.Core.Models;
using Juice.Core.Services;
using Juice.Infrastructure;
using Juice.Infrastructure.Bluetooth;
using Juice.Infrastructure.Configuration;
using Juice.Infrastructure.Logitech;
using Juice.Infrastructure.Windows;
using Juice.UI.Wpf.Diagnostics;
using Juice.UI.Wpf.Logging;
using Juice.UI.Wpf.Notifications;
using Juice.UI.Wpf.Settings;
using Juice.UI.Wpf.Tray;
using Juice.UI.Wpf.Updates;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NLog;
using NLog.Extensions.Logging;
using Velopack;

namespace Juice.UI.Wpf;

public partial class App : Application
{
    /// <summary>
    /// Devices remembered between runs: Logitech and Bluetooth sections (%LocalAppData%\Juice\devices.json).
    /// </summary>
    public static string KnownDevicesFilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Juice",
        "devices.json");

    /// <summary>User settings (%LocalAppData%\Juice\settings.json).</summary>
    public static string SettingsFilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Juice",
        "settings.json");

    /// <summary>Rolling log files (%LocalAppData%\Juice\logs).</summary>
    public static string LogsDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Juice",
        "logs");

    /// <summary>Composition root for the monitoring stack. Null in headless diagnostic modes.</summary>
    public static IServiceProvider Services { get; private set; } = null!;

    /// <summary>True once the user chose Exit; closing the window then really closes the app.</summary>
    public static bool IsShuttingDown { get; private set; }

    /// <summary>Settings in effect. Null in headless diagnostic modes.</summary>
    public ISettingsService SettingsService { get; private set; } = null!;

    private volatile BatteryAlertPolicy _alertPolicy = new();
    private readonly NotificationSoundPlayer _soundPlayer = new();
    private AppUpdateService _updates = null!;
    private DispatcherTimer? _updateTimer;
    private bool _checkingUpdates;
    private TrayController? _tray;
    private IBatteryMonitorService? _monitor;
    private IStartupRegistration? _startup;
    private SettingsWindow? _settingsWindow;
    private SingleInstance? _singleInstance;

    protected override async void OnStartup(StartupEventArgs e)
    {
        // VelopackApp.Build().Run() already ran in Program.Main, before this point.
        _updates = new AppUpdateService();

        base.OnStartup(e);

        var diagOutIndex = Array.FindIndex(
            e.Args,
            arg => string.Equals(arg, "--diag-out", StringComparison.OrdinalIgnoreCase));

        var diagBtIndex = Array.FindIndex(
            e.Args,
            arg => string.Equals(arg, "--diag-bt", StringComparison.OrdinalIgnoreCase));

        if (diagBtIndex >= 0 && diagBtIndex + 1 < e.Args.Length)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var btOutputPath = e.Args[diagBtIndex + 1];
            try
            {
                await RunBluetoothDiagnosticsAsync(btOutputPath);
            }
            catch (Exception ex)
            {
                await File.WriteAllTextAsync(btOutputPath, ex.ToString(), Encoding.UTF8);
            }

            Shutdown(0);
            return;
        }

        if (diagOutIndex >= 0 && diagOutIndex + 1 < e.Args.Length)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var outputPath = e.Args[diagOutIndex + 1];
            try
            {
                await RunHeadlessDiagnosticsAsync(outputPath);
            }
            catch (Exception ex)
            {
                await File.WriteAllTextAsync(outputPath, ex.ToString(), Encoding.UTF8);
            }

            Shutdown(0);
            return;
        }

        // Only one copy runs per session. A second launch shows the running window and exits.
        var singleInstance = SingleInstance.TryAcquire();
        if (singleInstance is null)
        {
            SingleInstance.SignalRunningInstance();
            Shutdown(0);
            return;
        }
        _singleInstance = singleInstance;

        NLogSetup.Configure(LogsDirectory);

        var settingsLogger = Microsoft.Extensions.Logging.LoggerFactory
            .Create(builder => builder.AddNLog())
            .CreateLogger<AppSettingsService>();
        SettingsService = new AppSettingsService(SettingsFilePath, settingsLogger);
        var settings = SettingsService.Current;

        var services = new ServiceCollection();
        services.AddLogging(builder =>
        {
            builder.ClearProviders();
            builder.SetMinimumLevel(Microsoft.Extensions.Logging.LogLevel.Debug);
            builder.AddNLog();
        });
        services.AddSingleton(SettingsService);
        services.AddJuiceMonitoring(
            KnownDevicesFilePath,
            TimeSpan.FromSeconds(settings.Monitoring.RefreshIntervalSeconds));
        Services = services.BuildServiceProvider();

        _monitor = Services.GetRequiredService<IBatteryMonitorService>();
        _monitor.SnapshotChanged += OnSnapshotForAlerts;

        _startup = new RegistryStartupRegistration(
            Environment.ProcessPath ?? throw new InvalidOperationException("Process path is unavailable."));

        _alertPolicy = CreatePolicy(settings);

        // The app lives in the tray. CloseToTray keeps it running when the window closes;
        // otherwise closing the window exits the app.
        ShutdownMode = settings.Application.CloseToTray
            ? ShutdownMode.OnExplicitShutdown
            : ShutdownMode.OnMainWindowClose;

        // Started by autostart with --tray: no window on login, only the tray icon.
        var startHidden = e.Args.Any(arg =>
            string.Equals(arg, RegistryStartupRegistration.TrayArgument, StringComparison.OrdinalIgnoreCase));

        var window = new MainWindow();
        MainWindow = window;
        if (!startHidden)
        {
            window.Show();
        }

        // A second launch (for example, double-click on the desktop shortcut) brings this window up.
        _singleInstance?.StartListening(() => Dispatcher.InvokeAsync(window.ShowFromTray));

        try
        {
            _tray = new TrayController(
                openWindow: window.ShowFromTray,
                refresh: RefreshFromTray,
                openSettings: OpenSettings,
                exit: ExitFromTray,
                notificationsEnabled: settings.Notifications.Enabled,
                notificationsToggled: OnNotificationsToggled,
                deviceIconToggled: OnDeviceIconToggled,
                devicePercentageToggled: OnDevicePercentageToggled,
                deviceRenamed: OnDeviceRenamed,
                flyoutEnabled: settings.Application.ShowTrayFlyout,
                savedFlyoutPosition: settings.Application.PinnedFlyoutPosition,
                flyoutMoved: OnFlyoutMoved);
        }
        catch (Exception ex)
        {
            // Without a tray icon the window still works; the failure is logged, not fatal.
            LogManager.GetCurrentClassLogger().Error(ex, "Tray icon could not be created");
        }

        _monitor.Start();
        StartUpdateSchedule();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _updateTimer?.Stop();
        if (_monitor is not null)
        {
            // Bounded wait: the monitor loop honours cancellation, but the UI thread must not hang on exit.
            _monitor.StopAsync().Wait(TimeSpan.FromSeconds(3));
        }

        _tray?.Dispose();
        _singleInstance?.Dispose();
        LogManager.Shutdown();

        base.OnExit(e);
    }

    /// <summary>Opens the settings window, or brings the open one to the front.</summary>
    public void OpenSettings()
    {
        if (_settingsWindow is not null)
        {
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(
            SettingsService.Current,
            SaveSettingsAsync,
            _updates,
            DownloadAndRestartAsync);
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    /// <summary>Persists the settings and applies them to the running app.</summary>
    public async Task SaveSettingsAsync(AppSettings settings)
    {
        await SettingsService.SaveAsync(settings);
        await ApplySettingsAsync(SettingsService.Current);
    }

    private async Task ApplySettingsAsync(AppSettings settings)
    {
        _alertPolicy = CreatePolicy(settings);

        ShutdownMode = settings.Application.CloseToTray
            ? ShutdownMode.OnExplicitShutdown
            : ShutdownMode.OnMainWindowClose;

        _tray?.SetNotificationsEnabled(settings.Notifications.Enabled);
        _tray?.SetFlyoutEnabled(settings.Application.ShowTrayFlyout);
        _tray?.SetDeviceIconVisibility(settings.Application.TrayDeviceIcons ?? new TrayDeviceIconSettings());

        if (_monitor is not null)
        {
            await _monitor.SetIntervalAsync(TimeSpan.FromSeconds(settings.Monitoring.RefreshIntervalSeconds));
        }

        try
        {
            _startup?.SetEnabled(settings.Application.StartWithWindows);
        }
        catch (Exception ex)
        {
            LogManager.GetCurrentClassLogger().Error(ex, "Could not update the autostart entry");
        }

        if (MainWindow is MainWindow mainWindow)
        {
            mainWindow.ApplyDisplaySettings(settings.Application);
        }

        ApplyUpdateSchedule(settings.Application.AutoCheckUpdates);
    }

    private static BatteryAlertPolicy CreatePolicy(AppSettings settings) => new(
        settings.Monitoring.LowBatteryThreshold,
        settings.Monitoring.CriticalBatteryThreshold);

    private async void RefreshFromTray()
    {
        if (_monitor is null)
        {
            return;
        }

        try
        {
            await _monitor.RefreshAsync();
        }
        catch (Exception ex)
        {
            LogManager.GetCurrentClassLogger().Error(ex, "Manual refresh from tray failed");
        }
    }

    private async void OnNotificationsToggled(bool enabled)
    {
        var current = SettingsService.Current;
        try
        {
            await SaveSettingsAsync(current with
            {
                Notifications = current.Notifications with { Enabled = enabled }
            });
        }
        catch (Exception ex)
        {
            LogManager.GetCurrentClassLogger().Error(ex, "Could not save the notifications switch");
        }
    }

    private async void OnDeviceIconToggled(string deviceId, bool visible)
    {
        var current = SettingsService.Current;
        try
        {
            await SaveSettingsAsync(current with
            {
                Application = current.Application with
                {
                    TrayDeviceIcons = current.Application.TrayDeviceIcons.WithDeviceVisible(deviceId, visible)
                }
            });
        }
        catch (Exception ex)
        {
            LogManager.GetCurrentClassLogger().Error(ex, "Could not save tray device icon visibility");
        }
    }

    private async void OnDevicePercentageToggled(string deviceId, bool showPercentage)
    {
        var current = SettingsService.Current;
        try
        {
            await SaveSettingsAsync(current with
            {
                Application = current.Application with
                {
                    TrayDeviceIcons = current.Application.TrayDeviceIcons.WithDevicePercentage(deviceId, showPercentage)
                }
            });
        }
        catch (Exception ex)
        {
            LogManager.GetCurrentClassLogger().Error(ex, "Could not save tray device percentage mode");
        }
    }

    /// <summary>Remembers where the user dragged the pinned tray panel (physical pixels).</summary>
    private async void OnFlyoutMoved(PinnedFlyoutPosition position)
    {
        var current = SettingsService.Current;
        try
        {
            await SaveSettingsAsync(current with
            {
                Application = current.Application with { PinnedFlyoutPosition = position }
            });
        }
        catch (Exception ex)
        {
            LogManager.GetCurrentClassLogger().Error(ex, "Could not save the tray panel position");
        }
    }

    /// <summary>Saves a custom device name (or removes it when <paramref name="name"/> is null) and refreshes the devices.</summary>
    private async void OnDeviceRenamed(string deviceId, string? name)
    {
        var current = SettingsService.Current;
        var names = new Dictionary<string, string>(current.Application.CustomDeviceNames, StringComparer.Ordinal);
        if (name is null)
        {
            names.Remove(deviceId);
        }
        else
        {
            names[deviceId] = name;
        }

        try
        {
            await SaveSettingsAsync(current with
            {
                Application = current.Application with { CustomDeviceNames = names }
            });
        }
        catch (Exception ex)
        {
            LogManager.GetCurrentClassLogger().Error(ex, "Could not save the custom device name");
            return;
        }

        // Pick up the new name right away instead of waiting for the next poll.
        RefreshFromTray();
    }

    private void StartUpdateSchedule()
    {
        if (!_updates.IsInstalled || !SettingsService.Current.Application.AutoCheckUpdates)
        {
            return;
        }

        _ = CheckUpdatesOnStartupAsync();
        ApplyUpdateSchedule(enabled: true);
    }

    private void ApplyUpdateSchedule(bool enabled)
    {
        if (!_updates.IsInstalled || !enabled)
        {
            _updateTimer?.Stop();
            _updateTimer = null;
            return;
        }

        if (_updateTimer is not null)
        {
            return;
        }

        _updateTimer = new DispatcherTimer { Interval = TimeSpan.FromHours(24) };
        _updateTimer.Tick += async (_, _) => await CheckForUpdatesInBackgroundAsync();
        _updateTimer.Start();
    }

    private async Task CheckUpdatesOnStartupAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(10));
        await CheckForUpdatesInBackgroundAsync();
    }

    private async Task CheckForUpdatesInBackgroundAsync()
    {
        if (_checkingUpdates || !_updates.IsInstalled)
        {
            return;
        }

        _checkingUpdates = true;
        try
        {
            var update = await _updates.CheckForUpdatesAsync();
            if (update is null)
            {
                return;
            }

            var newVersion = update.TargetFullRelease.Version.ToString();
            _tray?.ShowNotification(
                "Доступно обновление Juice",
                $"Вышла версия {newVersion}. Откройте «Настройки» → «О программе».",
                critical: false);
        }
        catch (Exception ex)
        {
            LogManager.GetCurrentClassLogger().Error(ex, "Background update check failed");
        }
        finally
        {
            _checkingUpdates = false;
        }
    }

    private async Task DownloadAndRestartAsync(UpdateInfo update, Action<int> progress)
    {
        await _updates.DownloadUpdatesAsync(update, progress);

        // Release SingleInstance and tray icons before Update.exe restarts the new version.
        IsShuttingDown = true;
        _updateTimer?.Stop();
        _singleInstance?.Dispose();
        _singleInstance = null;
        _tray?.Dispose();
        _tray = null;
        if (_monitor is not null)
        {
            await _monitor.StopAsync();
        }

        _updates.ApplyAndRestart(update);
    }

    private void ExitFromTray()
    {
        IsShuttingDown = true;
        Shutdown();
    }

    private void OnSnapshotForAlerts(object? sender, BatterySnapshot snapshot)
    {
        // Runs on the monitor thread. The policy keeps state across cycles, so it is evaluated even when
        // notifications are turned off; turning them on again does not replay old alerts.
        // Custom names are applied here, so alerts, tray and flyout all show the same name.
        var devices = DeviceNameOverrides.Apply(
            snapshot.Devices,
            SettingsService.Current.Application.CustomDeviceNames);
        var alerts = _alertPolicy.Evaluate(devices);

        _ = Dispatcher.InvokeAsync(() =>
        {
            var settings = SettingsService.Current;
            var monitoring = settings.Monitoring;
            _tray?.UpdateToolTip(
                devices,
                monitoring.LowBatteryThreshold,
                monitoring.CriticalBatteryThreshold,
                settings.Application.TrayDeviceIcons);

            if (alerts.Count == 0 || _tray is null || !_tray.NotificationsEnabled)
            {
                return;
            }

            var preferences = SettingsService.Current.Notifications;
            foreach (var alert in alerts)
            {
                var critical = alert.Level == BatteryAlertLevel.Critical;
                if (critical ? !preferences.NotifyCriticalBattery : !preferences.NotifyLowBattery)
                {
                    continue;
                }

                _tray.ShowNotification(
                    critical ? "Критически низкий заряд" : "Низкий заряд",
                    $"{alert.DeviceName}: {alert.BatteryLevel}%",
                    critical);
                _soundPlayer.Play(preferences, critical);
            }
        });
    }

    private static async Task RunBluetoothDiagnosticsAsync(string outputPath)
    {
        var source = new SetupApiBluetoothPnpSource();
        var provider = new BluetoothBatteryProvider(source);

        var nodes = source.EnumerateNodes();
        var devices = await provider.GetDevicesAsync();

        var text = BluetoothDiagnosticFormatter.Format(DateTimeOffset.UtcNow, nodes, devices);

        var directory = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await File.WriteAllTextAsync(outputPath, text, Encoding.UTF8);
    }

    private static async Task RunHeadlessDiagnosticsAsync(string outputPath)
    {
        var logs = new List<string>();
        using var loggerFactory = new UiDiagnosticLoggerFactory(line =>
        {
            lock (logs)
            {
                logs.Add(line);
            }
        });

        var scanner = new LogitechReceiverScanner(
            loggerFactory.CreateLogger<LogitechReceiverScanner>(),
            loggerFactory);

        var provider = new LogitechBatteryProvider(
            scanner,
            loggerFactory.CreateLogger<LogitechBatteryProvider>(),
            knownDeviceStore: new JsonLogitechKnownDeviceStore(KnownDevicesFilePath));

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var report = await provider.RunDiagnosticsAsync(cts.Token);

        var sb = new StringBuilder();
        sb.AppendLine(LogitechDiagnosticFormatter.FormatReport(report));
        sb.AppendLine("=== Лог выполнения ===");
        lock (logs)
        {
            foreach (var l in logs)
            {
                sb.AppendLine(l);
            }
        }

        var directory = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await File.WriteAllTextAsync(outputPath, sb.ToString(), Encoding.UTF8);
    }
}
