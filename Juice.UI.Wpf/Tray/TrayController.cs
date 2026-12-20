using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Input;
using H.NotifyIcon;
using H.NotifyIcon.Core;
using Juice.Core.Enums;
using Juice.Core.Models;

namespace Juice.UI.Wpf.Tray;

/// <summary>
/// Notification area: main Juice icon (menu + flyout) plus one icon per device.
/// Device icons are glyphs only; color encodes battery level.
/// </summary>
public sealed class TrayController : IDisposable
{
    private readonly TaskbarIcon _icon;
    private readonly MenuItem _notificationsItem;
    private readonly MenuItem _pinItem;
    private readonly TrayFlyoutWindow _flyout = new();
    private readonly Action _openWindow;
    private readonly Action _exit;
    private readonly Action<string, bool> _deviceIconToggled;
    private readonly Action<string, bool> _devicePercentageToggled;
    private readonly Action<string, string?> _deviceRenamed;
    private readonly Dictionary<string, TrayDeviceIconSlot> _deviceIcons = new();
    private readonly DispatcherTimer _alternateTimer;
    private bool _showDigitsPhase;
    private IReadOnlyList<DeviceBatteryInfo> _lastDevices = Array.Empty<DeviceBatteryInfo>();
    private int _lastLowThreshold = 20;
    private int _lastCriticalThreshold = 10;
    private TrayDeviceIconSettings _iconVisibility = new();
    private bool _flyoutEnabled = true;
    private bool _disposed;

