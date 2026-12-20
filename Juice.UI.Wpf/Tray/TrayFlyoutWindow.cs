using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Juice.Core.Models;

namespace Juice.UI.Wpf.Tray;

/// <summary>
/// Borderless translucent flyout near the tray: hover preview, or pinned until the user unpins it.
/// Win32 reports physical pixels while WPF lays out in DIPs, so positions are computed in physical pixels
/// against the monitor work area (above the taskbar) and converted with that monitor's DPI.
/// </summary>
internal sealed class TrayFlyoutWindow : Window
{
    private const int MonitorDefaultToNearest = 2;
    private const int MdtEffectiveDpi = 0;
    private const double DefaultDpi = 96.0;
    private const double EdgeMarginDip = 8;
    // Gap between the panel's bottom edge and the cursor when it opens above the tray.
    private const double CursorGapDip = 24;
    private static readonly TimeSpan PreviewDuration = TimeSpan.FromSeconds(3);
    // After auto-close, ignore hover briefly so a resting cursor does not reopen the tip at once.
    private static readonly TimeSpan ReopenCooldown = TimeSpan.FromSeconds(1.5);

    private readonly TrayToolTipControl _content = new();
    private readonly DispatcherTimer _closeTimer;
    private long _closedTick;

    public TrayFlyoutWindow()
    {
        Content = _content;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = System.Windows.Media.Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        ShowActivated = false;
        Focusable = false;

        _closeTimer = new DispatcherTimer { Interval = PreviewDuration };
        _closeTimer.Tick += (_, _) =>
        {
            _closeTimer.Stop();
            if (IsPinned)
            {
                return;
            }

            _closedTick = Environment.TickCount64;
            Hide();
        };

        _content.PinClicked += () => SetPinned(!IsPinned);
        _content.DragMoveRequested += () =>
        {
            _closeTimer.Stop();

            try
            {
                DragMove();
            }
            catch (InvalidOperationException)
            {
                // DragMove requires a pressed left button; ignore races with click release.
                return;
            }

            // DragMove returns when the mouse is released: remember where the user left the panel.
            var scale = CurrentScale();
            var position = (X: (int)Math.Round(Left * scale), Y: (int)Math.Round(Top * scale));
            SavedPosition = position;
            PositionChanged?.Invoke(position.X, position.Y);

            if (!IsPinned && !IsMouseOver)
            {
                _closeTimer.Start();
            }
        };

        MouseEnter += (_, _) =>
        {
            if (!IsPinned)
            {
                _closeTimer.Stop();
            }
        };

        MouseLeave += (_, _) =>
        {
            if (!IsPinned && IsVisible)
            {
                _closeTimer.Stop();
                _closeTimer.Start();
            }
        };

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && IsPinned)
            {
                SetPinned(false);
                e.Handled = true;
            }
        };
    }

    public bool IsPinned { get; private set; }

    /// <summary>Last place the user dragged the pinned panel to, in physical pixels. Null: near the tray icon.</summary>
    public (int X, int Y)? SavedPosition { get; set; }

    /// <summary>Raised after the user drags the pinned panel, in physical pixels.</summary>
    public event Action<int, int>? PositionChanged;

    /// <summary>Raised when the pinned state changes, so the context menu check mark stays in sync.</summary>
    public event Action<bool>? PinChanged;

    public void Update(IReadOnlyList<DeviceBatteryInfo> devices, int lowThreshold, int criticalThreshold)
    {
        _content.Update(devices, lowThreshold, criticalThreshold);
    }

    public void SetPinned(bool pinned)
    {
        if (IsPinned == pinned)
        {
            if (pinned && !IsVisible)
            {
                ShowNearCursor(force: true);
            }

            return;
        }

        IsPinned = pinned;
        _content.SetPinned(pinned);
        _closeTimer.Stop();

        if (pinned)
        {
            Focusable = true;
            ShowActivated = true;
            ShowNearCursor(force: true);
            Activate();
        }
        else
        {
            Focusable = false;
            ShowActivated = false;
            _closedTick = Environment.TickCount64;

            // Unpinned while the cursor is still on the panel: MouseLeave starts the normal auto-close instead.
            if (!IsMouseOver)
            {
                Hide();
            }
        }

        PinChanged?.Invoke(pinned);
    }

    /// <summary>
    /// Opens near the cursor. Preview mode auto-closes after a few seconds unless pinned.
    /// </summary>
    public void ShowNearCursor(bool force = false)
    {
        if (IsVisible && !force)
        {
            return;
        }

        if (!force && !IsPinned && Environment.TickCount64 - _closedTick < ReopenCooldown.TotalMilliseconds)
        {
            return;
        }

        PositionWindow();
        Show();

        if (IsPinned)
        {
            _closeTimer.Stop();
            return;
        }

        _closeTimer.Stop();
        _closeTimer.Start();
    }

    private void PositionWindow()
    {
        // Keep the place while pinned content refreshes.
        if (IsVisible && IsPinned)
        {
            return;
        }

        GetCursorPos(out var cursor);
        var useSaved = SavedPosition is not null;
        var anchor = useSaved
            ? new POINT { X = SavedPosition!.Value.X, Y = SavedPosition!.Value.Y }
            : cursor;

        var handle = MonitorFromPoint(anchor, MonitorDefaultToNearest);
        var work = GetWorkArea(handle);
        var scale = GetScale(handle);

        Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var widthPx = DesiredSize.Width * scale;
        var heightPx = DesiredSize.Height * scale;
        var marginPx = EdgeMarginDip * scale;

        double left;
        double top;
        if (useSaved)
        {
            left = anchor.X;
            top = anchor.Y;
        }
        else
        {
            // Above the cursor, which sits on the tray at the bottom of the work area.
            left = cursor.X - (widthPx / 2);
            top = cursor.Y - heightPx - (CursorGapDip * scale);
        }

        // Clamp into the work area: the panel never covers the taskbar or leaves the monitor.
        left = Math.Max(work.Left + marginPx, Math.Min(left, work.Right - widthPx - marginPx));
        top = Math.Max(work.Top + marginPx, Math.Min(top, work.Bottom - heightPx - marginPx));

        Left = left / scale;
        Top = top / scale;
    }

    private double CurrentScale()
    {
        var source = PresentationSource.FromVisual(this);
        return source?.CompositionTarget is { } target ? target.TransformToDevice.M11 : 1.0;
    }

    private static double GetScale(IntPtr monitor)
    {
        if (monitor == IntPtr.Zero)
        {
            return 1.0;
        }

        return GetDpiForMonitor(monitor, MdtEffectiveDpi, out var dpiX, out _) == 0
            ? dpiX / DefaultDpi
            : 1.0;
    }

    private static RECT GetWorkArea(IntPtr monitor)
    {
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info))
        {
            return info.rcWork;
        }

        var primaryWork = SystemParameters.WorkArea;
        return new RECT
        {
            Left = (int)primaryWork.Left,
            Top = (int)primaryWork.Top,
            Right = (int)primaryWork.Right,
            Bottom = (int)primaryWork.Bottom
        };
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT point);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT point, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr monitor, int dpiType, out uint dpiX, out uint dpiY);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public int dwFlags;
    }
}
