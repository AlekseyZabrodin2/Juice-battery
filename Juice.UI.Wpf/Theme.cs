using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Juice.Core.Enums;

namespace Juice.UI.Wpf;

/// <summary>Shared frozen brushes for device state and battery values. Referenced from XAML via x:Static.</summary>
public static class Theme
{
    public static readonly Brush StateConnected = Frozen("#3FB950");
    public static readonly Brush StateMedium = Frozen("#FF7A1A");
    public static readonly Brush BatteryLow = Frozen("#FACC15");
    public static readonly Brush StateSleeping = Frozen("#D29922");
    public static readonly Brush StateDisconnected = Frozen("#F85149");
    public static readonly Brush StateUnknown = Frozen("#B6BFC9");
    public static readonly Brush BatteryStale = Frozen("#9AA4AE");

    /// <summary>Charge above this level is green; between this and the low threshold the color is orange.</summary>
    public const int HalfChargeLevel = 50;

    /// <summary>
    /// Battery value color used by tray icons, the pinned tray strip and device cards:
    /// green above 50%, orange from 50% down to the low threshold, yellow from the low threshold down to
    /// the critical threshold, red at or below critical, grey when the device is offline or the level is unknown.
    /// </summary>
    public static Brush BatteryLevelBrush(
        int? batteryLevel,
        DeviceConnectionState connectionState,
        int lowThreshold,
        int criticalThreshold)
    {
        if (connectionState != DeviceConnectionState.Connected || batteryLevel is not { } level)
        {
            return BatteryStale;
        }

        if (level <= criticalThreshold)
        {
            return StateDisconnected;
        }

        if (level <= lowThreshold)
        {
            return BatteryLow;
        }

        if (level <= HalfChargeLevel)
        {
            return StateMedium;
        }

        return StateConnected;
    }

    /// <summary>
    /// Asks Windows to draw the window's title bar in dark mode, so it matches the dark content.
    /// Silently does nothing on Windows versions that do not support it.
    /// </summary>
    public static void UseDarkTitleBar(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);

        window.SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(window).Handle;
            int useDark = 1;
            _ = DwmSetWindowAttribute(handle, DwmUseImmersiveDarkMode, ref useDark, sizeof(int));
        };
    }

    private const int DwmUseImmersiveDarkMode = 20;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private static Brush Frozen(string hex)
    {
        var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        brush.Freeze();
        return brush;
    }
}