    public TrayController(
        Action openWindow,
        Action refresh,
        Action openSettings,
        Action exit,
        bool notificationsEnabled,
        Action<bool> notificationsToggled,
        Action<string, bool> deviceIconToggled,
        Action<string, bool> devicePercentageToggled,
        Action<string, string?> deviceRenamed,
        bool flyoutEnabled,
        PinnedFlyoutPosition? savedFlyoutPosition,
        Action<PinnedFlyoutPosition> flyoutMoved)
    {
        ArgumentNullException.ThrowIfNull(notificationsToggled);
        ArgumentNullException.ThrowIfNull(flyoutMoved);
        _openWindow = openWindow ?? throw new ArgumentNullException(nameof(openWindow));
        _exit = exit ?? throw new ArgumentNullException(nameof(exit));
        _deviceIconToggled = deviceIconToggled ?? throw new ArgumentNullException(nameof(deviceIconToggled));
        _devicePercentageToggled = devicePercentageToggled ?? throw new ArgumentNullException(nameof(devicePercentageToggled));
        _deviceRenamed = deviceRenamed ?? throw new ArgumentNullException(nameof(deviceRenamed));

        _notificationsItem = new MenuItem
        {
            Header = "Уведомления о низком заряде",
            IsCheckable = true,
            IsChecked = notificationsEnabled
        };
        _notificationsItem.Click += (_, _) => notificationsToggled(_notificationsItem.IsChecked);

        _flyoutEnabled = flyoutEnabled;
        _pinItem = new MenuItem
        {
            Header = "Закрепить панель заряда",
            IsCheckable = true,
            IsChecked = false,
            Visibility = flyoutEnabled ? Visibility.Visible : Visibility.Collapsed
        };
        _pinItem.Click += (_, _) => _flyout.SetPinned(_pinItem.IsChecked);
        _flyout.PinChanged += pinned => _pinItem.IsChecked = pinned;

        // The tray icons never toggle the panel: only the pin button and this menu item do.
        _flyout.SavedPosition = savedFlyoutPosition is null ? null : (savedFlyoutPosition.X, savedFlyoutPosition.Y);
        _flyout.PositionChanged += (x, y) => flyoutMoved(new PinnedFlyoutPosition(x, y));

        var menu = new ContextMenu();
        menu.Items.Add(new MenuItem { Header = "Открыть", Command = new RelayCommand(openWindow) });
        menu.Items.Add(new MenuItem { Header = "Опросить устройства", Command = new RelayCommand(refresh) });
        menu.Items.Add(_pinItem);
        menu.Items.Add(_notificationsItem);
        menu.Items.Add(new MenuItem { Header = "Настройки...", Command = new RelayCommand(openSettings) });
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "Закрыть программу", Command = new RelayCommand(exit) });

        _icon = new TaskbarIcon
        {
            // Unique Id required when the app hosts more than one tray icon.
            Id = TrayIconId.Main,
            CustomName = "Juice",
            // Empty: the colored flyout replaces the native shell tip entirely.
            ToolTipText = string.Empty,
            Icon = TrayIconFactory.CreateIcon(),
            ContextMenu = menu,
            // Double-click opens the main window; single click does nothing.
            DoubleClickCommand = new RelayCommand(openWindow),
            NoLeftClickDelay = false
        };

        _icon.TrayIcon.UseStandardTooltip = false;
        _icon.ForceCreate(false);
        // Re-assert after create: some hosts re-enable NIF_SHOWTIP when the tip text is touched.
        _icon.TrayIcon.UseStandardTooltip = false;
        _icon.ToolTipText = string.Empty;
        _icon.TrayMouseMove += (_, _) => ShowFlyout();

        _alternateTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(_iconVisibility.BlinkIntervalSeconds) };
        _alternateTimer.Tick += (_, _) => ToggleAlternatePhase();
    }

    public bool NotificationsEnabled => _notificationsItem.IsChecked;

    /// <summary>Updates the menu check mark without raising the toggle callback.</summary>
    public void SetNotificationsEnabled(bool enabled)
    {
        _notificationsItem.IsChecked = enabled;
    }

    /// <summary>Enables or disables the hover/pinned battery flyout.</summary>
    public void SetFlyoutEnabled(bool enabled)
    {
        _flyoutEnabled = enabled;
        _pinItem.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        if (!enabled)
        {
            _flyout.SetPinned(false);
            _flyout.Hide();
        }
    }

    /// <summary>Refreshes the flyout and per-device tray icons. Must be called on the UI thread.</summary>
    public void UpdateToolTip(
        IReadOnlyList<DeviceBatteryInfo> devices,
        int lowThreshold = 20,
        int criticalThreshold = 10,
        TrayDeviceIconSettings? iconVisibility = null)
    {
        ArgumentNullException.ThrowIfNull(devices);
        ObjectDisposedException.ThrowIf(_disposed, this);

        _lastDevices = devices;
        _lastLowThreshold = lowThreshold;
        _lastCriticalThreshold = criticalThreshold;

        if (iconVisibility is not null)
        {
            _iconVisibility = iconVisibility;
            ApplyBlinkInterval();
        }

        _flyout.Update(devices, lowThreshold, criticalThreshold);
        SyncDeviceIcons(devices, lowThreshold, criticalThreshold);
    }

    /// <summary>Applies which device type icons are visible without waiting for the next poll.</summary>
    public void SetDeviceIconVisibility(TrayDeviceIconSettings visibility)
    {
        ArgumentNullException.ThrowIfNull(visibility);
        ObjectDisposedException.ThrowIf(_disposed, this);

        _iconVisibility = visibility;
        ApplyBlinkInterval();
        SyncDeviceIcons(_lastDevices, _lastLowThreshold, _lastCriticalThreshold);
    }

    public void ShowNotification(string title, string message, bool critical)
    {
        _icon.ShowNotification(
            title,
            message,
            critical ? NotificationIcon.Error : NotificationIcon.Warning);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _alternateTimer.Stop();
        _flyout.Close();

        foreach (var slot in _deviceIcons.Values)
        {
            slot.Dispose();
        }

        _deviceIcons.Clear();
        _icon.Dispose();
    }

    private void SyncDeviceIcons(
        IReadOnlyList<DeviceBatteryInfo> devices,
        int lowThreshold,
        int criticalThreshold)
    {
        // One tray icon per device (two mice = two icons). Filtered by per-type settings and per-device hides.
        var visible = devices
            .Select(d => (Type: NormalizeType(d.DeviceType), Device: d))
            .Where(x => x.Type is not BatteryDeviceType.Unknown
                && _iconVisibility.IsEnabled(x.Type)
                && !_iconVisibility.IsDeviceHidden(x.Device.DeviceId)
                && (!_iconVisibility.HideOfflineDevices || x.Device.ConnectionState == DeviceConnectionState.Connected))
            .OrderBy(x => TypeSortKey(x.Type))
            .ThenBy(x => x.Device.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(x => x.Device.DeviceId, StringComparer.Ordinal)
            .ToList();

        var keep = visible.Select(x => x.Device.DeviceId).ToHashSet(StringComparer.Ordinal);

        foreach (var deviceId in _deviceIcons.Keys.Where(id => !keep.Contains(id)).ToList())
        {
            _deviceIcons[deviceId].Dispose();
            _deviceIcons.Remove(deviceId);
        }

        foreach (var (type, device) in visible)
        {
            if (!_deviceIcons.TryGetValue(device.DeviceId, out var slot))
            {
                slot = new TrayDeviceIconSlot(
                    device.DeviceId,
                    type,
                    openWindow: _openWindow,
                    contextMenu: CreateDeviceContextMenu(device.DeviceId));
                _deviceIcons[device.DeviceId] = slot;
            }

            slot.Update(
                BuildDeviceTooltip(device),
                device.BatteryLevel,
                device.ConnectionState,
                lowThreshold,
                criticalThreshold,
                _iconVisibility.ShowsPercentage(device.DeviceId),
                _iconVisibility.AlwaysBlinkPercentage,
                _showDigitsPhase);
        }

        UpdateAlternateTimer();
    }

    private void UpdateAlternateTimer()
    {
        var anyAlternating = _deviceIcons.Values.Any(slot => slot.IsAlternating);
        if (anyAlternating && !_alternateTimer.IsEnabled)
        {
            _alternateTimer.Start();
        }
        else if (!anyAlternating && _alternateTimer.IsEnabled)
        {
            _alternateTimer.Stop();
            _showDigitsPhase = false;
        }
    }

    /// <summary>Applies the blink interval from settings. Changing the interval of a running timer is safe.</summary>
    private void ApplyBlinkInterval()
    {
        _alternateTimer.Interval = TimeSpan.FromSeconds(_iconVisibility.BlinkIntervalSeconds);
    }

    private void ToggleAlternatePhase()
    {
        _showDigitsPhase = !_showDigitsPhase;
        foreach (var slot in _deviceIcons.Values)
        {
            slot.SetAlternatePhase(_showDigitsPhase);
        }
    }

    /// <summary>Headset uses the same tray glyph and settings toggle as headphones.</summary>
    private static BatteryDeviceType NormalizeType(BatteryDeviceType type) => type switch
    {
        BatteryDeviceType.Headset => BatteryDeviceType.Headphones,
        _ => type
    };

    private static string BuildDeviceTooltip(DeviceBatteryInfo device)
    {
        var level = device.BatteryLevel is { } value ? $"{value}%" : "Н/Д";
        return $"{device.Name}: {level}";
    }

    private static int TypeSortKey(BatteryDeviceType type) => type switch
    {
        BatteryDeviceType.Mouse => 0,
        BatteryDeviceType.Keyboard => 1,
        BatteryDeviceType.Headphones => 2,
        BatteryDeviceType.Other => 3,
        _ => 4
    };

    private ContextMenu CreateDeviceContextMenu(string clickedDeviceId)
    {
        var menu = new ContextMenu();
        menu.Opened += (_, _) => PopulateDeviceContextMenu(menu, clickedDeviceId);
        return menu;
    }

    private void PopulateDeviceContextMenu(ContextMenu menu, string clickedDeviceId)
    {
        menu.Items.Clear();

        var ordered = _lastDevices
            .OrderBy(d => TypeSortKey(NormalizeType(d.DeviceType)))
            .ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(d => d.DeviceId, StringComparer.Ordinal)
            .ToList();

        if (ordered.Count == 0)
        {
            menu.Items.Add(new MenuItem { Header = "Устройства не найдены", IsEnabled = false });
        }
        else
        {
            var clicked = ordered.FirstOrDefault(d => string.Equals(d.DeviceId, clickedDeviceId, StringComparison.Ordinal));
            var others = clicked is null
                ? ordered
                : ordered.Where(d => !string.Equals(d.DeviceId, clickedDeviceId, StringComparison.Ordinal)).ToList();

            if (clicked is not null)
            {
                menu.Items.Add(CreateDeviceMenuItem(clicked, isCurrent: true));
                if (others.Count > 0)
                {
                    menu.Items.Add(new Separator());
                }
            }

            foreach (var device in others)
            {
                menu.Items.Add(CreateDeviceMenuItem(device, isCurrent: false));
            }
        }

        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "Закрыть программу", Command = new RelayCommand(_exit) });
    }

    private MenuItem CreateDeviceMenuItem(DeviceBatteryInfo device, bool isCurrent)
    {
        var level = device.BatteryLevel is { } value ? $"{value}%" : "Н/Д";
        var typeEnabled = _iconVisibility.IsEnabled(NormalizeType(device.DeviceType));
        var deviceId = device.DeviceId;
        var deviceName = device.Name;

        // Submenu per device: show/hide its icon, toggle percentage, or rename it.
        var deviceType = NormalizeType(device.DeviceType);
        var headerPanel = new StackPanel { Orientation = Orientation.Horizontal };
        if (deviceType != BatteryDeviceType.Unknown)
        {
            var glyph = TrayIconFactory.CreateDeviceTypePreview(
                deviceType,
                device.BatteryLevel,
                device.ConnectionState,
                _lastLowThreshold,
                _lastCriticalThreshold);
            var iconImage = new Image
            {
                Source = glyph,
                Width = 15,
                Height = 15,
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            RenderOptions.SetBitmapScalingMode(iconImage, BitmapScalingMode.HighQuality);
            headerPanel.Children.Add(iconImage);
        }

        headerPanel.Children.Add(new TextBlock
        {
            Text = $"{deviceName} ({level})  ",
            VerticalAlignment = VerticalAlignment.Center
        });

        var deviceItem = new MenuItem { Header = headerPanel };
        if (isCurrent)
        {
            var accent = Application.Current.TryFindResource("AccentFillColorDefaultBrush") as Brush
                ?? SystemColors.AccentColorBrush;
            deviceItem.Icon = new Grid
            {
                // Wider slot than the dot: keeps more space between the dot and the device name.
                Width = 20,
                Height = 16,
                Children =
                {
                    new Ellipse
                    {
                        Width = 8,
                        Height = 8,
                        Fill = accent,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                }
            };
        }

        var showItem = new MenuItem
        {
            Header = "Показывать значок",
            IsCheckable = true,
            IsChecked = typeEnabled && !_iconVisibility.IsDeviceHidden(deviceId),
            IsEnabled = typeEnabled
        };
        showItem.Click += (_, _) => _deviceIconToggled(deviceId, showItem.IsChecked);

        var percentItem = new MenuItem
        {
            Header = _iconVisibility.AlwaysBlinkPercentage
                ? "Показывать проценты"
                : "Проценты при низком заряде",
            IsCheckable = true,
            IsChecked = _iconVisibility.ShowsPercentage(deviceId),
            IsEnabled = typeEnabled && !_iconVisibility.IsDeviceHidden(deviceId)
        };
        percentItem.Click += (_, _) => _devicePercentageToggled(deviceId, percentItem.IsChecked);

        var renameItem = new MenuItem { Header = "Переименовать…" };
        // Open after the menu has closed, so the dialog is not shown over a closing popup.
        renameItem.Click += (_, _) => Application.Current.Dispatcher.BeginInvoke(
            () => RenameDevice(deviceId, deviceName));

        deviceItem.Items.Add(showItem);
        deviceItem.Items.Add(percentItem);
        deviceItem.Items.Add(renameItem);
        return deviceItem;
    }

    private void RenameDevice(string deviceId, string currentName)
    {
        var dialog = new RenameDeviceWindow(currentName);
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        // Blank input or "reset" arrives as null: the name from Windows is used again.
        var newName = dialog.Result;
        if (string.Equals(newName, currentName, StringComparison.Ordinal))
        {
            return;
        }

        _deviceRenamed(deviceId, newName);
    }

    private void ShowFlyout()
    {
        if (!_flyoutEnabled || _flyout.IsPinned)
        {
            return;
        }

        // Content is refreshed from UpdateToolTip; rebuilding here on every mouse-move caused flicker.
        _flyout.ShowNearCursor();
    }
}
