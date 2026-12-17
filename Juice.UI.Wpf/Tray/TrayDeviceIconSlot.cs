using System.Windows.Controls;
using CommunityToolkit.Mvvm.Input;
using H.NotifyIcon;
using Juice.Core.Enums;
using DrawingIcon = System.Drawing.Icon;

namespace Juice.UI.Wpf.Tray;

/// <summary>
/// One NotifyIcon per physical device (mouse #1, mouse #2, headphones, …).
/// Glyph follows the device type; color follows that device's battery level.
/// Uses the standard Windows tooltip for that device only — not the shared multi-device flyout.
/// </summary>
internal sealed class TrayDeviceIconSlot : IDisposable
{
    private readonly TaskbarIcon _icon;
    private DrawingIcon? _currentIcon;
    private string _signature = string.Empty;

    public TrayDeviceIconSlot(
        string deviceId,
        BatteryDeviceType deviceType,
        Action openWindow,
        Action leftClick,
        ContextMenu contextMenu)
    {
        DeviceId = deviceId;
        DeviceType = deviceType;

        var id = TrayIconId.ForDevice(deviceId);

        _icon = new TaskbarIcon
        {
            // Without a distinct Id per device, Windows collapses the icons into one.
            Id = id,
            CustomName = $"Juice.{deviceType}.{id:N}",
            ToolTipText = string.Empty,
            ContextMenu = contextMenu,
            LeftClickCommand = new RelayCommand(leftClick),
            DoubleClickCommand = new RelayCommand(openWindow),
            NoLeftClickDelay = false
        };

        // Native tip for this device only (name + %). The main Juice icon keeps the shared flyout.
        _icon.TrayIcon.UseStandardTooltip = true;
        _icon.ForceCreate(false);
        _icon.TrayIcon.UseStandardTooltip = true;
    }

    public string DeviceId { get; }

    public BatteryDeviceType DeviceType { get; }

    public void Update(
        string tooltip,
        int? batteryLevel,
        DeviceConnectionState connectionState,
        int lowThreshold,
        int criticalThreshold)
    {
        var signature =
            $"{DeviceType}|{batteryLevel}|{connectionState}|{lowThreshold}|{criticalThreshold}|{tooltip}";
        if (signature == _signature)
        {
            return;
        }

        _signature = signature;

        var next = TrayIconFactory.CreateDeviceTypeIcon(
            DeviceType,
            batteryLevel,
            connectionState,
            lowThreshold,
            criticalThreshold);

        var previous = _currentIcon;
        _icon.Icon = next;
        _currentIcon = next;
        previous?.Dispose();

        _icon.ToolTipText = tooltip;
        _icon.TrayIcon.UseStandardTooltip = true;
    }

    public void Dispose()
    {
        _icon.Dispose();
        _currentIcon?.Dispose();
        _currentIcon = null;
    }
}
