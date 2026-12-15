using System.Windows;
using Juice.Core.Models;
using Juice.Core.Services;

namespace Juice.UI.Wpf.Settings;

public partial class SettingsWindow : Window
{
    private readonly Func<AppSettings, Task> _save;
    private readonly List<IntervalOption> _intervals = new();
    private bool _loading = true;

    public SettingsWindow(AppSettings current, Func<AppSettings, Task> save)
    {
        ArgumentNullException.ThrowIfNull(current);
        _save = save ?? throw new ArgumentNullException(nameof(save));

        InitializeComponent();
        Theme.UseDarkTitleBar(this);
        FillIntervals(current.Monitoring.RefreshIntervalSeconds);
        Load(current);
        _loading = false;
        RefreshLabels();
    }

    private void FillIntervals(int currentSeconds)
    {
        int[] presets = { 30, 60, 120, 300, 600 };
        foreach (var seconds in presets.Append(currentSeconds).Distinct().OrderBy(s => s))
        {
            _intervals.Add(new IntervalOption(seconds, DescribeInterval(seconds)));
        }

        IntervalBox.ItemsSource = _intervals;
    }

    private void Load(AppSettings settings)
    {
        IntervalBox.SelectedItem = _intervals.First(o => o.Seconds == settings.Monitoring.RefreshIntervalSeconds);
        LowSlider.Value = settings.Monitoring.LowBatteryThreshold;
        CriticalSlider.Maximum = LowSlider.Value - 1;
        CriticalSlider.Value = settings.Monitoring.CriticalBatteryThreshold;

        NotificationsEnabledBox.IsChecked = settings.Notifications.Enabled;
        NotifyLowBox.IsChecked = settings.Notifications.NotifyLowBattery;
        NotifyCriticalBox.IsChecked = settings.Notifications.NotifyCriticalBattery;

        ShowBatteryDetailsBox.IsChecked = settings.Application.ShowBatteryDetails;
        ShowNextRefreshCountdownBox.IsChecked = settings.Application.ShowNextRefreshCountdown;

        StartWithWindowsBox.IsChecked = settings.Application.StartWithWindows;
        MinimizeToTrayBox.IsChecked = settings.Application.MinimizeToTray;
        CloseToTrayBox.IsChecked = settings.Application.CloseToTray;
    }

    private AppSettings BuildSettings()
    {
        var interval = (IntervalBox.SelectedItem as IntervalOption)?.Seconds
            ?? AppSettingsValidator.MinIntervalSeconds;

        return new AppSettings
        {
            Monitoring = new MonitoringSettings
            {
                RefreshIntervalSeconds = interval,
                LowBatteryThreshold = (int)Math.Round(LowSlider.Value),
                CriticalBatteryThreshold = (int)Math.Round(CriticalSlider.Value)
            },
            Notifications = new NotificationSettings
            {
                Enabled = NotificationsEnabledBox.IsChecked == true,
                NotifyLowBattery = NotifyLowBox.IsChecked == true,
                NotifyCriticalBattery = NotifyCriticalBox.IsChecked == true
            },
            Application = new ApplicationSettings
            {
                StartWithWindows = StartWithWindowsBox.IsChecked == true,
                MinimizeToTray = MinimizeToTrayBox.IsChecked == true,
                CloseToTray = CloseToTrayBox.IsChecked == true,
                ShowBatteryDetails = ShowBatteryDetailsBox.IsChecked == true,
                ShowNextRefreshCountdown = ShowNextRefreshCountdownBox.IsChecked == true
            }
        };
    }

    private void LowSlider_OnValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading)
        {
            return;
        }

        // Critical must stay below low: the critical slider's range follows the low threshold.
        CriticalSlider.Maximum = LowSlider.Value - 1;
        if (CriticalSlider.Value > CriticalSlider.Maximum)
        {
            CriticalSlider.Value = CriticalSlider.Maximum;
        }

        RefreshLabels();
    }

    private void CriticalSlider_OnValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading)
        {
            return;
        }

        RefreshLabels();
    }

    private void RefreshLabels()
    {
        LowValueText.Text = $"{(int)Math.Round(LowSlider.Value)}%";
        CriticalValueText.Text = $"{(int)Math.Round(CriticalSlider.Value)}%";
    }

    private async void Save_OnClick(object sender, RoutedEventArgs e)
    {
        var settings = BuildSettings();

        var errors = AppSettingsValidator.Validate(settings);
        if (errors.Count > 0)
        {
            ErrorText.Text = string.Join(" ", errors);
            return;
        }

        try
        {
            await _save(settings);
            Close();
        }
        catch (Exception ex)
        {
            ErrorText.Text = $"Не удалось сохранить настройки: {ex.Message}";
        }
    }

    private void Cancel_OnClick(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private static string DescribeInterval(int seconds) => seconds switch
    {
        < 60 => $"{seconds} секунд",
        60 => "1 минута",
        120 => "2 минуты",
        300 => "5 минут",
        600 => "10 минут",
        _ => seconds % 60 == 0 ? $"{seconds / 60} мин" : $"{seconds} с"
    };

    private sealed record IntervalOption(int Seconds, string Label);
}
