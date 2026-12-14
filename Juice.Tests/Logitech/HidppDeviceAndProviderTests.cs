using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Juice.Core.Enums;
using Juice.Infrastructure.Logitech;

namespace Juice.Tests.Logitech;

public sealed class HidppDeviceAndProviderTests
{
    [Fact]
    public async Task HidppDevice_IgnoresInterleavedOptionsPlusTrafficAndReturnsMatchingReply()
    {
        var transport = new ScriptedHidppTransport((request, enqueueReply) =>
        {
            // 1. Spontaneous battery broadcast event (SoftwareId = 0x00)
            enqueueReply(MakeLongFrame(0x01, 0x06, 0x00, 80, 0x04, 0x00));
            // 2. Reply addressed to Logi Options+ (SoftwareId = 0x02)
            enqueueReply(MakeLongFrame(0x01, 0x06, 0x12, 99, 0x08, 0x03));
            // 3. Error addressed to Logi Options+ (SoftwareId = 0x02)
            enqueueReply(MakeLongFrame(0x01, 0xFF, 0x06, 0x12, HidppProtocol.Hidpp20ErrBusy));
            // 4. Actual reply for Juice (FunctionId = 0x01, SoftwareId = 0x0B -> 0x1B)
            enqueueReply(MakeLongFrame(0x01, 0x06, 0x1B, 73, 0x04, 0x00));
        });

        await using var device = new HidppDevice(transport, softwareId: 0x0B, requestTimeout: TimeSpan.FromMilliseconds(500));
        var (reading, error, timedOut) = await device.ReadUnifiedBatteryStatusAsync(
            deviceIndex: 0x01,
            featureIndex: 0x06,
            supportsPercentage: true);

        Assert.False(timedOut);
        Assert.Null(error);
        Assert.NotNull(reading);
        Assert.Equal(73, reading.BatteryLevel);
        Assert.Equal(BatteryStatus.Discharging, reading.Status);
    }

    [Fact]
    public async Task HidppDevice_SerializesConcurrentCommands_NeverOverlapsWrites()
    {
        var activeWrites = 0;
        var maxConcurrentWrites = 0;

        var transport = new ScriptedHidppTransport(
            async (request, enqueueReply) =>
            {
                var current = Interlocked.Increment(ref activeWrites);
                Interlocked.Exchange(ref maxConcurrentWrites, Math.Max(maxConcurrentWrites, current));
                await Task.Delay(30);
                Interlocked.Decrement(ref activeWrites);

                // Echo back matching header with dummy payload
                enqueueReply(MakeLongFrame(request[1], request[2], request[3], 0x02, 0x00, 0x5A));
            });

        await using var device = new HidppDevice(transport, softwareId: 0x0B);

        var t1 = device.PingAsync(0x01);
        var t2 = device.PingAsync(0x02);
        var results = await Task.WhenAll(t1, t2);

        Assert.All(results, r => Assert.True(r.IsOnline));
        Assert.Equal(1, maxConcurrentWrites);
    }

