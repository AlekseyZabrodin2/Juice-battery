using Juice.Core.Interfaces;
using Juice.Core.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Juice.Core.Services;

/// <summary>
/// Polls every registered <see cref="IDeviceBatteryProvider"/> on a timer and merges the results.
/// A provider that fails or times out keeps its previous devices, so a transient error never clears the list.
/// Providers are queried in parallel; a single slow provider does not delay the others beyond its timeout.
/// </summary>
public sealed class BatteryMonitorService : IBatteryMonitorService
{
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan DefaultProviderTimeout = TimeSpan.FromSeconds(20);

    private readonly IReadOnlyList<IDeviceBatteryProvider> _providers;
    private readonly ILogger<BatteryMonitorService> _logger;
    private readonly TimeSpan _providerTimeout;
    private TimeSpan _interval;
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private readonly IReadOnlyList<DeviceBatteryInfo>[] _lastKnown;
    private readonly object _lifecycleLock = new();
    private CancellationTokenSource? _loopCts;
    private Task? _loopTask;
    private volatile BatterySnapshot? _current;

    public BatteryMonitorService(
        IEnumerable<IDeviceBatteryProvider> providers,
        ILogger<BatteryMonitorService>? logger = null,
        TimeSpan? interval = null,
        TimeSpan? providerTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(providers);

        _providers = providers.ToList();
        _logger = logger ?? NullLogger<BatteryMonitorService>.Instance;
        _interval = interval ?? DefaultInterval;
        _providerTimeout = providerTimeout ?? DefaultProviderTimeout;

        if (_interval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(interval), _interval, "Interval must be positive.");
        }

