using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Juice.Core.Models;

namespace Juice.UI.Wpf.Tray;

/// <summary>
/// Borderless translucent flyout near the tray: hover preview, or pinned until the user unpins it.
/// </summary>
internal sealed class TrayFlyoutWindow : Window
{
    private const int MonitorDefaultToNearest = 2;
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
            if (IsPinned)
            {
                _closeTimer.Stop();
                return;
            }

            _closeTimer.Stop();
            _closedTick = Environment.TickCount64;
            Hide();
        };

        _content.PinClicked += () => SetPinned(!IsPinned);
        _content.DragMoveRequested += () =>
        {
            if (IsPinned)
            {
                try
                {
                    DragMove();
                }
                catch (InvalidOperationException)
                {
                    // DragMove requires a pressed left button; ignore races with click release.
                }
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
            Hide();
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

        PositionNearCursor();
        Show();

        if (IsPinned)
        {
            _closeTimer.Stop();
            return;
        }

        _closeTimer.Stop();
        _closeTimer.Start();
    }

    private void PositionNearCursor()
    {
        // Reposition only when opening/toggling pin — keep place while pinned content refreshes.
        if (IsVisible && IsPinned)
        {
            return;
        }

        Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = DesiredSize;
        GetCursorPos(out var point);
        GetMonitorRects(point, out _, out var work);

        var left = point.X - (size.Width / 2);
        var top = point.Y - size.Height - 8;

        left = Math.Max(work.Left + 8, Math.Min(left, work.Right - size.Width - 8));
        top = Math.Max(work.Top + 8, Math.Min(top, work.Bottom - size.Height - 8));

        Left = left;
        Top = top;
    }

    private static void GetMonitorRects(POINT point, out RECT monitor, out RECT work)
    {
        var handle = MonitorFromPoint(point, MonitorDefaultToNearest);
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (handle != IntPtr.Zero && GetMonitorInfo(handle, ref info))
        {
            monitor = info.rcMonitor;
            work = info.rcWork;
            return;
        }

        monitor = new RECT
        {
            Left = 0,
            Top = 0,
            Right = (int)SystemParameters.PrimaryScreenWidth,
            Bottom = (int)SystemParameters.PrimaryScreenHeight
        };
        var primaryWork = SystemParameters.WorkArea;
        work = new RECT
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