    [Fact]
    public async Task Provider_CachesFeatureIndex_PreservesBatteryOnSleep_AndRefreshesFeatureOnWake()
    {
        var isMouseAwake = true;
        var currentPercent = (byte)84;
        var getFeature1004Calls = 0;

        var scanner = new FakeScanner(() => new ScriptedHidppTransport((req, reply) =>
        {
            var slot = req[1];
            var feat = req[2];
            var (fn, sw) = HidppProtocol.UnpackFunctionAndSoftwareId(req[3]);

            if (slot != 0x01)
            {
                // Slots 2..6 empty -> UnknownDevice (0x8F / 0x08)
                reply(MakeLongFrame(slot, 0x8F, feat, req[3], HidppProtocol.Hidpp10ErrUnknownDevice));
                return;
            }

            if (!isMouseAwake)
            {
                // Slot 1 paired mouse is asleep: silence on the long channel and no receiver error
                // (a sleeping device is not an empty slot; 0x09 would mean "nothing paired here").
                return;
            }

            // IRoot (0x00)
            if (feat == 0x00)
            {
                if (fn == HidppProtocol.RootFnPing)
                {
                    reply(MakeLongFrame(slot, 0x00, req[3], 0x04, 0x02, req[6]));
                    return;
                }

                if (fn == HidppProtocol.RootFnGetFeature)
                {
                    var requestedId = (ushort)((req[4] << 8) | req[5]);
                    switch (requestedId)
                    {
                        case HidppProtocol.FeatureDeviceInformation:
                            reply(MakeLongFrame(slot, 0x00, req[3], 0x01, 0x00, 0x04));
                            return;
                        case HidppProtocol.FeatureDeviceTypeAndName:
                            reply(MakeLongFrame(slot, 0x00, req[3], 0x02, 0x00, 0x02));
                            return;
                        case HidppProtocol.FeatureUnifiedBattery:
                            Interlocked.Increment(ref getFeature1004Calls);
                            reply(MakeLongFrame(slot, 0x00, req[3], 0x06, 0x00, 0x03));
                            return;
                        default:
                            reply(MakeLongFrame(slot, 0x00, req[3], 0x00, 0x00, 0x00));
                            return;
                    }
                }
            }

            // 0x0003 @ idx 0x01
            if (feat == 0x01 && fn == HidppProtocol.DeviceInfoFnGetDeviceInfo)
            {
                var p = new byte[16];
                p[0] = 2;
                p[1] = 0x12; p[2] = 0x34; p[3] = 0x56; p[4] = 0x78; // UnitId 12345678
                p[6] = 0x02;
                p[7] = 0xB0; p[8] = 0x34;
                p[14] = 0x00; // no serial, use UnitId
                reply(MakeLongFrame(slot, 0x01, req[3], p));
                return;
            }

            // 0x0005 @ idx 0x02
            if (feat == 0x02)
            {
                if (fn == HidppProtocol.DeviceNameFnGetType)
                {
                    reply(MakeLongFrame(slot, 0x02, req[3], 0x03)); // Mouse
                    return;
                }

                const string name = "MX Master 3S";
                if (fn == HidppProtocol.DeviceNameFnGetCount)
                {
                    reply(MakeLongFrame(slot, 0x02, req[3], (byte)name.Length));
                    return;
                }

                if (fn == HidppProtocol.DeviceNameFnGetNameChunk)
                {
                    reply(MakeLongFrame(slot, 0x02, req[3], Encoding.UTF8.GetBytes(name)));
                    return;
                }
            }

            // 0x1004 @ idx 0x06
            if (feat == 0x06)
            {
                if (fn == HidppProtocol.UnifiedBatteryFnGetCapabilities)
                {
                    reply(MakeLongFrame(slot, 0x06, req[3], 0x0F, 0x03)); // Rechargeable + SoC %
                    return;
                }

                if (fn == HidppProtocol.UnifiedBatteryFnGetStatus)
                {
                    reply(MakeLongFrame(slot, 0x06, req[3], currentPercent, 0x04, 0x00));
                }
            }
        }));

        var provider = new LogitechBatteryProvider(scanner);

        // Poll 1: initial discovery & battery read
        var poll1 = await provider.GetDevicesAsync();
        var dev1 = Assert.Single(poll1);
        Assert.Equal("logitech:unit:12345678", dev1.DeviceId);
        Assert.Equal("Logitech MX Master 3S", dev1.Name);
        Assert.Equal(BatteryDeviceType.Mouse, dev1.DeviceType);
        Assert.Equal(DeviceConnectionState.Connected, dev1.ConnectionState);
        Assert.Equal(84, dev1.BatteryLevel);
        Assert.Equal(1, getFeature1004Calls);

        // Poll 2 (still connected): FeatureIndex must be cached -> NO additional GetFeature(0x1004) call!
        currentPercent = 83;
        var poll2 = await provider.GetDevicesAsync();
        var dev2 = Assert.Single(poll2);
        Assert.Equal(83, dev2.BatteryLevel);
        Assert.Equal(DeviceConnectionState.Connected, dev2.ConnectionState);
        Assert.Equal(1, getFeature1004Calls);

        // Poll 3 (mouse goes to sleep): must NOT become 0%, must return Sleeping + last known 83%!
        isMouseAwake = false;
        var poll3 = await provider.GetDevicesAsync();
        var dev3 = Assert.Single(poll3);
        Assert.Equal(DeviceConnectionState.Sleeping, dev3.ConnectionState);
        Assert.Equal(83, dev3.BatteryLevel);
        Assert.Equal(BatteryStatus.NotAvailable, dev3.Status);
        Assert.Equal(dev2.LastUpdated, dev3.LastUpdated);

        // Poll 4 (mouse wakes up / reconnects): FeatureIndex re-queried after sleep, battery updated to 82%
        isMouseAwake = true;
        currentPercent = 82;
        var poll4 = await provider.GetDevicesAsync();
        var dev4 = Assert.Single(poll4);
        Assert.Equal(DeviceConnectionState.Connected, dev4.ConnectionState);
        Assert.Equal(82, dev4.BatteryLevel);
        Assert.Equal(2, getFeature1004Calls);
    }

