using System.Text.RegularExpressions;
using HidSharp;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Juice.Infrastructure.Logitech;

public interface ILogitechReceiverScanner
{
    IReadOnlyList<LogitechHidInterfaceDiagnostic> InspectInterfaces();

    IReadOnlyList<HidppDevice> OpenReceivers(byte softwareId = HidppProtocol.DefaultSoftwareId);

    /// <summary>
    /// Opens a passive reader for receiver error replies (0x8F) on the short collection of the same
    /// receiver interface as <paramref name="longDevicePath"/>. Never writes to the short collection.
    /// </summary>
    IReceiverErrorSource OpenReceiverErrorSource(string longDevicePath, byte softwareId = HidppProtocol.DefaultSoftwareId);
}

public sealed class LogitechReceiverScanner : ILogitechReceiverScanner
{
    private static readonly Regex InterfacePathRegex = new(
        @"mi_(?<mi>[0-9a-f]{2})(?:&col[0-9a-f]{2})?#(?<inst>[^#]+)#",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly ILogger<LogitechReceiverScanner> _logger;
    private readonly ILoggerFactory _loggerFactory;
    private readonly HashSet<int> _supportedReceiverProductIds;
    private readonly TimeSpan _requestTimeout;

    public LogitechReceiverScanner(
        ILogger<LogitechReceiverScanner>? logger = null,
        ILoggerFactory? loggerFactory = null,
        IEnumerable<int>? supportedReceiverProductIds = null,
        TimeSpan? requestTimeout = null)
    {
        _logger = logger ?? NullLogger<LogitechReceiverScanner>.Instance;
        _loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;
        _supportedReceiverProductIds = supportedReceiverProductIds is not null
            ? [.. supportedReceiverProductIds]
            : [HidppProtocol.LogiBoltReceiverProductId, HidppProtocol.LogiUnifyingReceiverProductId];
        _requestTimeout = requestTimeout ?? TimeSpan.FromMilliseconds(800);
    }

    public IReadOnlyList<LogitechHidInterfaceDiagnostic> InspectInterfaces()
    {
        var diagnostics = new List<LogitechHidInterfaceDiagnostic>();
        var hidDevices = DeviceList.Local.GetHidDevices(vendorID: HidppProtocol.LogitechVendorId);

        foreach (var hid in hidDevices)
        {
            diagnostics.Add(EvaluateDevice(hid).Diagnostic);
        }

        return diagnostics;
    }

    public IReadOnlyList<HidppDevice> OpenReceivers(byte softwareId = HidppProtocol.DefaultSoftwareId)
    {
        var opened = new List<HidppDevice>();
        var hidDevices = DeviceList.Local.GetHidDevices(vendorID: HidppProtocol.LogitechVendorId);

        foreach (var hid in hidDevices)
        {
            var (diagnostic, isMatch) = EvaluateDevice(hid);
            if (!isMatch)
            {
                _logger.LogDebug(
                    "Skipping HID interface {Path} (PID 0x{Pid:X4}): {Reason}",
                    diagnostic.DevicePath,
                    diagnostic.ProductId,
                    diagnostic.SelectionReason);
                continue;
            }

            try
            {
                var receiverKey = BuildReceiverKey(hid);
                var transport = HidSharpTransport.Open(hid, receiverKey);
                var deviceLogger = _loggerFactory.CreateLogger<HidppDevice>();
                var hidppDevice = new HidppDevice(transport, deviceLogger, softwareId, _requestTimeout);

                _logger.LogInformation(
                    "Opened Logitech HID++ long interface: {ProductName} (VID 0x{Vid:X4}, PID 0x{Pid:X4}, Path: {Path})",
                    diagnostic.ProductName,
                    diagnostic.VendorId,
                    diagnostic.ProductId,
                    diagnostic.DevicePath);

                opened.Add(hidppDevice);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "Failed to open Logitech HID++ long interface at {Path}",
                    hid.DevicePath);
            }
        }

        return opened;
    }

