using HidSharp;

namespace Juice.Infrastructure.Logitech;

public sealed class HidSharpTransport : IHidppTransport
{
    private readonly HidStream _stream;
    private readonly int _maxInputReportLength;
    private bool _disposed;

    public HidSharpTransport(HidDevice device, HidStream stream, string receiverKey)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(stream);

        DevicePath = device.DevicePath;
        ReceiverKey = receiverKey;
        _stream = stream;
        _maxInputReportLength = Math.Max(HidppProtocol.LongReportLength, device.GetMaxInputReportLength());
        _stream.WriteTimeout = 1000;
    }

    public string DevicePath { get; }

    public string ReceiverKey { get; }

    public static HidSharpTransport Open(HidDevice device, string receiverKey)
    {
        ArgumentNullException.ThrowIfNull(device);

        var config = new OpenConfiguration();
        config.SetOption(OpenOption.Exclusive, false);
        config.SetOption(OpenOption.Priority, OpenPriority.Normal);

        var stream = device.Open(config);
        return new HidSharpTransport(device, stream, receiverKey);
    }

    public Task WriteReportAsync(ReadOnlyMemory<byte> report, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        var bytes = report.ToArray();
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            _stream.Write(bytes, 0, bytes.Length);
        }, cancellationToken);
    }

    public async Task<int> ReadReportAsync(
        Memory<byte> buffer,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        var timeoutMs = (int)Math.Clamp(timeout.TotalMilliseconds, 20, 2000);
        var readLen = Math.Max(buffer.Length, _maxInputReportLength);
        var temp = new byte[readLen];

        // HidSharp signals "no report within ReadTimeout" by throwing TimeoutException. That is the normal
        // "nothing arrived yet" case, so it is handled right where it is thrown (inside the delegate).
        // Catching it only outside Task.Run would still make the debugger stop on it as user-unhandled.
        var bytesRead = await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            _stream.ReadTimeout = timeoutMs;

            try
            {
                return _stream.Read(temp, 0, temp.Length);
            }
            catch (TimeoutException)
            {
                return 0;
            }
        }, cancellationToken).ConfigureAwait(false);

        if (bytesRead <= 0)
        {
            return 0;
        }

        var toCopy = Math.Min(bytesRead, buffer.Length);
        temp.AsMemory(0, toCopy).CopyTo(buffer);
        return toCopy;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _stream.Dispose();
    }

    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }
}