    [Fact]
    public async Task Provider_FallsBackToFeature0x1000_When0x1004NotSupported()
    {
        var scanner = new FakeScanner(() => new ScriptedHidppTransport((req, reply) =>
        {
            var slot = req[1];
            var feat = req[2];
            var (fn, _) = HidppProtocol.UnpackFunctionAndSoftwareId(req[3]);

            if (slot != 0x01)
            {
                reply(MakeLongFrame(slot, 0x8F, feat, req[3], HidppProtocol.Hidpp10ErrUnknownDevice));
                return;
            }

            if (feat == 0x00)
            {
                if (fn == HidppProtocol.RootFnPing)
                {
                    reply(MakeLongFrame(slot, 0x00, req[3], 0x02, 0x00, req[6]));
                    return;
                }

                if (fn == HidppProtocol.RootFnGetFeature)
                {
                    var requestedId = (ushort)((req[4] << 8) | req[5]);
                    if (requestedId == HidppProtocol.FeatureUnifiedBattery)
                    {
                        // 0x1004 NOT supported -> FeatureIndex = 0x00
                        reply(MakeLongFrame(slot, 0x00, req[3], 0x00, 0x00, 0x00));
                        return;
                    }

                    if (requestedId == HidppProtocol.FeatureBatteryLevelStatus)
                    {
                        // 0x1000 supported at FeatureIndex = 0x09
                        reply(MakeLongFrame(slot, 0x00, req[3], 0x09, 0x00, 0x01));
                        return;
                    }

                    reply(MakeLongFrame(slot, 0x00, req[3], 0x00, 0x00, 0x00));
                    return;
                }
            }

            if (feat == 0x09 && fn == HidppProtocol.BatteryLevelFnGetStatus)
            {
                reply(MakeLongFrame(slot, 0x09, req[3], 65, 50, 0x00)); // 65% discharging
            }
        }));

        var provider = new LogitechBatteryProvider(scanner);
        var devices = await provider.GetDevicesAsync();

        var device = Assert.Single(devices);
        Assert.Equal(65, device.BatteryLevel);
        Assert.Equal(BatteryStatus.Discharging, device.Status);
        Assert.Equal(DeviceConnectionState.Connected, device.ConnectionState);
    }

    private static byte[] MakeLongFrame(byte slot, byte byte2, byte byte3, params byte[] payload)
    {
        var frame = new byte[HidppProtocol.LongReportLength];
        frame[0] = HidppProtocol.LongReportId;
        frame[1] = slot;
        frame[2] = byte2;
        frame[3] = byte3;
        payload.AsSpan(0, Math.Min(payload.Length, HidppProtocol.LongPayloadLength)).CopyTo(frame.AsSpan(4));
        return frame;
    }

    private sealed class FakeScanner(Func<IHidppTransport> transportFactory, IReceiverErrorSource? errorSource = null) : ILogitechReceiverScanner
    {
        public IReadOnlyList<LogitechHidInterfaceDiagnostic> InspectInterfaces() => [];

        public IReadOnlyList<HidppDevice> OpenReceivers(byte softwareId = HidppProtocol.DefaultSoftwareId) =>
            [new HidppDevice(transportFactory(), softwareId: softwareId, requestTimeout: TimeSpan.FromMilliseconds(300))];

        public IReceiverErrorSource OpenReceiverErrorSource(string longDevicePath, byte softwareId = HidppProtocol.DefaultSoftwareId) =>
            errorSource ?? NullReceiverErrorSource.Instance;
    }

    /// <summary>Stands in for the short collection: the test raises 0x8F replies the receiver would send there.</summary>
    private sealed class FakeReceiverErrorSource : IReceiverErrorSource
    {
        private readonly Dictionary<byte, long> _timestamps = new();
        private readonly Dictionary<byte, HidppReceiverErrorFrame> _frames = new();

        public long CurrentTimestamp => Stopwatch.GetTimestamp();

        public void Raise(byte slot, byte errorCode)
        {
            _frames[slot] = new HidppReceiverErrorFrame(slot, 0x00, 0x00, 0x0B, new HidppError(HidppErrorProtocol.Hidpp10, errorCode));
            _timestamps[slot] = Stopwatch.GetTimestamp();
        }

