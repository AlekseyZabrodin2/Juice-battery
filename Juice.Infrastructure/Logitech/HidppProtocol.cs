using System.Text;
using Juice.Core.Enums;

namespace Juice.Infrastructure.Logitech;

/// <summary>
/// Pure HID++ 2.0 frame builder and parser with zero I/O dependencies.
/// </summary>
public static class HidppProtocol
{
    public const int LogitechVendorId = 0x046D;
    public const int LogiBoltReceiverProductId = 0xC548;

    /// <summary>Unifying receiver: same HID++ 2.0 long reports and device slots 1..6 as Bolt.</summary>
    public const int LogiUnifyingReceiverProductId = 0xC52B;

    public const ushort VendorUsagePage = 0xFF00;
    public const ushort ShortHidppUsage = 0x0001;
    public const ushort LongHidppUsage = 0x0002;

    public const byte ShortReportId = 0x10;
    public const byte LongReportId = 0x11;

    public const int ShortReportLength = 7;
    public const int LongReportLength = 20;
    public const int LongPayloadLength = 16;

    public const byte DefaultSoftwareId = 0x0B;
    public const byte ReceiverDeviceIndex = 0xFF;
    public const byte MinDeviceSlot = 0x01;
    public const byte MaxDeviceSlot = 0x06;

    // Root & identity features
    public const ushort FeatureRoot = 0x0000;
    public const ushort FeatureFeatureSet = 0x0001;
    public const ushort FeatureDeviceInformation = 0x0003;
    public const ushort FeatureDeviceTypeAndName = 0x0005;

    // Battery features
    public const ushort FeatureBatteryLevelStatus = 0x1000;
    public const ushort FeatureUnifiedBattery = 0x1004;

    // Error markers in report[2]
    public const byte ErrorSubIdHidpp10 = 0x8F;
    public const byte ErrorFeatureIndexHidpp20 = 0xFF;

    // HID++ 1.0 error codes
    public const byte Hidpp10ErrInvalidSubId = 0x01;
    public const byte Hidpp10ErrInvalidAddress = 0x02;
    public const byte Hidpp10ErrInvalidValue = 0x03;
    public const byte Hidpp10ErrConnectFail = 0x04;
    public const byte Hidpp10ErrTooManyDevices = 0x05;
    public const byte Hidpp10ErrAlreadyExists = 0x06;
    public const byte Hidpp10ErrBusy = 0x07;
    public const byte Hidpp10ErrUnknownDevice = 0x08;
    public const byte Hidpp10ErrResourceError = 0x09;

    // HID++ 2.0 error codes
    public const byte Hidpp20ErrUnknown = 0x01;
    public const byte Hidpp20ErrInvalidArgument = 0x02;
    public const byte Hidpp20ErrOutOfRange = 0x03;
    public const byte Hidpp20ErrHardwareError = 0x04;
    public const byte Hidpp20ErrNotAllowed = 0x05;
    public const byte Hidpp20ErrInvalidFeatureIndex = 0x06;
    public const byte Hidpp20ErrInvalidFunctionId = 0x07;
    public const byte Hidpp20ErrBusy = 0x08;
    public const byte Hidpp20ErrUnsupported = 0x09;

    // IRoot (0x0000) functions
    public const byte RootFnGetFeature = 0x00;
    public const byte RootFnPing = 0x01;

    // DeviceInformation (0x0003) functions
    public const byte DeviceInfoFnGetDeviceInfo = 0x00;
    public const byte DeviceInfoFnGetFwInfo = 0x01;
    public const byte DeviceInfoFnGetSerialNumber = 0x02;

    // DeviceTypeAndName (0x0005) functions
    public const byte DeviceNameFnGetCount = 0x00;
    public const byte DeviceNameFnGetNameChunk = 0x01;
    public const byte DeviceNameFnGetType = 0x02;

    // UnifiedBattery (0x1004) functions
    public const byte UnifiedBatteryFnGetCapabilities = 0x00;
    public const byte UnifiedBatteryFnGetStatus = 0x01;

    // BatteryLevelStatus (0x1000) functions
    public const byte BatteryLevelFnGetStatus = 0x00;

    public static byte PackFunctionAndSoftwareId(byte functionId, byte softwareId)
    {
        if (functionId > 0x0F)
        {
            throw new ArgumentOutOfRangeException(nameof(functionId), functionId, "HID++ FunctionId must be in range 0x00..0x0F.");
        }

        if (softwareId is < 0x01 or > 0x0F)
        {
            throw new ArgumentOutOfRangeException(nameof(softwareId), softwareId, "HID++ SoftwareId must be in range 0x01..0x0F.");
        }

        return (byte)((functionId << 4) | softwareId);
    }

