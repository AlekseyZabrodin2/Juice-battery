using Juice.Core.Enums;

namespace Juice.Infrastructure.Logitech;

public enum HidppErrorProtocol
{
    None = 0,
    Hidpp10 = 1,
    Hidpp20 = 2
}

public enum HidppMatchStatus
{
    Ignored = 0,
    MatchedResponse = 1,
    MatchedError = 2
}

public sealed record HidppError(
    HidppErrorProtocol Protocol,
    byte ErrorCode)
{
    public bool IsDeviceOffline =>
        (Protocol == HidppErrorProtocol.Hidpp10 &&
         (ErrorCode == HidppProtocol.Hidpp10ErrConnectFail ||
          ErrorCode == HidppProtocol.Hidpp10ErrResourceError)) ||
        (Protocol == HidppErrorProtocol.Hidpp20 &&
         ErrorCode == HidppProtocol.Hidpp20ErrHardwareError);

    public bool IsUnknownDevice =>
        Protocol == HidppErrorProtocol.Hidpp10 &&
        (ErrorCode == HidppProtocol.Hidpp10ErrUnknownDevice ||
         ErrorCode == HidppProtocol.Hidpp10ErrInvalidAddress ||
         ErrorCode == HidppProtocol.Hidpp10ErrInvalidSubId);

    public bool IsBusy =>
        (Protocol == HidppErrorProtocol.Hidpp10 && ErrorCode == HidppProtocol.Hidpp10ErrBusy) ||
        (Protocol == HidppErrorProtocol.Hidpp20 && ErrorCode == HidppProtocol.Hidpp20ErrBusy);

    public bool IsInvalidFeatureIndex =>
        Protocol == HidppErrorProtocol.Hidpp20 &&
        ErrorCode == HidppProtocol.Hidpp20ErrInvalidFeatureIndex;

    public bool IsUnsupported =>
        Protocol == HidppErrorProtocol.Hidpp20 &&
        (ErrorCode == HidppProtocol.Hidpp20ErrUnsupported ||
         ErrorCode == HidppProtocol.Hidpp20ErrInvalidFunctionId);

    public override string ToString() =>
        $"{Protocol} error 0x{ErrorCode:X2}";
}

public sealed record HidppFrameMatch(
    HidppMatchStatus Status,
    byte[] Payload,
    HidppError? Error = null)
{
    public static readonly HidppFrameMatch Ignored = new(HidppMatchStatus.Ignored, []);
}

public sealed record HidppCommandResult(
    bool IsSuccess,
    byte[] Payload,
    HidppError? Error = null,
    bool IsTimedOut = false)
{
    public static HidppCommandResult Success(byte[] payload) =>
        new(true, payload);

    public static HidppCommandResult ProtocolError(HidppError error) =>
        new(false, [], error, false);

    public static HidppCommandResult Timeout() =>
        new(false, [], null, true);
}

public readonly record struct HidppFeatureInfo(
    byte FeatureIndex,
    byte FeatureType,
    byte FeatureVersion)
{
    public bool IsSupported => FeatureIndex != 0;
}

public sealed record HidppDeviceIdentity(
    byte EntityCount,
    string UnitId,
    string ModelId,
    bool SupportsSerialNumber,
    byte TransportMask,
    string? SerialNumber = null)
{
    public string BuildStableDeviceId(byte fallbackSlot)
    {
        if (!string.IsNullOrWhiteSpace(SerialNumber))
        {
            return $"logitech:sn:{SerialNumber.Trim()}";
        }

        if (!string.IsNullOrWhiteSpace(UnitId) && UnitId != "00000000")
        {
            return $"logitech:unit:{UnitId}";
        }

        if (!string.IsNullOrWhiteSpace(ModelId) && ModelId != "000000000000")
        {
            return $"logitech:model:{ModelId}:slot:{fallbackSlot}";
        }

        return $"logitech:slot:{fallbackSlot}";
    }
}

public readonly record struct HidppUnifiedBatteryCapabilities(
    byte SupportedLevelsMask,
    bool IsRechargeable,
    bool SupportsPercentage);

public sealed record HidppBatteryReading(
    int? BatteryLevel,
    BatteryStatus Status,
    ushort FeatureId,
    byte FeatureIndex,
    byte RawStatusByte);

public sealed record LogitechHidInterfaceDiagnostic(
    string DevicePath,
    int VendorId,
    int ProductId,
    string ProductName,
    IReadOnlyList<string> Usages,
    IReadOnlyList<byte> InputReportIds,
    IReadOnlyList<byte> OutputReportIds,
    int MaxInputReportLength,
    int MaxOutputReportLength,
    bool IsSelectedLongHidpp,
    string SelectionReason);

public sealed record LogitechSlotDiagnostic(
    byte SlotIndex,
    string StatusSummary,
    byte? Feature1004Index,
    byte? Feature1000Index,
    string? DeviceId,
    string? DeviceName,
    int? BatteryLevel,
    BatteryStatus BatteryStatus,
    DeviceConnectionState ConnectionState);

/// <summary>
/// HID++ 1.0 error reply (0x8F) received from the receiver on the short collection, addressed to a request of this SoftwareId.
/// </summary>
public sealed record HidppReceiverErrorFrame(
    byte SlotIndex,
    byte FeatureIndex,
    byte FunctionId,
    byte SoftwareId,
    HidppError Error);

/// <summary>
/// Known paired device persisted between application runs, used to show a sleeping/off device after cold start.
/// </summary>
public sealed record LogitechKnownDeviceRecord(
    string ReceiverKey,
    byte SlotIndex,
    string DeviceId,
    string Name,
    string? Model,
    BatteryDeviceType DeviceType,
    int? LastBatteryLevel,
    BatteryStatus LastBatteryStatus,
    DateTimeOffset LastUpdated);

public sealed record LogitechDiagnosticReport(
    DateTimeOffset Timestamp,
    IReadOnlyList<LogitechHidInterfaceDiagnostic> Interfaces,
    IReadOnlyList<LogitechSlotDiagnostic> Slots,
    IReadOnlyList<Juice.Core.Models.DeviceBatteryInfo> Devices);
