using Juice.Core.Enums;
using Juice.Core.Interfaces;
using Juice.Core.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Juice.Infrastructure.Logitech;

public sealed class LogitechBatteryProvider : IDeviceBatteryProvider
{
    private const string ManufacturerName = "Logitech";

    private readonly ILogitechReceiverScanner _scanner;
    private readonly ILogger<LogitechBatteryProvider> _logger;
    private readonly ILogitechKnownDeviceStore? _store;
    private readonly SemaphoreSlim _pollGate = new(1, 1);
    private readonly Dictionary<(string ReceiverKey, byte SlotIndex), CachedSlotState> _slotCache = new();
    private readonly byte _softwareId;
    private bool _knownDevicesLoaded;

    public LogitechBatteryProvider(
        ILogitechReceiverScanner scanner,
        ILogger<LogitechBatteryProvider>? logger = null,
        byte softwareId = HidppProtocol.DefaultSoftwareId,
        ILogitechKnownDeviceStore? knownDeviceStore = null)
    {
        ArgumentNullException.ThrowIfNull(scanner);
        if (softwareId is < 0x01 or > 0x0F)
        {
            throw new ArgumentOutOfRangeException(nameof(softwareId), softwareId, "SoftwareId must be in range 0x01..0x0F.");
        }

        _scanner = scanner;
        _logger = logger ?? NullLogger<LogitechBatteryProvider>.Instance;
        _softwareId = softwareId;
        _store = knownDeviceStore;
    }

    public async Task<IReadOnlyList<DeviceBatteryInfo>> GetDevicesAsync(
        CancellationToken cancellationToken = default)
    {
        var report = await RunDiagnosticsAsync(cancellationToken).ConfigureAwait(false);
        return report.Devices;
    }

