using System.Text;
using Juice.Core.Enums;
using Juice.Infrastructure.Logitech;

namespace Juice.Tests.Logitech;

public sealed class HidppProtocolTests
{
    [Fact]
    public void BuildGetFeatureRequest_BuildsValid20ByteLongReportForUnifiedBattery()
    {
        var frame = HidppProtocol.BuildGetFeatureRequest(
            deviceIndex: 0x01,
            featureId: HidppProtocol.FeatureUnifiedBattery,
            softwareId: 0x0B);

        Assert.Equal(HidppProtocol.LongReportLength, frame.Length);
        Assert.Equal(HidppProtocol.LongReportId, frame[0]); // 0x11
        Assert.Equal(0x01, frame[1]); // DeviceIndex
        Assert.Equal(0x00, frame[2]); // IRoot FeatureIndex
        Assert.Equal(0x0B, frame[3]); // FunctionId 0x00 << 4 | SoftwareId 0x0B
        Assert.Equal(0x10, frame[4]); // Feature MSB (0x1004)
        Assert.Equal(0x04, frame[5]); // Feature LSB (0x1004)
        Assert.All(frame[6..], b => Assert.Equal(0x00, b));
    }

    [Theory]
    [InlineData(0x00)]
    [InlineData(0x10)]
    [InlineData(0xFF)]
    public void PackFunctionAndSoftwareId_InvalidSoftwareId_Throws(byte invalidSoftwareId)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            HidppProtocol.PackFunctionAndSoftwareId(0x00, invalidSoftwareId));
    }

    [Fact]
    public void MatchResponse_MatchingGetFeatureReply_ExtractsFeatureIndex()
    {
        var rawReply = new byte[20];
        rawReply[0] = 0x11; // Long report
        rawReply[1] = 0x01; // Slot 1
        rawReply[2] = 0x00; // IRoot
        rawReply[3] = 0x0B; // Fn 0, SwId 0x0B
        rawReply[4] = 0x06; // Resolved FeatureIndex = 0x06
        rawReply[5] = 0x00; // FeatureType
        rawReply[6] = 0x03; // FeatureVersion = 3

        var match = HidppProtocol.MatchResponse(
            rawReply,
            expectedDeviceIndex: 0x01,
            expectedFeatureIndex: 0x00,
            expectedFunctionId: 0x00,
            expectedSoftwareId: 0x0B);

        Assert.Equal(HidppMatchStatus.MatchedResponse, match.Status);
        var info = HidppProtocol.ParseGetFeatureResponse(match.Payload);
        Assert.True(info.IsSupported);
        Assert.Equal(0x06, info.FeatureIndex);
        Assert.Equal(0x03, info.FeatureVersion);
    }

    [Fact]
    public void MatchResponse_Hidpp20Error0xFF_MatchesEchoedRequestAndExtractsErrorCode()
    {
        var errorFrame = new byte[20];
        errorFrame[0] = 0x11;
        errorFrame[1] = 0x01; // Slot 1
        errorFrame[2] = 0xFF; // HID++ 2.0 Error marker
        errorFrame[3] = 0x06; // Echoed FeatureIndex
        errorFrame[4] = 0x1B; // Echoed FunctionId (0x01) << 4 | SoftwareId (0x0B)
        errorFrame[5] = HidppProtocol.Hidpp20ErrUnsupported; // 0x09

        var match = HidppProtocol.MatchResponse(
            errorFrame,
            expectedDeviceIndex: 0x01,
            expectedFeatureIndex: 0x06,
            expectedFunctionId: 0x01,
            expectedSoftwareId: 0x0B);

        Assert.Equal(HidppMatchStatus.MatchedError, match.Status);
        Assert.NotNull(match.Error);
        Assert.Equal(HidppErrorProtocol.Hidpp20, match.Error.Protocol);
        Assert.Equal(HidppProtocol.Hidpp20ErrUnsupported, match.Error.ErrorCode);
        Assert.True(match.Error.IsUnsupported);
    }

    [Fact]
    public void MatchResponse_Hidpp10Error0x8F_RecognizesReceiverResourceErrorAsDeviceOffline()
    {
        var errorFrame = new byte[20];
        errorFrame[0] = 0x11;
        errorFrame[1] = 0x01; // Slot 1
        errorFrame[2] = 0x8F; // HID++ 1.0 Error from Logi Bolt receiver when device is asleep
        errorFrame[3] = 0x00; // Echoed IRoot FeatureIndex
        errorFrame[4] = 0x1B; // Echoed Ping Fn (0x01) | SwId (0x0B)
        errorFrame[5] = HidppProtocol.Hidpp10ErrResourceError; // 0x09

        var match = HidppProtocol.MatchResponse(
            errorFrame,
            expectedDeviceIndex: 0x01,
            expectedFeatureIndex: 0x00,
            expectedFunctionId: 0x01,
            expectedSoftwareId: 0x0B);

        Assert.Equal(HidppMatchStatus.MatchedError, match.Status);
        Assert.NotNull(match.Error);
        Assert.Equal(HidppErrorProtocol.Hidpp10, match.Error.Protocol);
        Assert.True(match.Error.IsDeviceOffline);
    }

    [Theory]
    [InlineData(0x01, 0x06, 0x12)] // Different SoftwareId (0x02 from Logi Options+)
    [InlineData(0x01, 0x06, 0x00)] // Spontaneous event (SoftwareId 0x00, Function 0)
    [InlineData(0x02, 0x06, 0x1B)] // Different DeviceIndex (slot 2 instead of slot 1)
    [InlineData(0x01, 0x07, 0x1B)] // Different FeatureIndex (0x07 instead of 0x06)
    [InlineData(0x01, 0x06, 0x0B)] // Different FunctionId (0x00 instead of 0x01)
    public void MatchResponse_NonMatchingFrames_AreIgnored(byte deviceIdx, byte featureIdx, byte funcAndSw)
    {
        var frame = new byte[20];
        frame[0] = 0x11;
        frame[1] = deviceIdx;
        frame[2] = featureIdx;
        frame[3] = funcAndSw;
        frame[4] = 85;

        var match = HidppProtocol.MatchResponse(
            frame,
            expectedDeviceIndex: 0x01,
            expectedFeatureIndex: 0x06,
            expectedFunctionId: 0x01,
            expectedSoftwareId: 0x0B);

        Assert.Equal(HidppMatchStatus.Ignored, match.Status);
    }

    [Fact]
    public void MatchResponse_ErrorForLogiOptionsSoftwareId_IsIgnored()
    {
        var optionsPlusError = new byte[20];
        optionsPlusError[0] = 0x11;
        optionsPlusError[1] = 0x01;
        optionsPlusError[2] = 0xFF;
        optionsPlusError[3] = 0x06;
        optionsPlusError[4] = 0x12; // Fn 1, SoftwareId 0x02 (Logi Options+)
        optionsPlusError[5] = HidppProtocol.Hidpp20ErrInvalidArgument;

        var match = HidppProtocol.MatchResponse(
            optionsPlusError,
            expectedDeviceIndex: 0x01,
            expectedFeatureIndex: 0x06,
            expectedFunctionId: 0x01,
            expectedSoftwareId: 0x0B);

        Assert.Equal(HidppMatchStatus.Ignored, match.Status);
    }

    [Fact]
    public void ParseUnifiedBatteryStatus_DecodesPercentageAndChargingStates()
    {
        ReadOnlySpan<byte> dischargingPayload = [87, 0x04, 0x00, 0x00];
        var discharging = HidppProtocol.ParseUnifiedBatteryStatus(dischargingPayload, featureIndex: 0x06, supportsPercentage: true);
        Assert.Equal(87, discharging.BatteryLevel);
        Assert.Equal(BatteryStatus.Discharging, discharging.Status);

        ReadOnlySpan<byte> chargingPayload = [45, 0x02, 0x01, 0x01];
        var charging = HidppProtocol.ParseUnifiedBatteryStatus(chargingPayload, featureIndex: 0x06, supportsPercentage: true);
        Assert.Equal(45, charging.BatteryLevel);
        Assert.Equal(BatteryStatus.Charging, charging.Status);

        ReadOnlySpan<byte> errorZeroPayload = [0, 0x00, 0x07, 0x00]; // ChargingError with 0 -> null, not 0%!
        var errored = HidppProtocol.ParseUnifiedBatteryStatus(errorZeroPayload, featureIndex: 0x06, supportsPercentage: true);
        Assert.Null(errored.BatteryLevel);
        Assert.Equal(BatteryStatus.NotAvailable, errored.Status);
    }

    [Fact]
    public void ParseDeviceInfoAndSerial_BuildsStableDeviceIdFromSerialOrUnitId()
    {
        var infoPayload = new byte[16];
        infoPayload[0] = 3; // entity count
        infoPayload[1] = 0xDE;
        infoPayload[2] = 0xAD;
        infoPayload[3] = 0xBE;
        infoPayload[4] = 0xEF; // UnitId = DEADBEEF
        infoPayload[6] = 0x02; // BTLE / Bolt
        infoPayload[7] = 0xB0;
        infoPayload[8] = 0x34; // MX Master 3S PID B034
        infoPayload[14] = 0x01; // SerialNumber capability bit

        var identity = HidppProtocol.ParseDeviceInfoResponse(infoPayload);
        Assert.Equal("DEADBEEF", identity.UnitId);
        Assert.True(identity.SupportsSerialNumber);
        Assert.Equal("logitech:unit:DEADBEEF", identity.BuildStableDeviceId(1));

        var serialPayload = new byte[16];
        Encoding.ASCII.GetBytes("2345LZ098765").CopyTo(serialPayload, 0);
        var serial = HidppProtocol.ParseSerialNumberResponse(serialPayload);
        Assert.Equal("2345LZ098765", serial);

        var withSerial = identity with { SerialNumber = serial };
        Assert.Equal("logitech:sn:2345LZ098765", withSerial.BuildStableDeviceId(1));
    }
}
