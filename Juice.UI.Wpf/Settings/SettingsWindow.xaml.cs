using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Juice.Core.Enums;
using Juice.Core.Models;
using Juice.Core.Services;
using Juice.UI.Wpf.Notifications;
using Juice.UI.Wpf.Tray;
using Juice.UI.Wpf.Updates;
using Microsoft.Win32;
using Velopack;

namespace Juice.UI.Wpf.Settings;

public partial class SettingsWindow : Window
{
    private readonly Func<AppSettings, Task> _save;
    private readonly AppUpdateService _updates;
    private readonly Func<UpdateInfo, Action<int>, Task> _installUpdate;
    private readonly List<IntervalOption> _intervals = new();
    private UpdateInfo? _pendingUpdate;
    private readonly IReadOnlyList<NotificationSoundCatalog.SoundChoiceItem> _soundChoices =
        NotificationSoundCatalog.BuildChoices();
    private readonly NotificationSoundPlayer _soundPlayer = new();
    private bool _loading = true;
    private string? _lowCustomPath;
    private string? _criticalCustomPath;
    private IReadOnlyList<string> _hiddenTrayDeviceIds = Array.Empty<string>();
    private IReadOnlyList<string> _percentageTrayDeviceIds = Array.Empty<string>();

    private readonly DispatcherTimer _blinkPreviewTimer = new();
    private ImageSource? _previewGlyph;
    private ImageSource? _previewPercent;
    private bool _previewShowDigits;