    public async Task<DeviceBatteryInfo?> TryRefreshDeviceAsync(
        string deviceId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        if (!deviceId.StartsWith("logitech:", StringComparison.Ordinal))
        {
            return null;
        }

        await _pollGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureKnownDevicesLoaded();

            var match = _slotCache.FirstOrDefault(entry =>
                string.Equals(entry.Value.DeviceId, deviceId, StringComparison.Ordinal));
            if (match.Value is null)
            {
                return null;
            }

            var receivers = _scanner.OpenReceivers(_softwareId);
            try
            {
                var receiver = receivers.FirstOrDefault(item =>
                    string.Equals(item.ReceiverKey, match.Key.ReceiverKey, StringComparison.Ordinal));
                if (receiver is null)
                {
                    match.Value.InvalidateFeatureCache();
                    return BuildFromCachedState(
                        match.Value,
                        DeviceConnectionState.Disconnected,
                        BatteryStatus.NotAvailable);
                }

                var errorSource = _scanner.OpenReceiverErrorSource(receiver.DevicePath, _softwareId);
                try
                {
                    var (deviceInfo, _) = await PollSlotAsync(
                        receiver,
                        errorSource,
                        match.Key.SlotIndex,
                        cancellationToken).ConfigureAwait(false);

                    SaveKnownDevices();
                    return deviceInfo ?? BuildFromCachedState(
                        match.Value,
                        DeviceConnectionState.Sleeping,
                        BatteryStatus.NotAvailable);
                }
                finally
                {
                    await errorSource.DisposeAsync().ConfigureAwait(false);
                }
            }
            finally
            {
                foreach (var receiver in receivers)
                {
                    await receiver.DisposeAsync().ConfigureAwait(false);
                }
            }
        }
        finally
        {
            _pollGate.Release();
        }
    }

    public async Task<LogitechDiagnosticReport> RunDiagnosticsAsync(
        CancellationToken cancellationToken = default)
    {
        await _pollGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureKnownDevicesLoaded();

            var interfaces = _scanner.InspectInterfaces();
            var receivers = _scanner.OpenReceivers(_softwareId);

            var slotDiagnostics = new List<LogitechSlotDiagnostic>();
            var results = new List<DeviceBatteryInfo>();
            var activeReceiverKeys = new HashSet<string>(StringComparer.Ordinal);

            try
            {
                foreach (var receiver in receivers)
                {
                    activeReceiverKeys.Add(receiver.ReceiverKey);

                    // Receiver errors (0x8F) for silent slots arrive on the short collection; listen to it during this receiver's sweep.
                    var errorSource = _scanner.OpenReceiverErrorSource(receiver.DevicePath, _softwareId);
                    try
                    {
                        for (var slot = HidppProtocol.MinDeviceSlot; slot <= HidppProtocol.MaxDeviceSlot; slot++)
                        {
                            cancellationToken.ThrowIfCancellationRequested();

                            var (deviceInfo, slotDiag) = await PollSlotAsync(
                                receiver,
                                errorSource,
                                slot,
                                cancellationToken).ConfigureAwait(false);

                            slotDiagnostics.Add(slotDiag);
                            if (deviceInfo is not null)
                            {
                                results.Add(deviceInfo);
                            }
                        }
                    }
                    finally
                    {
                        await errorSource.DisposeAsync().ConfigureAwait(false);
                    }
                }

                // Handle previously cached devices whose USB receiver was unplugged:
                // invalidate FeatureIndex cache and preserve last known battery level with Disconnected state.
                // If the same device is already found on an active receiver (e.g. the receiver was moved to another
                // USB port and got a new key), the old record is dropped instead of showing a duplicate.
                var liveDeviceIds = new HashSet<string>(results.Select(device => device.DeviceId), StringComparer.Ordinal);
                foreach (var entry in _slotCache.ToList())
                {
                    var (receiverKey, _) = entry.Key;
                    var cached = entry.Value;
                    if (activeReceiverKeys.Contains(receiverKey))
                    {
                        continue;
                    }

                    if (liveDeviceIds.Contains(cached.DeviceId))
                    {
                        _slotCache.Remove(entry.Key);
                        continue;
                    }

                    cached.InvalidateFeatureCache();
                    results.Add(BuildFromCachedState(
                        cached,
                        DeviceConnectionState.Disconnected,
                        BatteryStatus.NotAvailable));
                }
            }
            finally
            {
                foreach (var receiver in receivers)
                {
                    await receiver.DisposeAsync().ConfigureAwait(false);
                }
            }

            SaveKnownDevices();

            return new LogitechDiagnosticReport(
                Timestamp: DateTimeOffset.UtcNow,
                Interfaces: interfaces,
                Slots: slotDiagnostics,
                Devices: results);
        }
        finally
        {
            _pollGate.Release();
        }
    }

    private async Task<(DeviceBatteryInfo? Device, LogitechSlotDiagnostic Diagnostic)> PollSlotAsync(
        HidppDevice receiver,
        IReceiverErrorSource errorSource,
        byte slot,
        CancellationToken cancellationToken)
    {
        var cacheKey = (receiver.ReceiverKey, slot);
        _slotCache.TryGetValue(cacheKey, out var cached);

        // Fast path: device was Connected on previous poll, so FeatureIndex is already cached.
        if (cached is { BatteryFeatureId: not null, BatteryFeatureIndex: not null })
        {
            var fastResult = await ReadBatteryByCachedFeatureAsync(
                receiver,
                errorSource,
                slot,
                cached,
                cancellationToken).ConfigureAwait(false);

            if (fastResult.ShouldReprobeSlot)
            {
                cached.InvalidateFeatureCache();
            }
            else
            {
                return (fastResult.Device, fastResult.Diagnostic!);
            }
        }

        // Discovery / reconnection path: Ping slot via IRoot (0x0000).
        var sinceTimestamp = errorSource.CurrentTimestamp;
        var (isOnline, pingError) = await receiver.PingAsync(slot, cancellationToken).ConfigureAwait(false);
        if (!isOnline)
        {
            // Silence on the long channel is not enough: the receiver's verdict (if any) arrives on the short channel.
            var receiverError = pingError ?? errorSource.FindErrorSince(slot, sinceTimestamp)?.Error;
            return ClassifyUnreachableSlot(slot, cached, receiverError);
        }

        // Device is online: read identity (0x0003) and marketing name/type (0x0005) if not yet known or reconnecting.
        var identity = await receiver.ReadDeviceIdentityAsync(slot, cancellationToken).ConfigureAwait(false);
        var stableDeviceId = identity?.BuildStableDeviceId(slot)
            ?? cached?.DeviceId
            ?? $"logitech:slot:{slot}";

        var (rawName, resolvedType) = await receiver.ReadDeviceNameAndTypeAsync(slot, cancellationToken).ConfigureAwait(false);
        var modelName = rawName ?? cached?.Model;
        var displayName = FormatDisplayName(rawName, cached?.Name, slot);
        var deviceType = resolvedType != BatteryDeviceType.Unknown
            ? resolvedType
            : cached?.DeviceType ?? BatteryDeviceType.Mouse;

        // If a different physical device was paired to the same receiver slot, discard old battery history.
        if (cached is null || !string.Equals(cached.DeviceId, stableDeviceId, StringComparison.Ordinal))
        {
            cached = new CachedSlotState
            {
                ReceiverKey = receiver.ReceiverKey,
                SlotIndex = slot,
                DeviceId = stableDeviceId,
                Name = displayName,
                Model = modelName,
                DeviceType = deviceType
            };
            _slotCache[cacheKey] = cached;
        }
        else
        {
            cached.Name = displayName;
            cached.Model = modelName;
            cached.DeviceType = deviceType;
        }

        // Resolve battery feature via IRoot (0x0000): first 0x1004 (Unified Battery), fallback 0x1000.
        byte? feature1004Index = null;
        byte? feature1000Index = null;

        var (f1004, err1004, timeout1004) = await receiver.GetFeatureAsync(
            slot,
            HidppProtocol.FeatureUnifiedBattery,
            cancellationToken).ConfigureAwait(false);

        if (err1004 is { IsDeviceOffline: true } || timeout1004)
        {
            cached.InvalidateFeatureCache();
            var sleeping = BuildFromCachedState(cached, DeviceConnectionState.Sleeping, BatteryStatus.NotAvailable);
            return (sleeping, new LogitechSlotDiagnostic(
                SlotIndex: slot,
                StatusSummary: "Went to sleep during feature discovery",
                Feature1004Index: null,
                Feature1000Index: null,
                DeviceId: cached.DeviceId,
                DeviceName: cached.Name,
                BatteryLevel: sleeping.BatteryLevel,
                BatteryStatus: sleeping.Status,
                ConnectionState: DeviceConnectionState.Sleeping));
        }

        if (f1004 is { IsSupported: true } unifiedFeature)
        {
            feature1004Index = unifiedFeature.FeatureIndex;
            var caps = await receiver.ReadUnifiedBatteryCapabilitiesAsync(
                slot,
                unifiedFeature.FeatureIndex,
                cancellationToken).ConfigureAwait(false);

            cached.BatteryFeatureId = HidppProtocol.FeatureUnifiedBattery;
            cached.BatteryFeatureIndex = unifiedFeature.FeatureIndex;
            cached.SupportsPercentage = caps?.SupportsPercentage ?? true;

            _logger.LogInformation(
                "Slot {Slot} ({Name}, {DeviceId}): resolved Unified Battery 0x1004 at FeatureIndex 0x{FeatureIndex:X2} (SupportsPercentage={SupportsPercentage})",
                slot,
                cached.Name,
                cached.DeviceId,
                unifiedFeature.FeatureIndex,
                cached.SupportsPercentage);
        }
        else
        {
            var (f1000, _, _) = await receiver.GetFeatureAsync(
                slot,
                HidppProtocol.FeatureBatteryLevelStatus,
                cancellationToken).ConfigureAwait(false);

            if (f1000 is { IsSupported: true } legacyBatteryFeature)
            {
                feature1000Index = legacyBatteryFeature.FeatureIndex;
                cached.BatteryFeatureId = HidppProtocol.FeatureBatteryLevelStatus;
                cached.BatteryFeatureIndex = legacyBatteryFeature.FeatureIndex;
                cached.SupportsPercentage = true;

                _logger.LogInformation(
                    "Slot {Slot} ({Name}, {DeviceId}): 0x1004 unsupported, fallback to 0x1000 at FeatureIndex 0x{FeatureIndex:X2}",
                    slot,
                    cached.Name,
                    cached.DeviceId,
                    legacyBatteryFeature.FeatureIndex);
            }
        }

        if (cached.BatteryFeatureIndex is null || cached.BatteryFeatureId is null)
        {
            _logger.LogWarning(
                "Slot {Slot} ({Name}, {DeviceId}) does not expose 0x1004 or 0x1000 battery features",
                slot,
                cached.Name,
                cached.DeviceId);

            var noBatteryInfo = BuildFromCachedState(cached, DeviceConnectionState.Connected, BatteryStatus.NotAvailable);
            return (noBatteryInfo, new LogitechSlotDiagnostic(
                SlotIndex: slot,
                StatusSummary: "Connected (neither 0x1004 nor 0x1000 supported)",
                Feature1004Index: null,
                Feature1000Index: null,
                DeviceId: cached.DeviceId,
                DeviceName: cached.Name,
                BatteryLevel: noBatteryInfo.BatteryLevel,
                BatteryStatus: BatteryStatus.NotAvailable,
                ConnectionState: DeviceConnectionState.Connected));
        }

        var readOutcome = await ReadBatteryByCachedFeatureAsync(
            receiver,
            errorSource,
            slot,
            cached,
            cancellationToken).ConfigureAwait(false);

        var diag = readOutcome.Diagnostic! with
        {
            Feature1004Index = feature1004Index ?? (cached.BatteryFeatureId == HidppProtocol.FeatureUnifiedBattery ? cached.BatteryFeatureIndex : null),
            Feature1000Index = feature1000Index ?? (cached.BatteryFeatureId == HidppProtocol.FeatureBatteryLevelStatus ? cached.BatteryFeatureIndex : null)
        };

        return (readOutcome.Device, diag);
    }

    /// <summary>
    /// Decides the state of a slot whose device did not answer on the long channel.
    /// The receiver's error code (short channel) separates an empty slot from a paired device without a link.
    /// Never returns 0%: an unreachable known device keeps its last known level.
    /// </summary>
    private (DeviceBatteryInfo? Device, LogitechSlotDiagnostic Diagnostic) ClassifyUnreachableSlot(
        byte slot,
        CachedSlotState? cached,
        HidppError? receiverError)
    {
        if (cached is null)
        {
            var summary = IsEmptySlotError(receiverError)
                ? $"Пустой слот: приёмник вернул {receiverError}"
                : IsLinkDownError(receiverError)
                    ? $"Устройство в слоте есть, но связи нет ({receiverError}); имя и заряд появятся, когда мышь выйдет на связь"
                    : "Тишина: ответа на Ping нет ни в long-, ни в short-канале (слот пуст или приёмник молчит)";

            return (null, new LogitechSlotDiagnostic(
                SlotIndex: slot,
                StatusSummary: summary,
                Feature1004Index: null,
                Feature1000Index: null,
                DeviceId: null,
                DeviceName: null,
                BatteryLevel: null,
                BatteryStatus: BatteryStatus.NotAvailable,
                ConnectionState: DeviceConnectionState.Disconnected));
        }

        cached.InvalidateFeatureCache();

        // A known device whose slot is now empty was unpaired or removed: Disconnected.
        // Any other silence or link-down reply means the device is still paired but not reachable: Sleeping.
        var state = IsEmptySlotError(receiverError)
            ? DeviceConnectionState.Disconnected
            : DeviceConnectionState.Sleeping;

        var staleDevice = BuildFromCachedState(cached, state, BatteryStatus.NotAvailable);
        var reason = receiverError?.ToString() ?? "Timeout";

        _logger.LogInformation(
            "Logitech device {Name} ({DeviceId}) on slot {Slot} is {State} ({Reason}); keeping last level {Level}%",
            cached.Name,
            cached.DeviceId,
            slot,
            state,
            reason,
            staleDevice.BatteryLevel?.ToString() ?? "null");

        return (staleDevice, new LogitechSlotDiagnostic(
            SlotIndex: slot,
            StatusSummary: $"{state} ({reason})",
            Feature1004Index: null,
            Feature1000Index: null,
            DeviceId: cached.DeviceId,
            DeviceName: cached.Name,
            BatteryLevel: staleDevice.BatteryLevel,
            BatteryStatus: staleDevice.Status,
            ConnectionState: state));
    }

    private async Task<(DeviceBatteryInfo? Device, LogitechSlotDiagnostic? Diagnostic, bool ShouldReprobeSlot)> ReadBatteryByCachedFeatureAsync(
        HidppDevice receiver,
        IReceiverErrorSource errorSource,
        byte slot,
        CachedSlotState cached,
        CancellationToken cancellationToken)
    {
        var featureId = cached.BatteryFeatureId!.Value;
        var featureIndex = cached.BatteryFeatureIndex!.Value;

        var sinceTimestamp = errorSource.CurrentTimestamp;
        var (reading, error, timedOut) = featureId == HidppProtocol.FeatureUnifiedBattery
            ? await receiver.ReadUnifiedBatteryStatusAsync(slot, featureIndex, cached.SupportsPercentage, cancellationToken).ConfigureAwait(false)
            : await receiver.ReadBatteryLevelStatus1000Async(slot, featureIndex, cancellationToken).ConfigureAwait(false);

        if (reading is not null)
        {
            var now = DateTimeOffset.UtcNow;
            if (reading.BatteryLevel.HasValue)
            {
                cached.LastBatteryLevel = reading.BatteryLevel;
                cached.LastUpdated = now;
            }
            else if (cached.LastUpdated == default)
            {
                cached.LastUpdated = now;
            }

            cached.LastBatteryStatus = reading.Status;

            var info = new DeviceBatteryInfo
            {
                DeviceId = cached.DeviceId,
                Name = cached.Name,
                DeviceType = cached.DeviceType,
                ConnectionType = BatteryConnectionType.WirelessReceiver,
                ConnectionState = DeviceConnectionState.Connected,
                BatteryLevel = reading.BatteryLevel ?? cached.LastBatteryLevel,
                Status = reading.Status,
                LastUpdated = cached.LastUpdated,
                Manufacturer = ManufacturerName,
                Model = cached.Model
            };

            _logger.LogInformation(
                "Logitech battery read: {Name} ({DeviceId}) = {Level}% [{Status}] via 0x{FeatureId:X4} (idx 0x{FeatureIndex:X2})",
                info.Name,
                info.DeviceId,
                info.BatteryLevel?.ToString() ?? "N/A",
                info.Status,
                featureId,
                featureIndex);

            var f1004 = featureId == HidppProtocol.FeatureUnifiedBattery ? featureIndex : (byte?)null;
            var f1000 = featureId == HidppProtocol.FeatureBatteryLevelStatus ? featureIndex : (byte?)null;

            var diag = new LogitechSlotDiagnostic(
                SlotIndex: slot,
                StatusSummary: $"Connected, 0x{featureId:X4} @ idx 0x{featureIndex:X2}",
                Feature1004Index: f1004,
                Feature1000Index: f1000,
                DeviceId: info.DeviceId,
                DeviceName: info.Name,
                BatteryLevel: info.BatteryLevel,
                BatteryStatus: info.Status,
                ConnectionState: DeviceConnectionState.Connected);

            return (info, diag, false);
        }

        if (error is { IsInvalidFeatureIndex: true })
        {
            return (null, null, true);
        }

        // Never turn protocol errors / sleep / timeouts into 0%!
        // A silent long channel is checked against the receiver's verdict on the short channel for this request.
        var receiverError = error ?? (timedOut ? errorSource.FindErrorSince(slot, sinceTimestamp)?.Error : null);

        cached.InvalidateFeatureCache();

        var connectionState = IsEmptySlotError(receiverError)
            ? DeviceConnectionState.Disconnected
            : DeviceConnectionState.Sleeping;

        var fallbackDevice = BuildFromCachedState(cached, connectionState, BatteryStatus.NotAvailable);
        var reason = receiverError?.ToString() ?? (timedOut ? "Timeout" : "Unavailable");

        _logger.LogInformation(
            "Logitech device {Name} ({DeviceId}) on slot {Slot} is {State} ({Reason}); keeping last level {Level}%",
            cached.Name,
            cached.DeviceId,
            slot,
            connectionState,
            reason,
            fallbackDevice.BatteryLevel?.ToString() ?? "null");

        var errorDiag = new LogitechSlotDiagnostic(
            SlotIndex: slot,
            StatusSummary: $"{connectionState} ({reason})",
            Feature1004Index: null,
            Feature1000Index: null,
            DeviceId: fallbackDevice.DeviceId,
            DeviceName: fallbackDevice.Name,
            BatteryLevel: fallbackDevice.BatteryLevel,
            BatteryStatus: fallbackDevice.Status,
            ConnectionState: connectionState);

        return (fallbackDevice, errorDiag, false);
    }

    /// <summary>0x09 ResourceError or 0x08 UnknownDevice from the receiver: nothing is paired in this slot.</summary>
    private static bool IsEmptySlotError(HidppError? error) =>
        error is { Protocol: HidppErrorProtocol.Hidpp10 } &&
        error.ErrorCode is HidppProtocol.Hidpp10ErrUnknownDevice or HidppProtocol.Hidpp10ErrResourceError;

    /// <summary>0x04 ConnectFail from the receiver: a device is paired in this slot but has no link (off or asleep).</summary>
    private static bool IsLinkDownError(HidppError? error) =>
        error is { Protocol: HidppErrorProtocol.Hidpp10 } &&
        error.ErrorCode == HidppProtocol.Hidpp10ErrConnectFail;

    private void EnsureKnownDevicesLoaded()
    {
        if (_knownDevicesLoaded)
        {
            return;
        }

        _knownDevicesLoaded = true;
        if (_store is null)
        {
            return;
        }

        try
        {
            foreach (var record in _store.Load())
            {
                var key = (record.ReceiverKey, record.SlotIndex);
                if (_slotCache.ContainsKey(key))
                {
                    continue;
                }

                _slotCache[key] = new CachedSlotState
                {
                    ReceiverKey = record.ReceiverKey,
                    SlotIndex = record.SlotIndex,
                    DeviceId = record.DeviceId,
                    Name = record.Name,
                    Model = record.Model,
                    DeviceType = record.DeviceType,
                    LastBatteryLevel = record.LastBatteryLevel,
                    LastBatteryStatus = record.LastBatteryStatus,
                    LastUpdated = record.LastUpdated
                };
            }

            _logger.LogInformation("Restored {Count} known Logitech device(s) from store", _slotCache.Count);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Cannot read known Logitech devices; starting empty");
        }
    }

    private void SaveKnownDevices()
    {
        if (_store is null)
        {
            return;
        }

        var records = _slotCache.Values
            .Where(cached => cached.LastUpdated != default)
            .OrderBy(cached => cached.ReceiverKey, StringComparer.Ordinal)
            .ThenBy(cached => cached.SlotIndex)
            .Select(cached => new LogitechKnownDeviceRecord(
                cached.ReceiverKey,
                cached.SlotIndex,
                cached.DeviceId,
                cached.Name,
                cached.Model,
                cached.DeviceType,
                cached.LastBatteryLevel,
                cached.LastBatteryStatus,
                cached.LastUpdated))
            .ToList();

        try
        {
            _store.Save(records);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Cannot save known Logitech devices");
        }
    }

    private static DeviceBatteryInfo BuildFromCachedState(
        CachedSlotState cached,
        DeviceConnectionState connectionState,
        BatteryStatus batteryStatus) =>
        new()
        {
            DeviceId = cached.DeviceId,
            Name = cached.Name,
            DeviceType = cached.DeviceType,
            ConnectionType = BatteryConnectionType.WirelessReceiver,
            ConnectionState = connectionState,
            BatteryLevel = cached.LastBatteryLevel,
            Status = batteryStatus,
            LastUpdated = cached.LastUpdated == default ? DateTimeOffset.UtcNow : cached.LastUpdated,
            Manufacturer = ManufacturerName,
            Model = cached.Model
        };

    private static string FormatDisplayName(string? rawName, string? cachedName, byte slot)
    {
        if (!string.IsNullOrWhiteSpace(rawName))
        {
            var trimmed = rawName.Trim();
            return trimmed.StartsWith(ManufacturerName, StringComparison.OrdinalIgnoreCase)
                ? trimmed
                : $"{ManufacturerName} {trimmed}";
        }

        if (!string.IsNullOrWhiteSpace(cachedName))
        {
            return cachedName;
        }

        return $"Logitech Wireless Device (Slot {slot})";
    }

    private sealed class CachedSlotState
    {
        public required string ReceiverKey { get; init; }

        public required byte SlotIndex { get; init; }

        public required string DeviceId { get; set; }

        public required string Name { get; set; }

        public string? Model { get; set; }

        public BatteryDeviceType DeviceType { get; set; }

        public ushort? BatteryFeatureId { get; set; }

        public byte? BatteryFeatureIndex { get; set; }

        public bool SupportsPercentage { get; set; } = true;

        public int? LastBatteryLevel { get; set; }

        public BatteryStatus LastBatteryStatus { get; set; } = BatteryStatus.Unknown;

        public DateTimeOffset LastUpdated { get; set; }

        public void InvalidateFeatureCache()
        {
            BatteryFeatureId = null;
            BatteryFeatureIndex = null;
        }
    }
}
