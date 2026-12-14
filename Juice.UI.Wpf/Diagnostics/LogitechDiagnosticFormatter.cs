using System.Text;
using Juice.Infrastructure.Logitech;

namespace Juice.UI.Wpf.Diagnostics;

public static class LogitechDiagnosticFormatter
{
    public static string FormatReport(LogitechDiagnosticReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"=== Juice Stage 2 · Logitech HID++ Diagnostic ({report.Timestamp.ToLocalTime():yyyy-MM-dd HH:mm:ss}) ===");
        sb.AppendLine();

        sb.AppendLine($"[1] HID-интерфейсы Logitech (VID 0x046D) — найдено: {report.Interfaces.Count}");
        if (report.Interfaces.Count == 0)
        {
            sb.AppendLine("  (Интерфейсы Logitech не обнаружены)");
        }
        else
        {
            foreach (var iface in report.Interfaces)
            {
                var marker = iface.IsSelectedLongHidpp ? "[SELECTED]" : "[SKIP]    ";
                var usages = iface.Usages.Count > 0 ? string.Join(", ", iface.Usages) : "n/a";
                var inIds = iface.InputReportIds.Count > 0
                    ? string.Join(",", iface.InputReportIds.Select(id => $"0x{id:X2}"))
                    : "-";
                var outIds = iface.OutputReportIds.Count > 0
                    ? string.Join(",", iface.OutputReportIds.Select(id => $"0x{id:X2}"))
                    : "-";

                sb.AppendLine($"  {marker} VID=0x{iface.VendorId:X4} PID=0x{iface.ProductId:X4} ({iface.ProductName})");
                sb.AppendLine($"             Usages=[{usages}] InReports=[{inIds}] OutReports=[{outIds}] MaxIn={iface.MaxInputReportLength} MaxOut={iface.MaxOutputReportLength}");
                sb.AppendLine($"             Reason: {iface.SelectionReason}");
                sb.AppendLine($"             Path:   {iface.DevicePath}");
            }
        }

        sb.AppendLine();
        sb.AppendLine($"[2] Слоты приёмника HID++ (1..6)");
        if (report.Slots.Count == 0)
        {
            sb.AppendLine("  (Подходящий long-интерфейс приёмника 0xFF00/0x0002 не открыт)");
        }
        else
        {
            foreach (var slot in report.Slots)
            {
                var f1004 = slot.Feature1004Index.HasValue ? $"0x{slot.Feature1004Index.Value:X2}" : "-";
                var f1000 = slot.Feature1000Index.HasValue ? $"0x{slot.Feature1000Index.Value:X2}" : "-";
                var level = slot.BatteryLevel.HasValue ? $"{slot.BatteryLevel.Value}%" : "null";
                sb.AppendLine($"  Slot {slot.SlotIndex}: {slot.StatusSummary} | 0x1004 idx={f1004} | 0x1000 idx={f1000} | Device={slot.DeviceName ?? "-"} ({slot.DeviceId ?? "-"}) | Battery={level} [{slot.BatteryStatus}]");
            }
        }

        sb.AppendLine();
        sb.AppendLine($"[3] Итоговые устройства (IDeviceBatteryProvider) — {report.Devices.Count}");
        foreach (var dev in report.Devices)
        {
            var levelText = dev.BatteryLevel.HasValue ? $"{dev.BatteryLevel.Value}%" : "Н/Д (null)";
            sb.AppendLine($"  • {dev.Name}");
            sb.AppendLine($"      DeviceId:        {dev.DeviceId}");
            sb.AppendLine($"      DeviceType:      {dev.DeviceType} ({dev.ConnectionType})");
            sb.AppendLine($"      ConnectionState: {dev.ConnectionState}");
            sb.AppendLine($"      BatteryLevel:    {levelText}");
            sb.AppendLine($"      BatteryStatus:   {dev.Status}");
            sb.AppendLine($"      LastUpdated:     {dev.LastUpdated.ToLocalTime():HH:mm:ss}");
        }

        return sb.ToString();
    }
}
