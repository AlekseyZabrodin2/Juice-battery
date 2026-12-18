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
    private DrawingIcon? _glyphIcon;
    private DrawingIcon? _percentIcon;
    private bool _showDigitsPhase;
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

    /// <summary>True when this slot alternates between its device glyph and the numeric battery percentage.</summary>
    public bool IsAlternating => _percentIcon is not null;

    public void Update(
        string tooltip,
        int? batteryLevel,
        DeviceConnectionState connectionState,
        int lowThreshold,
        int criticalThreshold,
        bool showPercentage,
        bool showDigitsPhase)
    {
        var alternateDigits = showPercentage
            && batteryLevel is { } level
            && connectionState != DeviceConnectionState.Disconnected
            && level <= lowThreshold;

        var signature =
            $"{DeviceType}|{batteryLevel}|{connectionState}|{lowThreshold}|{criticalThreshold}|{alternateDigits}|{tooltip}";
        if (signature == _signature)
        {
            return;
        }

        _signature = signature;
        _showDigitsPhase = showDigitsPhase;

        var nextGlyph = TrayIconFactory.CreateDeviceTypeIcon(
            DeviceType,
            batteryLevel,
            connectionState,
            lowThreshold,
            criticalThreshold);
        var nextPercent = alternateDigits
            ? TrayIconFactory.CreateBatteryPercentageIcon(
                batteryLevel,
                connectionState,
                lowThreshold,
                criticalThreshold)
            : null;

        var prevGlyph = _glyphIcon;
        var prevPercent = _percentIcon;
        _glyphIcon = nextGlyph;
        _percentIcon = nextPercent;
        var active = (nextPercent is not null && _showDigitsPhase) ? nextPercent : nextGlyph;
        _icon.Icon = (DrawingIcon)active.Clone();
        prevGlyph?.Dispose();
        prevPercent?.Dispose();

        _icon.ToolTipText = tooltip;
        _icon.TrayIcon.UseStandardTooltip = true;
    }

    /// <summary>Switches between the cached glyph and percentage icons without re-rendering.</summary>
    public void SetAlternatePhase(bool showDigits)
    {
        if (_percentIcon is null || _glyphIcon is null || _showDigitsPhase == showDigits)
        {
            return;
        }

        _showDigitsPhase = showDigits;
        var active = showDigits ? _percentIcon : _glyphIcon;
        _icon.Icon = (DrawingIcon)active.Clone();
    }

    public void Dispose()
    {
        _icon.Dispose();
        _glyphIcon?.Dispose();
        _glyphIcon = null;
        _percentIcon?.Dispose();
        _percentIcon = null;
    }
}
