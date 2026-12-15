using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Juice.Core.Enums;
using Juice.Core.Models;

namespace Juice.UI.Wpf.Tray;

public partial class TrayToolTipControl : UserControl
{
    private static readonly Brush NameBrush = Frozen("#E6EDF3");
    private static readonly Brush SeparatorBrush = Frozen("#8B949E");

    public TrayToolTipControl()
    {
        InitializeComponent();
    }

    public event Action? PinClicked;
    public event Action? DragMoveRequested;

    public void SetPinned(bool pinned)
    {
        PinIconOutline.Visibility = pinned ? Visibility.Collapsed : Visibility.Visible;
        PinIconFilled.Visibility = pinned ? Visibility.Visible : Visibility.Collapsed;
        PinButton.ToolTip = pinned ? "Открепить панель" : "Закрепить панель";
        RootBorder.Cursor = pinned ? Cursors.SizeAll : Cursors.Arrow;
        RootBorder.ToolTip = pinned ? "Перетащите, чтобы переместить" : null;
    }

    private void RootBorder_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // Runs inside the TextBlock are not Visuals — do not walk VisualTreeHelper from OriginalSource.
        if (PinButton.IsMouseOver)
        {
            return;
        }

        DragMoveRequested?.Invoke();
    }

    /// <summary>Rebuilds the one-line tip. Must be called on the UI thread.</summary>
    public void Update(IReadOnlyList<DeviceBatteryInfo> devices, int lowThreshold, int criticalThreshold)
    {
        ArgumentNullException.ThrowIfNull(devices);

        LineText.Inlines.Clear();

        if (devices.Count == 0)
        {
            LineText.Inlines.Add(new Run("Устройства не найдены") { Foreground = NameBrush });
            return;
        }

        for (var i = 0; i < devices.Count; i++)
        {
            if (i > 0)
            {
                LineText.Inlines.Add(new Run(" · ") { Foreground = SeparatorBrush });
            }

            AppendDevice(devices[i], lowThreshold, criticalThreshold);
        }
    }

    private void PinButton_OnClick(object sender, RoutedEventArgs e)
    {
        PinClicked?.Invoke();
    }

    private void AppendDevice(DeviceBatteryInfo device, int lowThreshold, int criticalThreshold)
    {
        var levelText = device.BatteryLevel is { } value ? $"{value}%" : "Н/Д";
        var levelBrush = BrushFor(device, lowThreshold, criticalThreshold);

        var label = device.ConnectionState switch
        {
            DeviceConnectionState.Sleeping => $"{device.Name} {levelText} (нет связи)",
            DeviceConnectionState.Disconnected => $"{device.Name} {levelText} (не в сети)",
            _ => null
        };

        if (label is not null)
        {
            // Offline devices stay one grey phrase so the line does not look noisy.
            LineText.Inlines.Add(new Run(label) { Foreground = Theme.BatteryStale });
            return;
        }

        LineText.Inlines.Add(new Run($"{device.Name} ") { Foreground = NameBrush });
        LineText.Inlines.Add(new Run(levelText)
        {
            Foreground = levelBrush,
            FontWeight = FontWeights.SemiBold
        });
    }

    private static Brush BrushFor(DeviceBatteryInfo device, int lowThreshold, int criticalThreshold)
    {
        if (device.ConnectionState != DeviceConnectionState.Connected || device.BatteryLevel is not { } level)
        {
            return Theme.BatteryStale;
        }

        if (level <= criticalThreshold)
        {
            return Theme.StateDisconnected;
        }

        if (level <= lowThreshold)
        {
            return Theme.StateSleeping;
        }

        return Theme.StateConnected;
    }

    private static Brush Frozen(string hex)
    {
        var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        brush.Freeze();
        return brush;
    }
}