    public SettingsWindow(
        AppSettings current,
        Func<AppSettings, Task> save,
        AppUpdateService updates,
        Func<UpdateInfo, Action<int>, Task> installUpdate)
    {
        ArgumentNullException.ThrowIfNull(current);
        _save = save ?? throw new ArgumentNullException(nameof(save));
        _updates = updates ?? throw new ArgumentNullException(nameof(updates));
        _installUpdate = installUpdate ?? throw new ArgumentNullException(nameof(installUpdate));

        InitializeComponent();
        Theme.UseDarkTitleBar(this);
        VersionText.Text = $"Версия {_updates.CurrentVersion}";
        var dataFolder = Path.GetDirectoryName(App.SettingsFilePath) ?? string.Empty;
        DataFolderText.Text = $"Настройки, список устройств и журнал работы хранятся в папке {dataFolder}.";
        FillIntervals(current.Monitoring.RefreshIntervalSeconds);
        FillSoundBoxes();
        Load(current);
        _loading = false;
        RefreshLabels();
        RefreshNotificationUi();
        InitBlinkPreview();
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

    private void FillSoundBoxes()
    {
        LowSoundBox.ItemsSource = _soundChoices;
        CriticalSoundBox.ItemsSource = _soundChoices;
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
        SoundEnabledBox.IsChecked = settings.Notifications.SoundEnabled;

        var low = settings.Notifications.LowBatterySound ?? new NotificationSoundSettings();
        var critical = settings.Notifications.CriticalBatterySound ?? new NotificationSoundSettings();
        _lowCustomPath = low.CustomPath;
        _criticalCustomPath = critical.CustomPath;
        SelectSound(LowSoundBox, low);
        SelectSound(CriticalSoundBox, critical);

        ShowBatteryDetailsBox.IsChecked = settings.Application.ShowBatteryDetails;
        ShowNextRefreshCountdownBox.IsChecked = settings.Application.ShowNextRefreshCountdown;

        var trayIcons = settings.Application.TrayDeviceIcons ?? new TrayDeviceIconSettings();
        TrayIconMouseBox.IsChecked = trayIcons.Mouse;
        TrayIconKeyboardBox.IsChecked = trayIcons.Keyboard;
        TrayIconHeadphonesBox.IsChecked = trayIcons.Headphones;
        TrayIconOtherBox.IsChecked = trayIcons.Other;
        _hiddenTrayDeviceIds = trayIcons.HiddenDeviceIds;
        _percentageTrayDeviceIds = trayIcons.PercentageDeviceIds;
        BlinkIntervalSlider.Value = Math.Clamp(Math.Round(trayIcons.BlinkIntervalSeconds * 2) / 2.0, 1, 10);
        RefreshBlinkLabel();
        AlwaysBlinkPercentageBox.IsChecked = trayIcons.AlwaysBlinkPercentage;
        HideOfflineDevicesBox.IsChecked = trayIcons.HideOfflineDevices;
        ShowTrayFlyoutBox.IsChecked = settings.Application.ShowTrayFlyout;
        AutoCheckUpdatesBox.IsChecked = settings.Application.AutoCheckUpdates;
        RefreshAutoUpdateLabel();

        StartWithWindowsBox.IsChecked = settings.Application.StartWithWindows;
        MinimizeToTrayBox.IsChecked = settings.Application.MinimizeToTray;
        CloseToTrayBox.IsChecked = settings.Application.CloseToTray;
    }

    private void SelectSound(ComboBox box, NotificationSoundSettings settings)
    {
        var id = NotificationSoundCatalog.ToChoiceId(settings);
        box.SelectedItem = _soundChoices.FirstOrDefault(item => item.Id == id)
            ?? _soundChoices.First(item => item.Id == "sys-exclamation");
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
                NotifyCriticalBattery = NotifyCriticalBox.IsChecked == true,
                SoundEnabled = SoundEnabledBox.IsChecked == true,
                LowBatterySound = NotificationSoundCatalog.FromChoice(
                    LowSoundBox.SelectedItem as NotificationSoundCatalog.SoundChoiceItem,
                    _lowCustomPath),
                CriticalBatterySound = NotificationSoundCatalog.FromChoice(
                    CriticalSoundBox.SelectedItem as NotificationSoundCatalog.SoundChoiceItem,
                    _criticalCustomPath)
            },
            Application = new ApplicationSettings
            {
                StartWithWindows = StartWithWindowsBox.IsChecked == true,
                MinimizeToTray = MinimizeToTrayBox.IsChecked == true,
                CloseToTray = CloseToTrayBox.IsChecked == true,
                ShowBatteryDetails = ShowBatteryDetailsBox.IsChecked == true,
                ShowNextRefreshCountdown = ShowNextRefreshCountdownBox.IsChecked == true,
                AutoCheckUpdates = AutoCheckUpdatesBox.IsChecked == true,
                ShowTrayFlyout = ShowTrayFlyoutBox.IsChecked == true,
                TrayDeviceIcons = new TrayDeviceIconSettings
                {
                    Mouse = TrayIconMouseBox.IsChecked == true,
                    Keyboard = TrayIconKeyboardBox.IsChecked == true,
                    Headphones = TrayIconHeadphonesBox.IsChecked == true,
                    Other = TrayIconOtherBox.IsChecked == true,
                    HiddenDeviceIds = _hiddenTrayDeviceIds,
                    PercentageDeviceIds = _percentageTrayDeviceIds,
                    BlinkIntervalSeconds = Math.Round(BlinkIntervalSlider.Value, 1),
                    AlwaysBlinkPercentage = AlwaysBlinkPercentageBox.IsChecked == true,
                    HideOfflineDevices = HideOfflineDevicesBox.IsChecked == true
                },
                // Names are changed from the tray menu, not here: keep whatever is saved right now.
                CustomDeviceNames = ((App)Application.Current).SettingsService.Current.Application.CustomDeviceNames,
                // Panel position is changed by dragging the panel, not here: keep the saved value.
                PinnedFlyoutPosition = ((App)Application.Current).SettingsService.Current.Application.PinnedFlyoutPosition
            }
        };
    }

    private void LowSlider_OnValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading)
        {
            return;
        }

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

    private void NotificationsEnabledBox_OnChanged(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        RefreshNotificationUi();
    }

    private void SoundEnabledBox_OnChanged(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        RefreshNotificationUi();
    }

    private void LowSoundBox_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        RefreshNotificationUi();
    }

    private void CriticalSoundBox_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        RefreshNotificationUi();
    }

    private void LowSoundBrowse_OnClick(object sender, RoutedEventArgs e)
    {
        if (TryPickWaveFile(out var path))
        {
            _lowCustomPath = path;
            LowSoundBox.SelectedItem = _soundChoices.First(item => item.Id == "custom");
            RefreshNotificationUi();
        }
    }

    private void CriticalSoundBrowse_OnClick(object sender, RoutedEventArgs e)
    {
        if (TryPickWaveFile(out var path))
        {
            _criticalCustomPath = path;
            CriticalSoundBox.SelectedItem = _soundChoices.First(item => item.Id == "custom");
            RefreshNotificationUi();
        }
    }

    private void LowSoundPreview_OnClick(object sender, RoutedEventArgs e)
    {
        var settings = NotificationSoundCatalog.FromChoice(
            LowSoundBox.SelectedItem as NotificationSoundCatalog.SoundChoiceItem,
            _lowCustomPath);
        SetError(SoundErrorText, _soundPlayer.Preview(settings, critical: false));
    }

    private void CriticalSoundPreview_OnClick(object sender, RoutedEventArgs e)
    {
        var settings = NotificationSoundCatalog.FromChoice(
            CriticalSoundBox.SelectedItem as NotificationSoundCatalog.SoundChoiceItem,
            _criticalCustomPath);
        SetError(SoundErrorText, _soundPlayer.Preview(settings, critical: true));
    }

    private void RefreshLabels()
    {
        LowValueText.Text = $"{(int)Math.Round(LowSlider.Value)}%";
        CriticalValueText.Text = $"{(int)Math.Round(CriticalSlider.Value)}%";
    }

    private void RefreshNotificationUi()
    {
        var notificationsOn = NotificationsEnabledBox.IsChecked == true;
        var soundOn = SoundEnabledBox.IsChecked == true;
        var soundOptionsOn = notificationsOn && soundOn;

        NotifyLowBox.IsEnabled = notificationsOn;
        NotifyCriticalBox.IsEnabled = notificationsOn;
        SoundEnabledBox.IsEnabled = notificationsOn;

        NotificationsLabelText.Text = notificationsOn
            ? "Уведомления включены"
            : "Уведомления выключены";

        SoundBellMuteSlash.Visibility = soundOn ? Visibility.Collapsed : Visibility.Visible;
        SoundLabelText.Text = soundOn ? "Звук уведомлений" : "Без звука";
        SoundBellIcon.Opacity = notificationsOn ? 1.0 : 0.45;

        SoundOptionsPanel.IsEnabled = soundOptionsOn;
        SoundOptionsPanel.Opacity = soundOptionsOn ? 1.0 : 0.45;

        var lowCustom = (LowSoundBox.SelectedItem as NotificationSoundCatalog.SoundChoiceItem)?.Id == "custom";
        var criticalCustom = (CriticalSoundBox.SelectedItem as NotificationSoundCatalog.SoundChoiceItem)?.Id == "custom";

        LowSoundBrowseButton.IsEnabled = soundOptionsOn && lowCustom;
        CriticalSoundBrowseButton.IsEnabled = soundOptionsOn && criticalCustom;

        LowSoundPathText.Text = lowCustom
            ? (string.IsNullOrWhiteSpace(_lowCustomPath) ? "Файл не выбран" : _lowCustomPath)
            : string.Empty;
        CriticalSoundPathText.Text = criticalCustom
            ? (string.IsNullOrWhiteSpace(_criticalCustomPath) ? "Файл не выбран" : _criticalCustomPath)
            : string.Empty;
    }

    private static bool TryPickWaveFile(out string path)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Звук WAV (*.wav)|*.wav|Все файлы (*.*)|*.*",
            CheckFileExists = true,
            Title = "Выберите звуковой файл"
        };

        if (dialog.ShowDialog() == true)
        {
            path = dialog.FileName;
            return true;
        }

        path = string.Empty;
        return false;
    }

    private async void Save_OnClick(object sender, RoutedEventArgs e)
    {
        var settings = BuildSettings();

        var errors = AppSettingsValidator.Validate(settings);
        if (errors.Count > 0)
        {
            SetError(ErrorText, string.Join(" ", errors));
            return;
        }

        SetError(ErrorText, null);
        try
        {
            await _save(settings);
            Close();
        }
        catch (Exception ex)
        {
            SetError(ErrorText, $"Не удалось сохранить настройки: {ex.Message}");
        }
    }

    private void InitBlinkPreview()
    {
        _previewGlyph = TrayIconFactory.CreateDeviceTypePreview(
            BatteryDeviceType.Mouse,
            batteryLevel: 18,
            DeviceConnectionState.Connected,
            lowThreshold: 20,
            criticalThreshold: 10);
        _previewPercent = TrayIconFactory.CreateBatteryPercentagePreview(
            batteryLevel: 18,
            DeviceConnectionState.Connected,
            lowThreshold: 20,
            criticalThreshold: 10);

        BlinkPreviewImage.Source = _previewGlyph;
        _blinkPreviewTimer.Tick += (_, _) =>
        {
            _previewShowDigits = !_previewShowDigits;
            BlinkPreviewImage.Source = _previewShowDigits ? _previewPercent : _previewGlyph;
        };
        Closed += (_, _) => _blinkPreviewTimer.Stop();
        RestartBlinkPreview();
    }

    private void BlinkIntervalSlider_OnValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading)
        {
            return;
        }

        RefreshBlinkLabel();
        RestartBlinkPreview();
    }

    private void RefreshBlinkLabel()
    {
        var seconds = Math.Round(BlinkIntervalSlider.Value, 1);
        BlinkIntervalValueText.Text = $"{seconds:0.#} с";
    }

    private void RestartBlinkPreview()
    {
        var seconds = Math.Clamp(Math.Round(BlinkIntervalSlider.Value, 1), 1, 10);
        _blinkPreviewTimer.Stop();
        _previewShowDigits = false;
        BlinkPreviewImage.Source = _previewGlyph;
        _blinkPreviewTimer.Interval = TimeSpan.FromSeconds(seconds);
        _blinkPreviewTimer.Start();
    }

    private void AutoCheckUpdatesBox_OnChanged(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        RefreshAutoUpdateLabel();
    }

    private void RefreshAutoUpdateLabel()
    {
        AutoCheckUpdatesLabelText.Text = AutoCheckUpdatesBox.IsChecked == true
            ? "Автопроверка обновлений"
            : "Ручная проверка обновлений";
    }

    /// <summary>Opens %LocalAppData%\Juice (settings, known devices, logs) in Explorer.</summary>
    private void OpenDataFolder_OnClick(object sender, RoutedEventArgs e)
    {
        var folder = Path.GetDirectoryName(App.SettingsFilePath);
        if (string.IsNullOrEmpty(folder))
        {
            SetError(DataFolderErrorText, "Не удалось определить папку с данными.");
            return;
        }

        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo { FileName = folder, UseShellExecute = true });
            SetError(DataFolderErrorText, null);
        }
        catch (Exception ex)
        {
            SetError(DataFolderErrorText, $"Не удалось открыть папку: {ex.Message}");
        }
    }

    private static void SetError(TextBlock target, string? message)
    {
        var hasError = !string.IsNullOrWhiteSpace(message);
        target.Text = hasError ? message : string.Empty;
        target.ToolTip = hasError ? message : null;
        target.Visibility = hasError ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void CheckUpdates_OnClick(object sender, RoutedEventArgs e)
    {
        _pendingUpdate = null;
        InstallUpdateButton.Visibility = Visibility.Collapsed;

        if (!_updates.IsInstalled)
        {
            ShowUpdateStatus(
                "Обновление недоступно",
                $"Текущая версия: {_updates.CurrentVersion}. Чтобы получать обновления автоматически, установите Juice через установщик.",
                Theme.BatteryStale);
            return;
        }

        CheckUpdatesButton.IsEnabled = false;
        ShowUpdateStatus("Проверка обновлений...", null, Theme.StateUnknown);

        try
        {
            var update = await _updates.CheckForUpdatesAsync();
            if (update is null)
            {
                ShowUpdateStatus(
                    $"Установлена последняя версия ({_updates.CurrentVersion})",
                    null,
                    Theme.StateConnected);
                return;
            }

            _pendingUpdate = update;
            var newVersion = update.TargetFullRelease.Version.ToString();
            ShowUpdateStatus(
                $"Доступна новая версия Juice {newVersion}",
                $"Текущая версия: {_updates.CurrentVersion}. Нажмите кнопку ниже, чтобы скачать обновление и перезапустить приложение.",
                Theme.StateMedium);
            InstallUpdateButton.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            ShowUpdateStatus("Не удалось проверить обновления", ex.Message, Theme.StateDisconnected);
        }
        finally
        {
            CheckUpdatesButton.IsEnabled = true;
        }
    }

    private async void InstallUpdate_OnClick(object sender, RoutedEventArgs e)
    {
        if (_pendingUpdate is null)
        {
            return;
        }

        CheckUpdatesButton.IsEnabled = false;
        InstallUpdateButton.IsEnabled = false;
        ShowUpdateStatus("Скачивание обновления...", "0%", Theme.StateUnknown);

        try
        {
            await _installUpdate(_pendingUpdate, progress =>
            {
                _ = Dispatcher.InvokeAsync(() => UpdateStatusDetail.Text = $"{progress}%");
            });
        }
        catch (Exception ex)
        {
            ShowUpdateStatus("Не удалось установить обновление", ex.Message, Theme.StateDisconnected);
            CheckUpdatesButton.IsEnabled = true;
            InstallUpdateButton.IsEnabled = true;
        }
    }

    private void ShowUpdateStatus(string title, string? detail, System.Windows.Media.Brush titleBrush)
    {
        UpdateStatusCard.Visibility = Visibility.Visible;
        UpdateStatusTitle.Text = title;
        UpdateStatusTitle.Foreground = titleBrush;

        if (string.IsNullOrWhiteSpace(detail))
        {
            UpdateStatusDetail.Visibility = Visibility.Collapsed;
            UpdateStatusDetail.Text = string.Empty;
        }
        else
        {
            UpdateStatusDetail.Text = detail;
            UpdateStatusDetail.Visibility = Visibility.Visible;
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
