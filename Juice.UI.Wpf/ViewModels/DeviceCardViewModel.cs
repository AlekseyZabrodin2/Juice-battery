using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Juice.Core.Enums;
using Juice.Core.Models;

namespace Juice.UI.Wpf.ViewModels;

public sealed partial class DeviceCardViewModel : ObservableObject
{
    [ObservableProperty]
    private string _deviceId = string.Empty;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _subtitle = string.Empty;

    [ObservableProperty]
    private string _batteryText = "—";

    [ObservableProperty]
    private Brush _batteryBrush = Theme.BatteryStale;

    [ObservableProperty]
    private Brush _stateBrush = Theme.StateUnknown;

    [ObservableProperty]
    private string _stateText = string.Empty;

    [ObservableProperty]
    private string _batteryStatusText = string.Empty;

    [ObservableProperty]
    private string _updatedTimeText = string.Empty;

    [ObservableProperty]
    private string _nextRefreshText = string.Empty;

    public void Update(DeviceBatteryInfo device, int lowThreshold, int criticalThreshold)
    {
        DeviceId = device.DeviceId;
        Name = device.Name;
        Subtitle = $"{DescribeType(device.DeviceType)} · {DescribeConnection(device.ConnectionType)}";

        BatteryText = device.BatteryLevel is { } level ? $"{level}%" : "Н/Д";
        BatteryBrush = Theme.BatteryLevelBrush(
            device.BatteryLevel,
            device.ConnectionState,
            lowThreshold,
            criticalThreshold);

        (StateBrush, StateText) = device.ConnectionState switch
        {
            DeviceConnectionState.Connected => (Theme.StateConnected, "Подключено"),
            DeviceConnectionState.Sleeping => (Theme.StateSleeping, "Нет связи"),
            DeviceConnectionState.Disconnected => (Theme.StateDisconnected, "Не в сети"),
            _ => (Theme.StateUnknown, "Состояние неизвестно")
        };

        BatteryStatusText = $"Батарея: {DescribeStatus(device.Status)}";
        UpdatedTimeText = $"Обновлено: {device.LastUpdated.ToLocalTime():HH:mm:ss}";
    }

    public void SetNextRefresh(string text) => NextRefreshText = text;

    private static string DescribeType(BatteryDeviceType type) => type switch
    {
        BatteryDeviceType.Mouse => "Мышь",
        BatteryDeviceType.Keyboard => "Клавиатура",
        BatteryDeviceType.Headphones => "Наушники",
        BatteryDeviceType.Headset => "Гарнитура",
        _ => "Устройство"
    };

    private static string DescribeConnection(BatteryConnectionType type) => type switch
    {
        BatteryConnectionType.WirelessReceiver => "USB-адаптер",
        BatteryConnectionType.Bluetooth => "Bluetooth",
        BatteryConnectionType.Usb => "USB",
        _ => "связь неизвестна"
    };

    private static string DescribeStatus(BatteryStatus status) => status switch
    {
        BatteryStatus.Discharging => "разряжается",
        BatteryStatus.Charging => "заряжается",
        BatteryStatus.Full => "полная",
        _ => "нет данных"
    };
}
