using System.Diagnostics;
using System.Text;
using Juice.Core.Enums;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Juice.Infrastructure.Logitech;

/// <summary>
/// Sequential, thread-safe HID++ 2.0 device session over an <see cref="IHidppTransport"/>.
/// Serializes requests via <see cref="SemaphoreSlim"/>, enforces timeouts, and filters
/// incoming frames by (DeviceIndex, FeatureIndex, FunctionId, SoftwareId) for Logi Options+ coexistence.
/// </summary>
public sealed class HidppDevice : IAsyncDisposable, IDisposable
{
    private readonly IHidppTransport _transport;
    private readonly ILogger<HidppDevice> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _disposed;

    public HidppDevice(
        IHidppTransport transport,
        ILogger<HidppDevice>? logger = null,
        byte softwareId = HidppProtocol.DefaultSoftwareId,
        TimeSpan? requestTimeout = null,
        TimeSpan? pingTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(transport);
        if (softwareId is < 0x01 or > 0x0F)
        {
            throw new ArgumentOutOfRangeException(nameof(softwareId), softwareId, "SoftwareId must be in range 0x01..0x0F.");
        }

        _transport = transport;
        _logger = logger ?? NullLogger<HidppDevice>.Instance;
        SoftwareId = softwareId;
        RequestTimeout = requestTimeout ?? TimeSpan.FromMilliseconds(800);
        PingTimeout = pingTimeout ?? TimeSpan.FromMilliseconds(280);
    }

    public byte SoftwareId { get; }

    public TimeSpan RequestTimeout { get; }

    public TimeSpan PingTimeout { get; }

    public string DevicePath => _transport.DevicePath;

    public string ReceiverKey => _transport.ReceiverKey;

    public Task<HidppCommandResult> SendCommandAsync(
        byte deviceIndex,
        byte featureIndex,
        byte functionId,
        ReadOnlyMemory<byte> parameters = default,
        CancellationToken cancellationToken = default) =>
        SendCommandCoreAsync(
            deviceIndex,
            featureIndex,
            functionId,
            parameters,
            RequestTimeout,
            logTimeoutAsWarning: true,
            cancellationToken);

