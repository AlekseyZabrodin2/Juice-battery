using System.Windows.Controls;
using CommunityToolkit.Mvvm.Input;
using H.NotifyIcon;
using H.NotifyIcon.Core;
using Juice.Core.Models;

namespace Juice.UI.Wpf.Tray;

/// <summary>
/// Notification area icon with a context menu. Closing the main window hides it here instead of exiting.
/// </summary>
public sealed class TrayController : IDisposable
{
    private readonly TaskbarIcon _icon;
    private readonly MenuItem _notificationsItem;
    private readonly TrayFlyoutWindow _flyout = new();
    private IReadOnlyList<DeviceBatteryInfo> _devices = Array.Empty<DeviceBatteryInfo>();
    private int _lowThreshold = 20;
    private int _criticalThreshold = 10;

    public TrayController(
        Action openWindow,
        Action refresh,
        Action openSettings,
        Action exit,
        bool notificationsEnabled,
        Action<bool> notificationsToggled)
    {
        ArgumentNullException.ThrowIfNull(notificationsToggled);

        _notificationsItem = new MenuItem
        {
            Header = "Уведомления о низком заряде",
            IsCheckable = true,
            IsChecked = notificationsEnabled
        };
        _notificationsItem.Click += (_, _) => notificationsToggled(_notificationsItem.IsChecked);

        var menu = new ContextMenu();
        menu.Items.Add(new MenuItem { Header = "Открыть", Command = new RelayCommand(openWindow) });
        menu.Items.Add(new MenuItem { Header = "Обновить сейчас", Command = new RelayCommand(refresh) });
        menu.Items.Add(_notificationsItem);
        menu.Items.Add(new MenuItem { Header = "Настройки...", Command = new RelayCommand(openSettings) });
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "Выход", Command = new RelayCommand(exit) });

        _icon = new TaskbarIcon
        {
            // Empty: the colored flyout replaces the native shell tip entirely.
            ToolTipText = string.Empty,
            Icon = TrayIconFactory.CreateIcon(),
            ContextMenu = menu,
            DoubleClickCommand = new RelayCommand(openWindow)
        };

        _icon.TrayIcon.UseStandardTooltip = false;
        _icon.ForceCreate(false);
        // Re-assert after create: some hosts re-enable NIF_SHOWTIP when the tip text is touched.
        _icon.TrayIcon.UseStandardTooltip = false;
        _icon.ToolTipText = string.Empty;
        _icon.TrayMouseMove += (_, _) => ShowFlyout();
    }

    public bool NotificationsEnabled => _notificationsItem.IsChecked;

    /// <summary>Updates the menu check mark without raising the toggle callback.</summary>
    public void SetNotificationsEnabled(bool enabled)
    {
        _notificationsItem.IsChecked = enabled;
    }

    /// <summary>Refreshes the colored flyout. Must be called on the UI thread.</summary>
    public void UpdateToolTip(
        IReadOnlyList<DeviceBatteryInfo> devices,
        int lowThreshold = 20,
        int criticalThreshold = 10)
    {
        ArgumentNullException.ThrowIfNull(devices);

        _devices = devices;
        _lowThreshold = lowThreshold;
        _criticalThreshold = criticalThreshold;
        _flyout.Update(devices, lowThreshold, criticalThreshold);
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
        _flyout.Close();
        _icon.Dispose();
    }

    private void ShowFlyout()
    {
        // Content is refreshed from UpdateToolTip; rebuilding here on every mouse-move caused flicker.
        _flyout.ShowNearCursor();
    }
}