    public static (byte FunctionId, byte SoftwareId) UnpackFunctionAndSoftwareId(byte packed) =>
        ((byte)((packed >> 4) & 0x0F), (byte)(packed & 0x0F));

    public static byte[] BuildLongRequest(
        byte deviceIndex,
        byte featureIndex,
        byte functionId,
        byte softwareId = DefaultSoftwareId,
        ReadOnlySpan<byte> parameters = default)
    {
        if (parameters.Length > LongPayloadLength)
        {
            throw new ArgumentOutOfRangeException(
                nameof(parameters),
                parameters.Length,
                $"HID++ long report supports at most {LongPayloadLength} parameter bytes.");
        }

        var frame = new byte[LongReportLength];
        frame[0] = LongReportId;
        frame[1] = deviceIndex;
        frame[2] = featureIndex;
        frame[3] = PackFunctionAndSoftwareId(functionId, softwareId);

        if (!parameters.IsEmpty)
        {
            parameters.CopyTo(frame.AsSpan(4));
        }

        return frame;
    }

    public static byte[] BuildGetFeatureRequest(
        byte deviceIndex,
        ushort featureId,
        byte softwareId = DefaultSoftwareId)
    {
        Span<byte> parameters =
        [
            (byte)(featureId >> 8),
            (byte)(featureId & 0xFF)
        ];

        return BuildLongRequest(deviceIndex, featureIndex: 0x00, RootFnGetFeature, softwareId, parameters);
    }

    public static byte[] BuildPingRequest(
        byte deviceIndex,
        byte pingData = 0x5A,
        byte softwareId = DefaultSoftwareId)
    {
        Span<byte> parameters = [0x00, 0x00, pingData];
        return BuildLongRequest(deviceIndex, featureIndex: 0x00, RootFnPing, softwareId, parameters);
    }

    public static byte[] BuildGetDeviceInfoRequest(
        byte deviceIndex,
        byte featureIndex,
        byte softwareId = DefaultSoftwareId) =>
        BuildLongRequest(deviceIndex, featureIndex, DeviceInfoFnGetDeviceInfo, softwareId);

    public static byte[] BuildGetSerialNumberRequest(
        byte deviceIndex,
        byte featureIndex,
        byte softwareId = DefaultSoftwareId) =>
        BuildLongRequest(deviceIndex, featureIndex, DeviceInfoFnGetSerialNumber, softwareId);

    public static byte[] BuildGetDeviceNameCountRequest(
        byte deviceIndex,
        byte featureIndex,
        byte softwareId = DefaultSoftwareId) =>
        BuildLongRequest(deviceIndex, featureIndex, DeviceNameFnGetCount, softwareId);

    public static byte[] BuildGetDeviceNameChunkRequest(
        byte deviceIndex,
        byte featureIndex,
        byte charIndex,
        byte softwareId = DefaultSoftwareId)
    {
        Span<byte> parameters = [charIndex];
        return BuildLongRequest(deviceIndex, featureIndex, DeviceNameFnGetNameChunk, softwareId, parameters);
    }

    public static byte[] BuildGetDeviceTypeRequest(
        byte deviceIndex,
        byte featureIndex,
        byte softwareId = DefaultSoftwareId) =>
        BuildLongRequest(deviceIndex, featureIndex, DeviceNameFnGetType, softwareId);

    public static byte[] BuildUnifiedBatteryCapabilitiesRequest(
        byte deviceIndex,
        byte featureIndex,
        byte softwareId = DefaultSoftwareId) =>
        BuildLongRequest(deviceIndex, featureIndex, UnifiedBatteryFnGetCapabilities, softwareId);

    public static byte[] BuildUnifiedBatteryStatusRequest(
        byte deviceIndex,
        byte featureIndex,
        byte softwareId = DefaultSoftwareId) =>
        BuildLongRequest(deviceIndex, featureIndex, UnifiedBatteryFnGetStatus, softwareId);

    public static byte[] BuildBatteryLevelStatus1000Request(
        byte deviceIndex,
        byte featureIndex,
        byte softwareId = DefaultSoftwareId) =>
        BuildLongRequest(deviceIndex, featureIndex, BatteryLevelFnGetStatus, softwareId);

    /// <summary>
    /// Parses a HID++ 1.0 error reply (0x8F) from the short collection (Report ID 0x10).
    /// The receiver answers on this channel for silent or empty slots, so it is the only source
    /// that tells "device exists but has no link" (ConnectFail) from "empty slot" (ResourceError / UnknownDevice).
    /// Frames for other SoftwareIds (e.g. Logi Options+) are ignored. Returns null for anything else.
    /// </summary>
    public static HidppReceiverErrorFrame? ParseReceiverErrorFrame(
        ReadOnlySpan<byte> frame,
        byte softwareId = DefaultSoftwareId)
    {
        if (frame.Length < ShortReportLength || frame[0] != ShortReportId || frame[2] != ErrorSubIdHidpp10)
        {
            return null;
        }

        var (functionId, frameSoftwareId) = UnpackFunctionAndSoftwareId(frame[4]);
        if (frameSoftwareId != softwareId)
        {
            return null;
        }

        return new HidppReceiverErrorFrame(
            SlotIndex: frame[1],
            FeatureIndex: frame[3],
            FunctionId: functionId,
            SoftwareId: frameSoftwareId,
            Error: new HidppError(HidppErrorProtocol.Hidpp10, frame[5]));
    }

