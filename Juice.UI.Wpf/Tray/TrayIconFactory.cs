using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Juice.Core.Enums;
using DrawingBitmap = System.Drawing.Bitmap;
using DrawingIcon = System.Drawing.Icon;

namespace Juice.UI.Wpf.Tray;

/// <summary>
/// Tray icons: full-slot device glyph, color encodes battery level.
/// Percents stay in the flyout / tooltip — not on the 16px icon.
/// </summary>
public static class TrayIconFactory
{
    private const int Size = 64;

    public static DrawingIcon CreateIcon()
    {
        using var png = RenderMainPng();
        return FromPng(png);
    }

    public static DrawingIcon CreateDeviceTypeIcon(
        BatteryDeviceType type,
        int? batteryLevel,
        DeviceConnectionState connectionState,
        int lowThreshold,
        int criticalThreshold)
    {
        using var png = RenderTypePng(type, batteryLevel, connectionState, lowThreshold, criticalThreshold);
        return FromPng(png);
    }

    public static DrawingIcon CreateBatteryPercentageIcon(
        int? batteryLevel,
        DeviceConnectionState connectionState,
        int lowThreshold,
        int criticalThreshold)
    {
        using var png = RenderPercentagePng(batteryLevel, connectionState, lowThreshold, criticalThreshold);
        return FromPng(png);
    }

    /// <summary>WPF image of the device-type glyph for in-window previews (same rendering as the tray icon).</summary>
    public static ImageSource CreateDeviceTypePreview(
        BatteryDeviceType type,
        int? batteryLevel,
        DeviceConnectionState connectionState,
        int lowThreshold,
        int criticalThreshold) =>
        RenderToBitmap(BuildTypeVisual(type, batteryLevel, connectionState, lowThreshold, criticalThreshold));

    /// <summary>WPF image of the numeric battery percentage for in-window previews.</summary>
    public static ImageSource CreateBatteryPercentagePreview(
        int? batteryLevel,
        DeviceConnectionState connectionState,
        int lowThreshold,
        int criticalThreshold) =>
        RenderToBitmap(BuildPercentageVisual(batteryLevel, connectionState, lowThreshold, criticalThreshold));

    private static DrawingIcon FromPng(MemoryStream png)
    {
        using var bitmap = new DrawingBitmap(png);
        var handle = bitmap.GetHicon();
        try
        {
            return (DrawingIcon)DrawingIcon.FromHandle(handle).Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    private static MemoryStream RenderMainPng()
    {
        var accent = new SolidColorBrush(Color.FromRgb(0x58, 0xA6, 0xFF));
        accent.Freeze();
        var outline = new Pen(accent, 5);
        outline.Freeze();

        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawRoundedRectangle(accent, null, new Rect(26, 4, 12, 7), 2, 2);
            context.DrawRoundedRectangle(null, outline, new Rect(17, 10, 30, 48), 5, 5);
            context.DrawRoundedRectangle(accent, null, new Rect(24, 18, 16, 34), 3, 3);
        }

        return Encode(visual);
    }

    private static MemoryStream RenderTypePng(
        BatteryDeviceType type,
        int? batteryLevel,
        DeviceConnectionState connectionState,
        int lowThreshold,
        int criticalThreshold) =>
        Encode(BuildTypeVisual(type, batteryLevel, connectionState, lowThreshold, criticalThreshold));

    private static DrawingVisual BuildTypeVisual(
        BatteryDeviceType type,
        int? batteryLevel,
        DeviceConnectionState connectionState,
        int lowThreshold,
        int criticalThreshold)
    {
        var brush = Theme.BatteryLevelBrush(batteryLevel, connectionState, lowThreshold, criticalThreshold);
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            DrawTypeGlyph(context, type, brush);
        }

        return visual;
    }

    private static MemoryStream RenderPercentagePng(
        int? batteryLevel,
        DeviceConnectionState connectionState,
        int lowThreshold,
        int criticalThreshold) =>
        Encode(BuildPercentageVisual(batteryLevel, connectionState, lowThreshold, criticalThreshold));