    public IReceiverErrorSource OpenReceiverErrorSource(string longDevicePath, byte softwareId = HidppProtocol.DefaultSoftwareId)
    {
        var key = ReceiverInterfaceKey(longDevicePath);
        if (key is null)
        {
            return NullReceiverErrorSource.Instance;
        }

        var shortCollections = new List<HidDevice>();
        foreach (var hid in DeviceList.Local.GetHidDevices(vendorID: HidppProtocol.LogitechVendorId))
        {
            if (!_supportedReceiverProductIds.Contains(hid.ProductID) ||
                ReceiverInterfaceKey(hid.DevicePath) != key ||
                !HasShortHidppUsage(hid))
            {
                continue;
            }

            shortCollections.Add(hid);
        }

        return shortCollections.Count == 0
            ? NullReceiverErrorSource.Instance
            : LogitechReceiverErrorListener.Open(shortCollections, softwareId, _logger);
    }

    /// <summary>
    /// Identifies one receiver USB interface: "mi_NN" plus the container instance, ignoring "&amp;colNN" and the
    /// per-collection suffix. The long (col02) and short (col01) collections of the same interface share this key.
    /// </summary>
    internal static string? ReceiverInterfaceKey(string? devicePath)
    {
        var match = InterfacePathRegex.Match(devicePath ?? string.Empty);
        if (!match.Success)
        {
            return null;
        }

        var instance = match.Groups["inst"].Value;
        var lastAmpersand = instance.LastIndexOf('&');
        var container = lastAmpersand > 0 ? instance[..lastAmpersand] : instance;
        return $"{match.Groups["mi"].Value}|{container}".ToLowerInvariant();
    }