    /// <summary>
    /// Matches an incoming HID report against an expected request tuple (DeviceIndex, FeatureIndex, FunctionId, SoftwareId).
    /// Handles normal HID++ 2.0 long replies as well as HID++ 2.0 (0xFF) and HID++ 1.0 (0x8F) error frames.
    /// Unrelated traffic (e.g. Logi Options+ with another SoftwareId or spontaneous events with SoftwareId 0x00) is ignored.
    /// </summary>
    public static HidppFrameMatch MatchResponse(
        ReadOnlySpan<byte> frame,
        byte expectedDeviceIndex,
        byte expectedFeatureIndex,
        byte expectedFunctionId,
        byte expectedSoftwareId = DefaultSoftwareId)
    {
        if (frame.Length < ShortReportLength)
        {
            return HidppFrameMatch.Ignored;
        }

        var reportId = frame[0];
        if (reportId != LongReportId && reportId != ShortReportId)
        {
            return HidppFrameMatch.Ignored;
        }

        if (reportId == LongReportId && frame.Length < LongReportLength)
        {
            return HidppFrameMatch.Ignored;
        }

        if (frame[1] != expectedDeviceIndex)
        {
            return HidppFrameMatch.Ignored;
        }

        var expectedFuncAndSw = PackFunctionAndSoftwareId(expectedFunctionId, expectedSoftwareId);

        // Check HID++ 2.0 (0xFF) and HID++ 1.0 (0x8F) error frames:
        // frame[2] = 0xFF or 0x8F
        // frame[3] = original FeatureIndex
        // frame[4] = original (FunctionId << 4) | SoftwareId
        // frame[5] = ErrorCode
        if (frame[2] == ErrorFeatureIndexHidpp20 || frame[2] == ErrorSubIdHidpp10)
        {
            if (frame[3] != expectedFeatureIndex || frame[4] != expectedFuncAndSw)
            {
                return HidppFrameMatch.Ignored;
            }

            var protocol = frame[2] == ErrorFeatureIndexHidpp20
                ? HidppErrorProtocol.Hidpp20
                : HidppErrorProtocol.Hidpp10;

            return new HidppFrameMatch(
                HidppMatchStatus.MatchedError,
                [],
                new HidppError(protocol, frame[5]));
        }

        // Normal replies must be long HID++ 2.0 reports (0x11)
        if (reportId != LongReportId)
        {
            return HidppFrameMatch.Ignored;
        }

        if (frame[2] != expectedFeatureIndex || frame[3] != expectedFuncAndSw)
        {
            return HidppFrameMatch.Ignored;
        }

        var payload = frame.Slice(4, LongPayloadLength).ToArray();
        return new HidppFrameMatch(HidppMatchStatus.MatchedResponse, payload);
    }

    public static HidppFeatureInfo ParseGetFeatureResponse(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 3)
        {
            throw new ArgumentException("Payload for GetFeature must contain at least 3 bytes.", nameof(payload));
        }