    private static DrawingVisual BuildPercentageVisual(
        int? batteryLevel,
        DeviceConnectionState connectionState,
        int lowThreshold,
        int criticalThreshold)
    {
        var brush = Theme.BatteryLevelBrush(batteryLevel, connectionState, lowThreshold, criticalThreshold);
        var text = batteryLevel is { } level
            ? Math.Clamp(level, 0, 100).ToString(CultureInfo.InvariantCulture)
            : "--";

        // Large bold digits filling the 64x64 slot for legibility at 16px.
        var fontSize = text.Length >= 3 ? 34.0 : 48.0;
        var typeface = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Condensed);
        var formatted = new FormattedText(
            text,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            typeface,
            fontSize,
            brush,
            pixelsPerDip: 1.0);

        var origin = new Point(
            (Size - formatted.Width) / 2.0,
            (Size - formatted.Height) / 2.0);

        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawText(formatted, origin);
        }

        return visual;
    }

    private static void DrawTypeGlyph(DrawingContext context, BatteryDeviceType type, Brush brush)
    {
        var pen = new Pen(brush, 4);
        pen.Freeze();

        switch (type)
        {
            case BatteryDeviceType.Mouse:
            {
                var cutout = new SolidColorBrush(Color.FromArgb(0xE6, 0x0D, 0x11, 0x17));
                cutout.Freeze();

                var mouseBody = new PathGeometry(new[]
                {
                    new PathFigure(
                        new Point(32, 3),
                        new PathSegment[]
                        {
                            new BezierSegment(new Point(16, 3), new Point(8, 14), new Point(8, 28), true),
                            new LineSegment(new Point(8, 40), true),
                            new BezierSegment(new Point(8, 54), new Point(18, 61), new Point(32, 61), true),
                            new BezierSegment(new Point(46, 61), new Point(56, 54), new Point(56, 40), true),
                            new LineSegment(new Point(56, 28), true),
                            new BezierSegment(new Point(56, 14), new Point(48, 3), new Point(32, 3), true)
                        },
                        true)
                });
                context.DrawGeometry(brush, null, mouseBody);

                var seam = new Pen(cutout, 3.5);
                seam.Freeze();
                context.DrawLine(seam, new Point(32, 6), new Point(32, 30));
                context.DrawRoundedRectangle(cutout, null, new Rect(27, 12, 10, 14), 3, 3);
                break;
            }

            case BatteryDeviceType.Keyboard:
                // Larger body spanning most of the 64px slot; keys sized for legibility at 16px.
                context.DrawRoundedRectangle(null, new Pen(brush, 5), new Rect(2, 12, 60, 40), 6, 6);
                for (var row = 0; row < 3; row++)
                {
                    var keyCount = row == 2 ? 3 : 4;
                    var rowWidth = keyCount * 11 - 3;
                    var startX = 32 - rowWidth / 2.0;
                    for (var col = 0; col < keyCount; col++)
                    {
                        context.DrawRoundedRectangle(
                            brush,
                            null,
                            new Rect(startX + col * 11, 20 + row * 9, 8, 6),
                            2,
                            2);
                    }
                }

                // Space bar on the bottom row.
                context.DrawRoundedRectangle(brush, null, new Rect(20, 44, 24, 6), 2, 2);
                break;

            case BatteryDeviceType.Headphones:
            case BatteryDeviceType.Headset:
                context.DrawGeometry(
                    null,
                    pen,
                    new PathGeometry(new[]
                    {
                        new PathFigure(
                            new Point(10, 32),
                            new PathSegment[]
                            {
                                new ArcSegment(
                                    new Point(54, 32),
                                    new Size(22, 22),
                                    0,
                                    false,
                                    SweepDirection.Clockwise,
                                    true)
                            },
                            false)
                    }));
                context.DrawRoundedRectangle(brush, null, new Rect(5, 26, 14, 26), 4, 4);
                context.DrawRoundedRectangle(brush, null, new Rect(45, 26, 14, 26), 4, 4);
                break;

            default:
                context.DrawRoundedRectangle(brush, null, new Rect(28, 6, 8, 6), 2, 2);
                context.DrawRoundedRectangle(null, pen, new Rect(16, 11, 32, 44), 5, 5);
                break;
        }
    }

    private static RenderTargetBitmap RenderToBitmap(DrawingVisual visual)
    {
        var rendered = new RenderTargetBitmap(Size, Size, 96, 96, PixelFormats.Pbgra32);
        rendered.Render(visual);
        rendered.Freeze();
        return rendered;
    }

    private static MemoryStream Encode(DrawingVisual visual)
    {
        var rendered = RenderToBitmap(visual);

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