    private static bool HasShortHidppUsage(HidDevice hid)
    {
        const uint shortUsage = ((uint)HidppProtocol.VendorUsagePage << 16) | HidppProtocol.ShortHidppUsage;
        try
        {
            return hid.GetReportDescriptor().DeviceItems
                .SelectMany(item => item.Usages.GetAllValues())
                .Contains(shortUsage);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private (LogitechHidInterfaceDiagnostic Diagnostic, bool IsMatch) EvaluateDevice(HidDevice hid)
    {
        var productName = SafeGetProductName(hid);
        var maxIn = SafeGetMaxLength(hid.GetMaxInputReportLength);
        var maxOut = SafeGetMaxLength(hid.GetMaxOutputReportLength);

        var usageStrings = new List<string>();
        var rawUsages = new List<uint>();
        var inputReportIds = new List<byte>();
        var outputReportIds = new List<byte>();

        var hasInputReport11Length20 = false;
        var hasOutputReport11Length20 = false;

        try
        {
            var descriptor = hid.GetReportDescriptor();

            foreach (var item in descriptor.DeviceItems)
            {
                foreach (var u in item.Usages.GetAllValues())
                {
                    rawUsages.Add(u);
                    var page = (ushort)(u >> 16);
                    var usage = (ushort)(u & 0xFFFF);
                    usageStrings.Add($"0x{page:X4}:0x{usage:X4}");
                }
            }

            foreach (var r in descriptor.InputReports)
            {
                inputReportIds.Add(r.ReportID);
                if (r.ReportID == HidppProtocol.LongReportId && r.Length == HidppProtocol.LongReportLength)
                {
                    hasInputReport11Length20 = true;
                }
            }

            foreach (var r in descriptor.OutputReports)
            {
                outputReportIds.Add(r.ReportID);
                if (r.ReportID == HidppProtocol.LongReportId && r.Length == HidppProtocol.LongReportLength)
                {
                    hasOutputReport11Length20 = true;
                }
            }
        }
        catch (Exception ex)
        {
            var failedDiag = new LogitechHidInterfaceDiagnostic(
                DevicePath: hid.DevicePath,
                VendorId: hid.VendorID,
                ProductId: hid.ProductID,
                ProductName: productName,
                Usages: usageStrings,
                InputReportIds: inputReportIds,
                OutputReportIds: outputReportIds,
                MaxInputReportLength: maxIn,
                MaxOutputReportLength: maxOut,
                IsSelectedLongHidpp: false,
                SelectionReason: $"ReportDescriptor unavailable: {ex.GetType().Name}");

            return (failedDiag, false);
        }

        const uint expectedLongUsage = ((uint)HidppProtocol.VendorUsagePage << 16) | HidppProtocol.LongHidppUsage;
        const uint shortUsage = ((uint)HidppProtocol.VendorUsagePage << 16) | HidppProtocol.ShortHidppUsage;

        var isSupportedPid = _supportedReceiverProductIds.Contains(hid.ProductID);
        var hasVendorPage = rawUsages.Any(u => (ushort)(u >> 16) == HidppProtocol.VendorUsagePage);
        var hasLongUsage = rawUsages.Contains(expectedLongUsage);
        var hasShortUsage = rawUsages.Contains(shortUsage);

        string reason;
        var selected = false;

        if (!isSupportedPid)
        {
            reason = $"Skipped: PID 0x{hid.ProductID:X4} is not in target receiver list";
        }
        else if (!hasVendorPage)
        {
            reason = "Skipped: Usage Page is not 0xFF00";
        }
        else if (hasShortUsage && !hasLongUsage)
        {
            reason = "Skipped: short HID++ collection (Usage 0x0001)";
        }
        else if (!hasLongUsage)
        {
            reason = "Skipped: does not expose long HID++ Usage 0x0002";
        }
        else if (!hasInputReport11Length20 || !hasOutputReport11Length20 ||
                 maxIn < HidppProtocol.LongReportLength || maxOut < HidppProtocol.LongReportLength)
        {
            reason = $"Skipped: missing 20-byte Report ID 0x11 (MaxIn={maxIn}, MaxOut={maxOut})";
        }
        else
        {
            selected = true;
            reason = "Selected: UsagePage 0xFF00, Usage 0x0002, Report ID 0x11 (20 bytes)";
        }

        var diagnostic = new LogitechHidInterfaceDiagnostic(
            DevicePath: hid.DevicePath,
            VendorId: hid.VendorID,
            ProductId: hid.ProductID,
            ProductName: productName,
            Usages: usageStrings,
            InputReportIds: inputReportIds,
            OutputReportIds: outputReportIds,
            MaxInputReportLength: maxIn,
            MaxOutputReportLength: maxOut,
            IsSelectedLongHidpp: selected,
            SelectionReason: reason);

        return (diagnostic, selected);
    }

    // The "bolt:" prefix is kept for every receiver: it is part of the stored key (devices.json), and changing it
    // would orphan remembered devices. The key only has to identify the receiver instance.
    private static string BuildReceiverKey(HidDevice hid)
    {
        try
        {
            var serial = hid.GetSerialNumber();
            if (!string.IsNullOrWhiteSpace(serial))
            {
                return $"bolt:{hid.VendorID:X4}:{hid.ProductID:X4}:{serial.Trim()}";
            }
        }
        catch
        {
            // Receiver may not expose a USB string serial descriptor; fall back to container key.
        }

        // Normalize away collection suffix (&col02...) so receiver key identifies the USB receiver instance.
        var path = hid.DevicePath ?? string.Empty;
        var colIdx = path.IndexOf("&col", StringComparison.OrdinalIgnoreCase);
        var normalized = colIdx > 0 ? path[..colIdx] : path;
        return $"bolt:{hid.VendorID:X4}:{hid.ProductID:X4}:{normalized.ToLowerInvariant()}";
    }

    private static string SafeGetProductName(HidDevice hid)
    {
        try
        {
            var name = hid.GetFriendlyName();
            if (!string.IsNullOrWhiteSpace(name))
            {
                return name.Trim();
            }
        }
        catch
        {
            // Ignore and try ProductName.
        }

        try
        {
            var name = hid.GetProductName();
            if (!string.IsNullOrWhiteSpace(name))
            {
                return name.Trim();
            }
        }
        catch
        {
            // Ignore.
        }

        return $"Logitech HID (0x{hid.ProductID:X4})";
    }

    private static int SafeGetMaxLength(Func<int> getter)
    {
        try
        {
            return getter();
        }
        catch
        {
            return 0;
        }
    }
}
