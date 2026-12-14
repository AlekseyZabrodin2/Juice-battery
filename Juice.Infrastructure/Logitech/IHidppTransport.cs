namespace Juice.Infrastructure.Logitech;

public interface IHidppTransport : IAsyncDisposable, IDisposable
{
    string DevicePath { get; }

    string ReceiverKey { get; }

    Task WriteReportAsync(ReadOnlyMemory<byte> report, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads a single input report within <paramref name="timeout"/>.
    /// Returns the number of bytes read, or 0 if the read timed out without receiving a report.
    /// </summary>
    Task<int> ReadReportAsync(Memory<byte> buffer, TimeSpan timeout, CancellationToken cancellationToken = default);
}
