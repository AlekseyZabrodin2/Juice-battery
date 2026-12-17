using System.Collections.ObjectModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Juice.Core.Interfaces;
using Juice.Core.Models;

namespace Juice.UI.Wpf.ViewModels;

public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly IBatteryMonitorService _monitor;
    private readonly DispatcherTimer _countdownTimer;
    private DateTimeOffset _nextRefreshAt;

    public MainViewModel(IBatteryMonitorService monitor, ApplicationSettings? displaySettings = null)
    {
        ArgumentNullException.ThrowIfNull(monitor);
        _monitor = monitor;
        RefreshCommand = new AsyncRelayCommand(() => _monitor.RefreshAsync());
        RefreshDeviceCommand = new AsyncRelayCommand<string>(deviceId =>
            string.IsNullOrWhiteSpace(deviceId)
                ? Task.CompletedTask
                : _monitor.RefreshDeviceAsync(deviceId));

        _countdownTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _countdownTimer.Tick += (_, _) => UpdateCountdown();

        ApplyDisplaySettings(displaySettings ?? new ApplicationSettings());
    }

    public ObservableCollection<DeviceCardViewModel> Devices { get; } = new();

    public IAsyncRelayCommand RefreshCommand { get; }

    public IAsyncRelayCommand RefreshDeviceCommand { get; }

    [ObservableProperty]
    private bool _hasNoDevices = true;

    [ObservableProperty]
    private bool _showBatteryDetails = true;

    [ObservableProperty]
    private bool _showNextRefreshCountdown = true;

    /// <summary>Applies card display toggles from settings. Must be called on the UI thread.</summary>
    public void ApplyDisplaySettings(ApplicationSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ShowBatteryDetails = settings.ShowBatteryDetails;
        ShowNextRefreshCountdown = settings.ShowNextRefreshCountdown;

        if (ShowNextRefreshCountdown)
        {
            _countdownTimer.Start();
            UpdateCountdown();
        }
        else
        {
            _countdownTimer.Stop();
            foreach (var card in Devices)
            {
                card.SetNextRefresh(string.Empty);
            }
        }
    }

    /// <summary>Applies a monitoring snapshot. Must be called on the UI thread.</summary>
    public void ApplySnapshot(BatterySnapshot snapshot, int lowThreshold, int criticalThreshold)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var devices = snapshot.Devices;

        var present = devices.Select(d => d.DeviceId).ToHashSet(StringComparer.Ordinal);
        for (var i = Devices.Count - 1; i >= 0; i--)
        {
            if (!present.Contains(Devices[i].DeviceId))
            {
                Devices.RemoveAt(i);
            }
        }

        foreach (var device in devices)
        {
            var card = Devices.FirstOrDefault(c => c.DeviceId == device.DeviceId);
            if (card is null)
            {
                card = new DeviceCardViewModel();
                Devices.Add(card);
            }

            card.Update(device, lowThreshold, criticalThreshold);
        }

        HasNoDevices = Devices.Count == 0;
        _nextRefreshAt = snapshot.Timestamp + _monitor.Interval;
        UpdateCountdown();
    }

    public void Dispose()
    {
        _countdownTimer.Stop();
    }

    private void UpdateCountdown()
    {
        var remaining = _nextRefreshAt - DateTimeOffset.UtcNow;
        string text;
        if (_nextRefreshAt == default)
        {
            text = string.Empty;
        }
        else if (remaining <= TimeSpan.Zero)
        {
            text = "Обновится через: 0:00";
        }
        else
        {
            var totalSeconds = (int)Math.Ceiling(remaining.TotalSeconds);
            var minutes = totalSeconds / 60;
            var seconds = totalSeconds % 60;
            text = $"Обновится через: {minutes}:{seconds:D2}";
        }

        foreach (var card in Devices)
        {
            card.SetNextRefresh(text);
        }
    }
}
