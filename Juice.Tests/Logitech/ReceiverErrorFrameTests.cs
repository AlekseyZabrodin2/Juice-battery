using Juice.Infrastructure.Logitech;

namespace Juice.Tests.Logitech;

public sealed class ReceiverErrorFrameTests
{
    [Fact]
    public void ParseReceiverErrorFrame_ReadsSlotFeatureFunctionAndError_FromShortReply()
    {
        // Real frame captured on 2026-11-23: battery request (feature 0x08, fn 1, SoftwareId 0x0B) on slot 2, ConnectFail.
        ReadOnlySpan<byte> frame = [0x10, 0x02, 0x8F, 0x08, 0x1B, 0x04, 0x00];

        var parsed = HidppProtocol.ParseReceiverErrorFrame(frame, softwareId: 0x0B);

        Assert.NotNull(parsed);
        Assert.Equal(0x02, parsed.SlotIndex);
        Assert.Equal(0x08, parsed.FeatureIndex);
        Assert.Equal(0x01, parsed.FunctionId);
        Assert.Equal(0x0B, parsed.SoftwareId);
        Assert.Equal(HidppErrorProtocol.Hidpp10, parsed.Error.Protocol);
        Assert.Equal(HidppProtocol.Hidpp10ErrConnectFail, parsed.Error.ErrorCode);
    }

    [Fact]
    public void ParseReceiverErrorFrame_ReadsResourceError_ForEmptySlot()
    {
        ReadOnlySpan<byte> frame = [0x10, 0x01, 0x8F, 0x00, 0x1B, 0x09, 0x00];

        var parsed = HidppProtocol.ParseReceiverErrorFrame(frame);

        Assert.NotNull(parsed);
        Assert.Equal(HidppProtocol.Hidpp10ErrResourceError, parsed.Error.ErrorCode);
    }

    [Fact]
    public void ParseReceiverErrorFrame_IgnoresOtherSoftwareIds_SoOptionsPlusTrafficIsNotMatched()
    {
        // SoftwareId 0x02 belongs to Logi Options+.
        ReadOnlySpan<byte> frame = [0x10, 0x02, 0x8F, 0x08, 0x12, 0x04, 0x00];

        Assert.Null(HidppProtocol.ParseReceiverErrorFrame(frame, softwareId: 0x0B));
    }

    [Fact]
    public void ParseReceiverErrorFrame_IgnoresLongReportsAndNonErrorFrames()
    {
        var longError = new byte[20];
        longError[0] = HidppProtocol.LongReportId;
        longError[2] = HidppProtocol.ErrorSubIdHidpp10;
        longError[3] = 0x08;
        longError[4] = 0x1B;
        longError[5] = 0x04;

        ReadOnlySpan<byte> notError = [0x10, 0x02, 0x00, 0x08, 0x1B, 0x04, 0x00];

        Assert.Null(HidppProtocol.ParseReceiverErrorFrame(longError));
        Assert.Null(HidppProtocol.ParseReceiverErrorFrame(notError));
    }
}
