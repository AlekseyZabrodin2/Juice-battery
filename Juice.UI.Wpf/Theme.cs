using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Juice.UI.Wpf;

/// <summary>Shared frozen brushes for device state and battery values. Referenced from XAML via x:Static.</summary>
public static class Theme
{
    public static readonly Brush StateConnected = Frozen("#3FB950");
    public static readonly Brush StateSleeping = Frozen("#D29922");
    public static readonly Brush StateDisconnected = Frozen("#F85149");
    public static readonly Brush StateUnknown = Frozen("#B6BFC9");
    public static readonly Brush BatteryActive = Frozen("#58A6FF");
    public static readonly Brush BatteryStale = Frozen("#9AA4AE");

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
