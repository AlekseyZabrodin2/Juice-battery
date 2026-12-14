using System.Collections.Concurrent;
using System.Diagnostics;
using HidSharp;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Juice.Infrastructure.Logitech;

/// <summary>
/// Source of receiver-level HID++ 1.0 errors (0x8F) that arrive on the short collection.
/// Read-only: nothing is ever written to the short collection.
/// </summary>
public interface IReceiverErrorSource : IAsyncDisposable
{
    /// <summary>Monotonic clock used to timestamp frames. Take it right before sending a request.</summary>
    long CurrentTimestamp { get; }

    /// <summary>Last error reported for the slot if it arrived at or after <paramref name="sinceTimestamp"/>.</summary>
    HidppReceiverErrorFrame? FindErrorSince(byte slotIndex, long sinceTimestamp);
}

public sealed class NullReceiverErrorSource : IReceiverErrorSource
{
    public static readonly NullReceiverErrorSource Instance = new();

    public long CurrentTimestamp => Stopwatch.GetTimestamp();

    public HidppReceiverErrorFrame? FindErrorSince(byte slotIndex, long sinceTimestamp) => null;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>
/// Passively reads the short HID++ collection of one receiver and remembers the latest 0x8F error per slot.
/// Used by the production polling path to tell an empty slot from a paired device without a link.
/// </summary>
public sealed class LogitechReceiverErrorListener : IReceiverErrorSource
{
    private const int ReadPollMs = 100;

    private readonly ILogger _logger;
    private readonly byte _softwareId;
    private readonly ConcurrentDictionary<byte, (HidppReceiverErrorFrame Frame, long Timestamp)> _lastErrors = new();
    private readonly List<HidStream> _streams = new();
    private readonly List<Task> _readers = new();
    private readonly CancellationTokenSource _cts = new();
    private bool _disposed;

    private LogitechReceiverErrorListener(ILogger logger, byte softwareId)
    {
        _logger = logger;
        _softwareId = softwareId;
    }

    public long CurrentTimestamp => Stopwatch.GetTimestamp();

    public HidppReceiverErrorFrame? FindErrorSince(byte slotIndex, long sinceTimestamp)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        return _lastErrors.TryGetValue(slotIndex, out var entry) && entry.Timestamp >= sinceTimestamp
            ? entry.Frame
            : null;
    }

    /// <summary>
    /// Opens the given short collections (Usage 0x0001) for passive reading.
    /// Collections that cannot be opened are skipped; with none opened, the source reports no errors.
    /// </summary>
    public static IReceiverErrorSource Open(IEnumerable<HidDevice> shortCollections, byte softwareId, ILogger? logger = null)
    {
        var log = logger ?? NullLogger.Instance;
        var listener = new LogitechReceiverErrorListener(log, softwareId);

        foreach (var hid in shortCollections)
        {
            try
            {
                var config = new OpenConfiguration();
                config.SetOption(OpenOption.Exclusive, false);
                var stream = hid.Open(config);
                stream.ReadTimeout = ReadPollMs;
                listener._streams.Add(stream);

                var path = hid.DevicePath;
                var bufferLength = Math.Max(HidppProtocol.ShortReportLength, SafeMaxInputLength(hid));
                listener._readers.Add(Task.Run(() => listener.ReadLoop(stream, path, bufferLength, listener._cts.Token)));

                log.LogDebug("Listening to receiver error replies on short collection {Path}", path);
            }
            catch (Exception ex)
            {
                log.LogWarning(ex, "Cannot open short collection {Path} for receiver error replies", hid.DevicePath);
            }
        }

        return listener._streams.Count == 0 ? NullReceiverErrorSource.Instance : listener;
    }

    private void ReadLoop(HidStream stream, string path, int bufferLength, CancellationToken ct)
    {
        var buffer = new byte[bufferLength];
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var read = stream.Read(buffer, 0, buffer.Length);
                if (read <= 0)
                {
                    continue;
                }

                var parsed = HidppProtocol.ParseReceiverErrorFrame(buffer.AsSpan(0, read), _softwareId);
                if (parsed is null)
                {
                    continue;
                }

                _lastErrors[parsed.SlotIndex] = (parsed, Stopwatch.GetTimestamp());
                _logger.LogDebug(
                    "Receiver error reply on slot {Slot} (feature 0x{Feature:X2}, fn 0x{Fn:X2}): {Error}",
                    parsed.SlotIndex,
                    parsed.FeatureIndex,
                    parsed.FunctionId,
                    parsed.Error);
            }
            catch (TimeoutException)
            {
                // No report within the poll interval; loop again.
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "Receiver error listener stopped on {Path}", path);
                return;
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await _cts.CancelAsync().ConfigureAwait(false);

        try
        {
            await Task.WhenAll(_readers).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Readers exit within one poll interval; a timeout here is harmless.
        }

        foreach (var stream in _streams)
        {
            stream.Dispose();
        }

        _cts.Dispose();
    }

    private static int SafeMaxInputLength(HidDevice hid)
    {
        try
        {
            return hid.GetMaxInputReportLength();
        }
        catch (Exception)
        {
            return 0;
        }
    }
}