        if (_providerTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(providerTimeout), _providerTimeout, "Provider timeout must be positive.");
        }

        _lastKnown = new IReadOnlyList<DeviceBatteryInfo>[_providers.Count];
        for (var i = 0; i < _lastKnown.Length; i++)
        {
            _lastKnown[i] = Array.Empty<DeviceBatteryInfo>();
        }
    }

    public event EventHandler<BatterySnapshot>? SnapshotChanged;

    public BatterySnapshot? Current => _current;

    public TimeSpan Interval
    {
        get
        {
            lock (_lifecycleLock)
            {
                return _interval;
            }
        }
    }

    public async Task SetIntervalAsync(TimeSpan interval, CancellationToken cancellationToken = default)
    {
        if (interval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(interval), interval, "Interval must be positive.");
        }

        bool wasRunning;
        lock (_lifecycleLock)
        {
            if (interval == _interval)
            {
                return;
            }

            wasRunning = _loopTask is not null;
        }

        if (wasRunning)
        {
            await StopAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        lock (_lifecycleLock)
        {
            _interval = interval;
        }

        if (wasRunning)
        {
            Start();
        }
    }

    public void Start()
    {
        lock (_lifecycleLock)
        {
            if (_loopTask is not null)
            {
                return;
            }

            _loopCts = new CancellationTokenSource();
            _loopTask = RunLoopAsync(_interval, _loopCts.Token);
        }
    }

    public async Task StopAsync()
    {
        Task? task;
        CancellationTokenSource? cts;

        lock (_lifecycleLock)
        {
            task = _loopTask;
            cts = _loopCts;
            _loopTask = null;
            _loopCts = null;
        }

        if (task is null || cts is null)
        {
            return;
        }

        cts.Cancel();
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            cts.Dispose();
        }
    }

    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        await _refreshGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await RefreshAllCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    public async Task RefreshDeviceAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);

        await _refreshGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            for (var i = 0; i < _providers.Count; i++)
            {
                var provider = _providers[i];
                DeviceBatteryInfo? device;
                try
                {
                    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    timeoutCts.CancelAfter(_providerTimeout);
                    device = await provider.TryRefreshDeviceAsync(deviceId, timeoutCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (OperationCanceledException)
                {
                    _logger.LogWarning(
                        "Single-device refresh timed out for {DeviceId} via {Provider}",
                        deviceId,
                        provider.GetType().Name);
                    continue;
                }
                catch (Exception ex)
                {
                    _logger.LogError(
                        ex,
                        "Single-device refresh failed for {DeviceId} via {Provider}",
                        deviceId,
                        provider.GetType().Name);
                    continue;
                }

                if (device is null)
                {
                    continue;
                }

                _lastKnown[i] = UpsertDevice(_lastKnown[i], device);
                var snapshot = new BatterySnapshot(DateTimeOffset.UtcNow, Merge(_lastKnown), Array.Empty<string>());
                _current = snapshot;
                _logger.LogDebug("Single-device refresh finished for {DeviceId}", deviceId);
                Publish(snapshot);
                return;
            }

            _logger.LogInformation(
                "No provider claimed {DeviceId}; falling back to a full refresh",
                deviceId);
            await RefreshAllCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private async Task RefreshAllCoreAsync(CancellationToken cancellationToken)
    {
        var outcomes = await Task.WhenAll(
                _providers.Select(provider => QueryProviderAsync(provider, cancellationToken)))
            .ConfigureAwait(false);

        var errors = new List<string>();
        for (var i = 0; i < outcomes.Length; i++)
        {
            if (outcomes[i].Devices is { } devices)
            {
                _lastKnown[i] = devices;
            }

            if (outcomes[i].Error is { } error)
            {
                errors.Add(error);
            }
        }

        var snapshot = new BatterySnapshot(DateTimeOffset.UtcNow, Merge(_lastKnown), errors);
        _current = snapshot;
        _logger.LogDebug("Cycle finished: {Devices} device(s), {Errors} provider error(s)", snapshot.Devices.Count, errors.Count);

        Publish(snapshot);
    }

    private static IReadOnlyList<DeviceBatteryInfo> UpsertDevice(
        IReadOnlyList<DeviceBatteryInfo> existing,
        DeviceBatteryInfo device)
    {
        var list = existing.ToList();
        var index = list.FindIndex(item => string.Equals(item.DeviceId, device.DeviceId, StringComparison.Ordinal));
        if (index >= 0)
        {
            list[index] = device;
        }
        else
        {
            list.Add(device);
        }

        return list;
    }

    private async Task RunLoopAsync(TimeSpan interval, CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(interval);
        try
        {
            do
            {
                await RefreshSafeAsync(cancellationToken).ConfigureAwait(false);
            }
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private async Task RefreshSafeAsync(CancellationToken cancellationToken)
    {
        try
        {
            await RefreshAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Monitoring cycle failed");
        }
    }

    private async Task<ProviderOutcome> QueryProviderAsync(IDeviceBatteryProvider provider, CancellationToken cancellationToken)
    {
        var name = provider.GetType().Name;

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(_providerTimeout);

        try
        {
            var devices = await provider.GetDevicesAsync(timeoutCts.Token).ConfigureAwait(false);
            return new ProviderOutcome(devices, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("Provider {Provider} timed out after {Timeout}", name, _providerTimeout);
            return new ProviderOutcome(null, $"{name}: превышено время ожидания ({_providerTimeout.TotalSeconds:0} с)");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Provider {Provider} failed", name);
            return new ProviderOutcome(null, $"{name}: {ex.Message}");
        }
    }

    private void Publish(BatterySnapshot snapshot)
    {
        var handler = SnapshotChanged;
        if (handler is null)
        {
            return;
        }

        foreach (var subscriber in handler.GetInvocationList().Cast<EventHandler<BatterySnapshot>>())
        {
            try
            {
                subscriber(this, snapshot);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Snapshot subscriber failed");
            }
        }
    }

    private static IReadOnlyList<DeviceBatteryInfo> Merge(IEnumerable<IReadOnlyList<DeviceBatteryInfo>> sources) =>
        sources
            .SelectMany(source => source)
            .GroupBy(device => device.DeviceId, StringComparer.Ordinal)
            .Select(group => group.OrderByDescending(device => device.LastUpdated).First())
            .OrderBy(device => device.DeviceId, StringComparer.Ordinal)
            .ToList();

    private sealed record ProviderOutcome(IReadOnlyList<DeviceBatteryInfo>? Devices, string? Error);
}