    private async Task<HidppCommandResult> SendCommandCoreAsync(
        byte deviceIndex,
        byte featureIndex,
        byte functionId,
        ReadOnlyMemory<byte> parameters,
        TimeSpan effectiveTimeout,
        bool logTimeoutAsWarning,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var request = HidppProtocol.BuildLongRequest(
            deviceIndex,
            featureIndex,
            functionId,
            SoftwareId,
            parameters.Span);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            const int maxBusyAttempts = 3;
            for (var attempt = 1; attempt <= maxBusyAttempts; attempt++)
            {
                var result = await ExecuteSingleAttemptAsync(
                    request,
                    deviceIndex,
                    featureIndex,
                    functionId,
                    effectiveTimeout,
                    logTimeoutAsWarning,
                    cancellationToken).ConfigureAwait(false);

                if (result.Error is { IsBusy: true } && attempt < maxBusyAttempts)
                {
                    _logger.LogDebug(
                        "HID++ busy response on slot {Slot} feature 0x{FeatureIndex:X2} fn 0x{FunctionId:X2}, retry {Attempt}/{Max}",
                        deviceIndex,
                        featureIndex,
                        functionId,
                        attempt,
                        maxBusyAttempts);

                    await Task.Delay(25, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                return result;
            }

            return HidppCommandResult.Timeout();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<(bool IsOnline, HidppError? Error)> PingAsync(
        byte deviceIndex,
        CancellationToken cancellationToken = default)
    {
        const byte pingMarker = 0x5A;
        ReadOnlyMemory<byte> parameters = new byte[] { 0x00, 0x00, pingMarker };

        var result = await SendCommandCoreAsync(
            deviceIndex,
            featureIndex: 0x00,
            HidppProtocol.RootFnPing,
            parameters,
            PingTimeout,
            logTimeoutAsWarning: false,
            cancellationToken).ConfigureAwait(false);

        if (!result.IsSuccess)
        {
            return (false, result.Error);
        }

        var (major, _, echo) = HidppProtocol.ParsePingResponse(result.Payload);
        return (major >= 2 && echo == pingMarker, null);
    }

    public async Task<(HidppFeatureInfo? Feature, HidppError? Error, bool TimedOut)> GetFeatureAsync(
        byte deviceIndex,
        ushort featureId,
        CancellationToken cancellationToken = default)
    {
        ReadOnlyMemory<byte> parameters = new byte[]
        {
            (byte)(featureId >> 8),
            (byte)(featureId & 0xFF)
        };

        var result = await SendCommandAsync(
            deviceIndex,
            featureIndex: 0x00,
            HidppProtocol.RootFnGetFeature,
            parameters,
            cancellationToken).ConfigureAwait(false);

        if (!result.IsSuccess)
        {
            return (null, result.Error, result.IsTimedOut);
        }

        return (HidppProtocol.ParseGetFeatureResponse(result.Payload), null, false);
    }

    public async Task<HidppDeviceIdentity?> ReadDeviceIdentityAsync(
        byte deviceIndex,
        CancellationToken cancellationToken = default)
    {
        var (feature, _, _) = await GetFeatureAsync(
            deviceIndex,
            HidppProtocol.FeatureDeviceInformation,
            cancellationToken).ConfigureAwait(false);

        if (feature is not { IsSupported: true } infoFeature)
        {
            return null;
        }

        var infoResult = await SendCommandAsync(
            deviceIndex,
            infoFeature.FeatureIndex,
            HidppProtocol.DeviceInfoFnGetDeviceInfo,
            default,
            cancellationToken).ConfigureAwait(false);

        if (!infoResult.IsSuccess)
        {
            return null;
        }

        var identity = HidppProtocol.ParseDeviceInfoResponse(infoResult.Payload);
        if (!identity.SupportsSerialNumber)
        {
            return identity;
        }

        var serialResult = await SendCommandAsync(
            deviceIndex,
            infoFeature.FeatureIndex,
            HidppProtocol.DeviceInfoFnGetSerialNumber,
            default,
            cancellationToken).ConfigureAwait(false);

        if (!serialResult.IsSuccess)
        {
            return identity;
        }

        var serial = HidppProtocol.ParseSerialNumberResponse(serialResult.Payload);
        return identity with { SerialNumber = serial };
    }

    public async Task<(string? Name, BatteryDeviceType DeviceType)> ReadDeviceNameAndTypeAsync(
        byte deviceIndex,
        CancellationToken cancellationToken = default)
    {
        var (feature, _, _) = await GetFeatureAsync(
            deviceIndex,
            HidppProtocol.FeatureDeviceTypeAndName,
            cancellationToken).ConfigureAwait(false);

        if (feature is not { IsSupported: true } nameFeature)
        {
            return (null, BatteryDeviceType.Unknown);
        }

        var deviceType = BatteryDeviceType.Unknown;
        var typeResult = await SendCommandAsync(
            deviceIndex,
            nameFeature.FeatureIndex,
            HidppProtocol.DeviceNameFnGetType,
            default,
            cancellationToken).ConfigureAwait(false);

        if (typeResult.IsSuccess)
        {
            deviceType = HidppProtocol.ParseDeviceTypeResponse(typeResult.Payload);
        }

        var countResult = await SendCommandAsync(
            deviceIndex,
            nameFeature.FeatureIndex,
            HidppProtocol.DeviceNameFnGetCount,
            default,
            cancellationToken).ConfigureAwait(false);

        if (!countResult.IsSuccess)
        {
            return (null, deviceType);
        }

        var totalBytes = HidppProtocol.ParseDeviceNameCountResponse(countResult.Payload);
        if (totalBytes == 0)
        {
            return (null, deviceType);
        }

        var nameBytes = new List<byte>(totalBytes);
        while (nameBytes.Count < totalBytes)
        {
            ReadOnlyMemory<byte> chunkParams = new byte[] { (byte)nameBytes.Count };
            var chunkResult = await SendCommandAsync(
                deviceIndex,
                nameFeature.FeatureIndex,
                HidppProtocol.DeviceNameFnGetNameChunk,
                chunkParams,
                cancellationToken).ConfigureAwait(false);

            if (!chunkResult.IsSuccess)
            {
                break;
            }

            var remaining = totalBytes - nameBytes.Count;
            var toTake = Math.Min(remaining, chunkResult.Payload.Length);
            if (toTake <= 0)
            {
                break;
            }

            for (var i = 0; i < toTake; i++)
            {
                nameBytes.Add(chunkResult.Payload[i]);
            }
        }

        if (nameBytes.Count == 0)
        {
            return (null, deviceType);
        }

        var name = Encoding.UTF8.GetString(nameBytes.ToArray()).TrimEnd('\0').Trim();
        return (string.IsNullOrWhiteSpace(name) ? null : name, deviceType);
    }

    public async Task<HidppUnifiedBatteryCapabilities?> ReadUnifiedBatteryCapabilitiesAsync(
        byte deviceIndex,
        byte featureIndex,
        CancellationToken cancellationToken = default)
    {
        var result = await SendCommandAsync(
            deviceIndex,
            featureIndex,
            HidppProtocol.UnifiedBatteryFnGetCapabilities,
            default,
            cancellationToken).ConfigureAwait(false);

        if (!result.IsSuccess)
        {
            return null;
        }

        return HidppProtocol.ParseUnifiedBatteryCapabilities(result.Payload);
    }

    public async Task<(HidppBatteryReading? Reading, HidppError? Error, bool TimedOut)> ReadUnifiedBatteryStatusAsync(
        byte deviceIndex,
        byte featureIndex,
        bool supportsPercentage,
        CancellationToken cancellationToken = default)
    {
        var result = await SendCommandAsync(
            deviceIndex,
            featureIndex,
            HidppProtocol.UnifiedBatteryFnGetStatus,
            default,
            cancellationToken).ConfigureAwait(false);

        if (!result.IsSuccess)
        {
            return (null, result.Error, result.IsTimedOut);
        }

        var reading = HidppProtocol.ParseUnifiedBatteryStatus(result.Payload, featureIndex, supportsPercentage);
        return (reading, null, false);
    }

    public async Task<(HidppBatteryReading? Reading, HidppError? Error, bool TimedOut)> ReadBatteryLevelStatus1000Async(
        byte deviceIndex,
        byte featureIndex,
        CancellationToken cancellationToken = default)
    {
        var result = await SendCommandAsync(
            deviceIndex,
            featureIndex,
            HidppProtocol.BatteryLevelFnGetStatus,
            default,
            cancellationToken).ConfigureAwait(false);

        if (!result.IsSuccess)
        {
            return (null, result.Error, result.IsTimedOut);
        }

        var reading = HidppProtocol.ParseBatteryLevelStatus1000(result.Payload, featureIndex);
        return (reading, null, false);
    }

    private async Task<HidppCommandResult> ExecuteSingleAttemptAsync(
        byte[] request,
        byte deviceIndex,
        byte featureIndex,
        byte functionId,
        TimeSpan effectiveTimeout,
        bool logTimeoutAsWarning,
        CancellationToken cancellationToken)
    {
        _logger.LogTrace(
            "HID++ TX [{Path}]: {Hex}",
            _transport.DevicePath,
            Convert.ToHexString(request));

        await _transport.WriteReportAsync(request, cancellationToken).ConfigureAwait(false);

        var receiveBuffer = new byte[HidppProtocol.LongReportLength];
        var sw = Stopwatch.StartNew();

        while (sw.Elapsed < effectiveTimeout)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var remaining = effectiveTimeout - sw.Elapsed;
            if (remaining <= TimeSpan.Zero)
            {
                break;
            }

            var slice = remaining < TimeSpan.FromMilliseconds(200)
                ? remaining
                : TimeSpan.FromMilliseconds(200);

            var bytesRead = await _transport.ReadReportAsync(
                receiveBuffer,
                slice,
                cancellationToken).ConfigureAwait(false);

            if (bytesRead <= 0)
            {
                continue;
            }

            var frameSpan = receiveBuffer.AsSpan(0, bytesRead);
            _logger.LogTrace(
                "HID++ RX [{Path}]: {Hex}",
                _transport.DevicePath,
                Convert.ToHexString(frameSpan));

            var match = HidppProtocol.MatchResponse(
                frameSpan,
                deviceIndex,
                featureIndex,
                functionId,
                SoftwareId);

            switch (match.Status)
            {
                case HidppMatchStatus.MatchedResponse:
                    return HidppCommandResult.Success(match.Payload);

                case HidppMatchStatus.MatchedError:
                    _logger.LogDebug(
                        "HID++ protocol error for slot {Slot} feature 0x{FeatureIndex:X2} fn 0x{FunctionId:X2}: {Error}",
                        deviceIndex,
                        featureIndex,
                        functionId,
                        match.Error);
                    return HidppCommandResult.ProtocolError(match.Error!);

                case HidppMatchStatus.Ignored:
                default:
                    _logger.LogTrace(
                        "Ignored unrelated HID++ frame on slot {FrameSlot} (byte2=0x{B2:X2}, byte3=0x{B3:X2})",
                        frameSpan[1],
                        frameSpan[2],
                        frameSpan[3]);
                    break;
            }
        }

        var logLevel = logTimeoutAsWarning ? LogLevel.Warning : LogLevel.Debug;
        _logger.Log(
            logLevel,
            "HID++ no long reply within {TimeoutMs:F0} ms on slot {Slot} feature 0x{FeatureIndex:X2} fn 0x{FunctionId:X2}",
            effectiveTimeout.TotalMilliseconds,
            deviceIndex,
            featureIndex,
            functionId);

        return HidppCommandResult.Timeout();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _transport.Dispose();
        _gate.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await _transport.DisposeAsync().ConfigureAwait(false);
        _gate.Dispose();
    }
}