        public HidppReceiverErrorFrame? FindErrorSince(byte slotIndex, long sinceTimestamp) =>
            _timestamps.TryGetValue(slotIndex, out var at) && at >= sinceTimestamp ? _frames[slotIndex] : null;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FakeKnownDeviceStore(IReadOnlyList<LogitechKnownDeviceRecord>? initial = null) : ILogitechKnownDeviceStore
    {
        public List<LogitechKnownDeviceRecord> Saved { get; } = [];

        public IReadOnlyList<LogitechKnownDeviceRecord> Load() => initial ?? [];

        public void Save(IReadOnlyList<LogitechKnownDeviceRecord> devices)
        {
            Saved.Clear();
            Saved.AddRange(devices);
        }
    }

    /// <summary>Single paired mouse on slot 1; slots 2..6 empty. Silent while asleep unless the test raises a receiver error.</summary>
    private static ScriptedHidppTransport MakeMouseTransport(
        Func<bool> isAwake,
        Func<byte> percent,
        FakeReceiverErrorSource source,
        byte? errorCodeWhenAsleep)
    {
        return new ScriptedHidppTransport((req, reply) =>
        {
            var slot = req[1];
            var feat = req[2];
            var (fn, _) = HidppProtocol.UnpackFunctionAndSoftwareId(req[3]);

            if (slot != 0x01)
            {
                reply(MakeLongFrame(slot, 0x8F, feat, req[3], HidppProtocol.Hidpp10ErrUnknownDevice));
                return;
            }

            if (!isAwake())
            {
                if (errorCodeWhenAsleep is { } code)
                {
                    source.Raise(slot, code);
                }

                return;
            }

            if (feat == 0x00 && fn == HidppProtocol.RootFnPing)
            {
                reply(MakeLongFrame(slot, 0x00, req[3], 0x02, 0x00, req[6]));
                return;
            }

            if (feat == 0x00 && fn == HidppProtocol.RootFnGetFeature)
            {
                var requestedId = (ushort)((req[4] << 8) | req[5]);
                var index = requestedId == HidppProtocol.FeatureUnifiedBattery ? (byte)0x06 : (byte)0x00;
                reply(MakeLongFrame(slot, 0x00, req[3], index, 0x00, 0x03));
                return;
            }

            if (feat == 0x06 && fn == HidppProtocol.UnifiedBatteryFnGetCapabilities)
            {
                reply(MakeLongFrame(slot, 0x06, req[3], 0x0F, 0x03));
                return;
            }

            if (feat == 0x06 && fn == HidppProtocol.UnifiedBatteryFnGetStatus)
            {
                reply(MakeLongFrame(slot, 0x06, req[3], percent(), 0x04, 0x00));
            }
        });
    }

    [Theory]
    [InlineData(0x04, DeviceConnectionState.Sleeping)]
    [InlineData(0x09, DeviceConnectionState.Disconnected)]
    public async Task Provider_UsesReceiverVerdictFromShortChannel_ForKnownDevice_AndKeepsLastLevel(
        int receiverErrorWhenAsleep,
        DeviceConnectionState expectedState)
    {
        var source = new FakeReceiverErrorSource();
        var awake = true;
        var scanner = new FakeScanner(
            () => MakeMouseTransport(() => awake, () => 83, source, (byte)receiverErrorWhenAsleep),
            source);
        var provider = new LogitechBatteryProvider(scanner);

        var poll1 = Assert.Single(await provider.GetDevicesAsync());
        Assert.Equal(DeviceConnectionState.Connected, poll1.ConnectionState);
        Assert.Equal(83, poll1.BatteryLevel);

        // Mouse goes off / to sleep: the cached battery request gets silence on the long channel,
        // the receiver's verdict arrives on the short channel. Level must stay 83, never 0.
        awake = false;
        var poll2 = Assert.Single(await provider.GetDevicesAsync());
        Assert.Equal(expectedState, poll2.ConnectionState);
        Assert.Equal(83, poll2.BatteryLevel);
        Assert.Equal(poll1.LastUpdated, poll2.LastUpdated);
    }

