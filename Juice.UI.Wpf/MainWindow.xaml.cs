using System.ComponentModel;
using System.Windows;
using Juice.Core.Interfaces;
using Juice.Core.Models;
using Juice.Core.Services;
using Juice.UI.Wpf.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace Juice.UI.Wpf;

public partial class MainWindow : Window
{
    private readonly IBatteryMonitorService _monitor;
    private readonly MainViewModel _viewModel;

    public MainWindow()
    {
        InitializeComponent();
        Theme.UseDarkTitleBar(this);

        _monitor = App.Services.GetRequiredService<IBatteryMonitorService>();
        _viewModel = new MainViewModel(
            _monitor,
            ((App)Application.Current).SettingsService.Current.Application);
        DataContext = _viewModel;

        _monitor.SnapshotChanged += Monitor_OnSnapshotChanged;
    }

    /// <summary>Applies card display toggles after settings are saved.</summary>
    public void ApplyDisplaySettings(ApplicationSettings settings) =>
        _viewModel.ApplyDisplaySettings(settings);

    /// <summary>Shows the window again after it was hidden to the tray.</summary>
    public void ShowFromTray()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private void SettingsButton_OnClick(object sender, RoutedEventArgs e)
    {
        ((App)Application.Current).OpenSettings();
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);

        // Minimising goes to the tray when the setting is on; the window comes back in its normal state.
        if (WindowState == WindowState.Minimized && ((App)Application.Current).SettingsService.Current.Application.MinimizeToTray)
        {
            Hide();
            WindowState = WindowState.Normal;
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // With CloseToTray on, closing hides the window. Otherwise the window closes and the app exits
        // (ShutdownMode is set to OnMainWindowClose in App.ApplySettingsAsync).
        if (!App.IsShuttingDown && ((App)Application.Current).SettingsService.Current.Application.CloseToTray)
        {
            e.Cancel = true;
            Hide();
        }

        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _monitor.SnapshotChanged -= Monitor_OnSnapshotChanged;
        _viewModel.Dispose();
        base.OnClosed(e);
    }

    private void Monitor_OnSnapshotChanged(object? sender, BatterySnapshot snapshot)
    {
        // Raised on a background thread.
        _ = Dispatcher.InvokeAsync(() =>
        {
            // Same thresholds as the tray icons, so card and tray colors always agree.
            var settings = ((App)Application.Current).SettingsService.Current;
            var monitoring = settings.Monitoring;
            var named = snapshot with
            {
                Devices = DeviceNameOverrides.Apply(snapshot.Devices, settings.Application.CustomDeviceNames)
            };
            _viewModel.ApplySnapshot(named, monitoring.LowBatteryThreshold, monitoring.CriticalBatteryThreshold);
        });
    }
}
