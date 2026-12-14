using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DrawingBitmap = System.Drawing.Bitmap;
using DrawingIcon = System.Drawing.Icon;

namespace Juice.UI.Wpf.Tray;

/// <summary>
/// Draws the tray icon: a vertical battery glyph. Rendered at 64 px so Windows can downscale it cleanly.
/// </summary>
public static class TrayIconFactory
{
    private const int Size = 64;

    /// <summary>
    /// Returns a System.Drawing icon. H.NotifyIcon's <c>IconSource</c> accepts only a few
    /// ImageSource types and throws for the rest, so the <c>Icon</c> property is used instead.
    /// </summary>
    public static DrawingIcon CreateIcon()
    {
        using var png = RenderPng();
        using var bitmap = new DrawingBitmap(png);

        var handle = bitmap.GetHicon();
        try
        {
            // Clone copies the icon into managed memory; the native handle is released right after.
            return (DrawingIcon)DrawingIcon.FromHandle(handle).Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    private static MemoryStream RenderPng()
    {
        // Vertical battery: terminal on top, body below, fill from the bottom.
        var accent = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x58, 0xA6, 0xFF));
        accent.Freeze();

        var outline = new Pen(accent, 5);
        outline.Freeze();

        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            // Terminal on top.
            context.DrawRoundedRectangle(accent, null, new Rect(26, 4, 12, 7), 2, 2);

            // Battery body (stroke is centred on the rectangle edge).
            context.DrawRoundedRectangle(null, outline, new Rect(17, 10, 30, 48), 5, 5);

            // Charge level inside the body, rising from the bottom.
            context.DrawRoundedRectangle(accent, null, new Rect(24, 18, 16, 34), 3, 3);
        }

        var rendered = new RenderTargetBitmap(Size, Size, 96, 96, PixelFormats.Pbgra32);
        rendered.Render(visual);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rendered));

        var stream = new MemoryStream();
        encoder.Save(stream);
        stream.Position = 0;
        return stream;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr handle);
}