        return new HidppFeatureInfo(
            FeatureIndex: payload[0],
            FeatureType: payload[1],
            FeatureVersion: payload[2]);
    }

    public static (byte ProtocolMajor, byte TargetSoftware, byte PingEcho) ParsePingResponse(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 3)
        {
            throw new ArgumentException("Payload for Ping must contain at least 3 bytes.", nameof(payload));
        }

        return (payload[0], payload[1], payload[2]);
    }

    public static HidppDeviceIdentity ParseDeviceInfoResponse(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 15)
        {
            throw new ArgumentException("Payload for DeviceInformation.GetDeviceInfo must contain at least 15 bytes.", nameof(payload));
        }

        var entityCount = payload[0];
        var unitId = Convert.ToHexString(payload.Slice(1, 4));
        var transportMask = payload[6];
        var modelId = Convert.ToHexString(payload.Slice(7, 6));
        var supportsSerial = (payload[14] & 0x01) != 0;

        return new HidppDeviceIdentity(
            EntityCount: entityCount,
            UnitId: unitId,
            ModelId: modelId,
            SupportsSerialNumber: supportsSerial,
            TransportMask: transportMask);
    }

    public static string? ParseSerialNumberResponse(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 12)
        {
            return null;
        }

        var slice = payload.Slice(0, 12);
        var end = slice.IndexOf((byte)0);
        if (end >= 0)
        {
            slice = slice.Slice(0, end);
        }

        if (slice.IsEmpty)
        {
            return null;
        }

        foreach (var b in slice)
        {
            if (b is < 0x20 or > 0x7E)
            {
                return null;
            }
        }

        var serial = Encoding.ASCII.GetString(slice).Trim();
        return string.IsNullOrWhiteSpace(serial) ? null : serial;
    }

    public static byte ParseDeviceNameCountResponse(ReadOnlySpan<byte> payload)
    {
        if (payload.IsEmpty)
        {
            throw new ArgumentException("Payload for GetDeviceNameCount cannot be empty.", nameof(payload));
        }

        return payload[0];
    }

    public static BatteryDeviceType ParseDeviceTypeResponse(ReadOnlySpan<byte> payload)
    {
        if (payload.IsEmpty)
        {
            return BatteryDeviceType.Unknown;
        }

        return payload[0] switch
        {
            0 or 2 => BatteryDeviceType.Keyboard,
            3 or 4 or 5 => BatteryDeviceType.Mouse,
            8 => BatteryDeviceType.Headset,
            14 => BatteryDeviceType.Headphones,
            _ => BatteryDeviceType.Other
        };
    }

    public static HidppUnifiedBatteryCapabilities ParseUnifiedBatteryCapabilities(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 2)
        {
            throw new ArgumentException("Payload for UnifiedBattery.GetCapabilities must contain at least 2 bytes.", nameof(payload));
        }

        var supportedLevels = payload[0];
        var flags = payload[1];
        var isRechargeable = (flags & 0x01) != 0;
        var supportsPercentage = (flags & 0x02) != 0;

        return new HidppUnifiedBatteryCapabilities(supportedLevels, isRechargeable, supportsPercentage);
    }

    public static HidppBatteryReading ParseUnifiedBatteryStatus(
        ReadOnlySpan<byte> payload,
        byte featureIndex,
        bool supportsPercentage = true)
    {
        if (payload.Length < 3)
        {
            throw new ArgumentException("Payload for UnifiedBattery.GetStatus must contain at least 3 bytes.", nameof(payload));
        }

        var rawPercent = payload[0];
        var coarseLevel = payload[1];
        var rawStatus = payload[2];

        var status = MapChargingStatus(rawStatus);

        int? level = null;
        if (supportsPercentage && rawPercent <= 100)
        {
            // When status is invalid/error (5..7) and rawPercent is 0, treat level as unavailable rather than 0%.
            if (status != BatteryStatus.NotAvailable || rawPercent > 0)
            {
                level = rawPercent;
            }
        }
        else
        {
            level = MapCoarseBatteryBucket(coarseLevel);
        }

        return new HidppBatteryReading(
            BatteryLevel: level,
            Status: status,
            FeatureId: FeatureUnifiedBattery,
            FeatureIndex: featureIndex,
            RawStatusByte: rawStatus);
    }

    public static HidppBatteryReading ParseBatteryLevelStatus1000(
        ReadOnlySpan<byte> payload,
        byte featureIndex)
    {
        if (payload.Length < 3)
        {
            throw new ArgumentException("Payload for BatteryLevelStatus (0x1000) must contain at least 3 bytes.", nameof(payload));
        }

        var dischargeLevel = payload[0];
        var rawStatus = payload[2];
        var status = MapChargingStatus(rawStatus);

        int? level = status switch
        {
            BatteryStatus.Discharging when dischargeLevel <= 100 => dischargeLevel,
            BatteryStatus.Full => dischargeLevel is > 0 and <= 100 ? dischargeLevel : 100,
            BatteryStatus.Charging when dischargeLevel is > 0 and <= 100 => dischargeLevel,
            _ => null
        };

        return new HidppBatteryReading(
            BatteryLevel: level,
            Status: status,
            FeatureId: FeatureBatteryLevelStatus,
            FeatureIndex: featureIndex,
            RawStatusByte: rawStatus);
    }

    public static BatteryStatus MapChargingStatus(byte rawStatus) =>
        rawStatus switch
        {
            0 => BatteryStatus.Discharging,
            1 or 2 or 4 => BatteryStatus.Charging,
            3 => BatteryStatus.Full,
            _ => BatteryStatus.NotAvailable
        };

    private static int? MapCoarseBatteryBucket(byte coarseMask)
    {
        if ((coarseMask & 0x08) != 0)
        {
            return 90;
        }

        if ((coarseMask & 0x04) != 0)
        {
            return 50;
        }

        if ((coarseMask & 0x02) != 0)
        {
            return 20;
        }

        if ((coarseMask & 0x01) != 0)
        {
            return 5;
        }

        return null;
    }
}
