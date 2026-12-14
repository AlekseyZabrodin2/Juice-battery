using System.Text;
using Juice.Core.Models;
using Juice.Infrastructure.Bluetooth;

namespace Juice.UI.Wpf.Diagnostics;

public static class BluetoothDiagnosticFormatter
{
    public static string Format(
        DateTimeOffset timestamp,
        IReadOnlyList<BluetoothPnpNode> nodes,
        IReadOnlyList<DeviceBatteryInfo> devices)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"=== Juice Stage 3 · Bluetooth PnP Diagnostic ({timestamp.ToLocalTime():yyyy-MM-dd HH:mm:ss}) ===");
        sb.AppendLine();

        sb.AppendLine($"[1] PnP-узлы BTHENUM — найдено: {nodes.Count}");
        foreach (var node in nodes.OrderBy(n => n.Address, StringComparer.Ordinal).ThenBy(n => n.InstanceId, StringComparer.Ordinal))
        {
            var connected = node.IsConnected switch
            {
                true => "True",
                false => "False",
                null => "-"
            };
            var battery = node.BatteryLevel.HasValue ? $"{node.BatteryLevel.Value}%" : "-";
            sb.AppendLine($"  Address={node.Address ?? "-"}  Connected={connected}  Battery={battery}");
            sb.AppendLine($"      Name:     {node.FriendlyName ?? "-"}");
            sb.AppendLine($"      Instance: {node.InstanceId}");
        }

        sb.AppendLine();
        sb.AppendLine($"[2] Устройства с зарядом (IDeviceBatteryProvider) — {devices.Count}");
        foreach (var device in devices)
        {
            var level = device.BatteryLevel.HasValue ? $"{device.BatteryLevel.Value}%" : "Н/Д (null)";
            sb.AppendLine($"  • {device.Name}");
            sb.AppendLine($"      DeviceId:        {device.DeviceId}");
            sb.AppendLine($"      DeviceType:      {device.DeviceType} ({device.ConnectionType})");
            sb.AppendLine($"      ConnectionState: {device.ConnectionState}");
            sb.AppendLine($"      BatteryLevel:    {level}");
            sb.AppendLine($"      LastUpdated:     {device.LastUpdated.ToLocalTime():HH:mm:ss}");
        }

        return sb.ToString();
    }
}