    [Fact]
    public async Task Provider_RestoresKnownDeviceFromStore_OnColdStart_ShowsSleepingNotEmpty()
    {
        const string receiverKey = "bolt:046D:C548:fake";
        var lastUpdated = DateTimeOffset.UtcNow.AddHours(-1);
        var store = new FakeKnownDeviceStore(
        [
            new LogitechKnownDeviceRecord(
                ReceiverKey: receiverKey,
                SlotIndex: 0x01,
                DeviceId: "logitech:sn:TEST123",
                Name: "Logitech MX Master 3S",
                Model: null,
                DeviceType: BatteryDeviceType.Mouse,
                LastBatteryLevel: 77,
                LastBatteryStatus: BatteryStatus.Discharging,
                LastUpdated: lastUpdated)
        ]);

        // Cold start: the mouse is off, nothing answers, no receiver error.
        var scanner = new FakeScanner(() => MakeMouseTransport(() => false, () => 0, new FakeReceiverErrorSource(), null));
        var provider = new LogitechBatteryProvider(scanner, knownDeviceStore: store);

        var device = Assert.Single(await provider.GetDevicesAsync());
        Assert.Equal("logitech:sn:TEST123", device.DeviceId);
        Assert.Equal("Logitech MX Master 3S", device.Name);
        Assert.Equal(DeviceConnectionState.Sleeping, device.ConnectionState);
        Assert.Equal(77, device.BatteryLevel);
        Assert.Equal(lastUpdated, device.LastUpdated);
    }

    [Fact]
    public async Task Provider_DoesNotDuplicateDevice_WhenReceiverGotNewKey()
    {
        // Receiver was moved to another USB port: the stored record has the old key, the same device answers on the new one.
        var store = new FakeKnownDeviceStore(
        [
            new LogitechKnownDeviceRecord(
                ReceiverKey: "bolt:046D:C548:old-port",
                SlotIndex: 0x01,
                DeviceId: "logitech:slot:1",
                Name: "Logitech Wireless Device (Slot 1)",
                Model: null,
                DeviceType: BatteryDeviceType.Mouse,
                LastBatteryLevel: 60,
                LastBatteryStatus: BatteryStatus.Discharging,
                LastUpdated: DateTimeOffset.UtcNow.AddHours(-2))
        ]);
        var source = new FakeReceiverErrorSource();
        var scanner = new FakeScanner(() => MakeMouseTransport(() => true, () => 85, source, null), source);
        var provider = new LogitechBatteryProvider(scanner, knownDeviceStore: store);

        var devices = await provider.GetDevicesAsync();

        var device = Assert.Single(devices);
        Assert.Equal(DeviceConnectionState.Connected, device.ConnectionState);
        Assert.Equal(85, device.BatteryLevel);
        Assert.DoesNotContain(store.Saved, record => record.ReceiverKey == "bolt:046D:C548:old-port");
    }

    [Fact]
    public async Task Provider_SavesKnownDevice_AfterSuccessfulPoll()
    {
        var store = new FakeKnownDeviceStore();
        var source = new FakeReceiverErrorSource();
        var scanner = new FakeScanner(() => MakeMouseTransport(() => true, () => 90, source, null), source);
        var provider = new LogitechBatteryProvider(scanner, knownDeviceStore: store);

        await provider.GetDevicesAsync();

        var saved = Assert.Single(store.Saved);
        Assert.Equal("bolt:046D:C548:fake", saved.ReceiverKey);
        Assert.Equal(0x01, saved.SlotIndex);
        Assert.Equal(90, saved.LastBatteryLevel);
        Assert.Equal(BatteryStatus.Discharging, saved.LastBatteryStatus);
    }

    private sealed class ScriptedHidppTransport : IHidppTransport
    {
        private readonly Func<byte[], Action<byte[]>, Task> _handler;
        private readonly ConcurrentQueue<byte[]> _inbox = new();

        public ScriptedHidppTransport(Action<byte[], Action<byte[]>> syncHandler)
        {
            _handler = (req, enqueue) =>
            {
                syncHandler(req, enqueue);
                return Task.CompletedTask;
            };
        }

        public ScriptedHidppTransport(Func<byte[], Action<byte[]>, Task> asyncHandler)
        {
            _handler = asyncHandler;
        }

        public string DevicePath => "fake://bolt/long-hidpp";

        public string ReceiverKey => "bolt:046D:C548:fake";

        public Task WriteReportAsync(ReadOnlyMemory<byte> report, CancellationToken cancellationToken = default) =>
            _handler(report.ToArray(), frame => _inbox.Enqueue(frame));

        public Task<int> ReadReportAsync(Memory<byte> buffer, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            if (_inbox.TryDequeue(out var frame))
            {
                var len = Math.Min(frame.Length, buffer.Length);
                frame.AsMemory(0, len).CopyTo(buffer);
                return Task.FromResult(len);
            }

            return Task.FromResult(0);
        }

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
