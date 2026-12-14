using System.Threading;

namespace Juice.UI.Wpf;

/// <summary>
/// Keeps one running copy of Juice per Windows session. A second launch does not start a new copy:
/// it signals the running one to show its window and exits.
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    private const string MutexName = @"Local\Juice.SingleInstance";
    private const string ShowWindowEventName = @"Local\Juice.ShowWindow";

    private readonly Mutex _mutex;
    private readonly EventWaitHandle _showWindowEvent;
    private Thread? _listener;
    private volatile bool _disposed;

    private SingleInstance(Mutex mutex, EventWaitHandle showWindowEvent)
    {
        _mutex = mutex;
        _showWindowEvent = showWindowEvent;
    }

    /// <summary>Returns the guard if this is the first copy; null if another copy is already running.</summary>
    public static SingleInstance? TryAcquire()
    {
        var mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        if (!createdNew)
        {
            mutex.Dispose();
            return null;
        }

        var showWindowEvent = new EventWaitHandle(initialState: false, EventResetMode.AutoReset, ShowWindowEventName);
        return new SingleInstance(mutex, showWindowEvent);
    }

    /// <summary>Asks the running copy to show its main window. Used by a second launch before it exits.</summary>
    public static void SignalRunningInstance()
    {
        try
        {
            using var showWindowEvent = EventWaitHandle.OpenExisting(ShowWindowEventName);
            showWindowEvent.Set();
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            // The running copy has not created the event yet or has already gone; nothing to show.
        }
    }

    /// <summary>Calls <paramref name="onShowRequested"/> each time a second launch asks to show the window.</summary>
    public void StartListening(Action onShowRequested)
    {
        ArgumentNullException.ThrowIfNull(onShowRequested);

        _listener = new Thread(() =>
        {
            while (!_disposed)
            {
                _showWindowEvent.WaitOne();
                if (!_disposed)
                {
                    onShowRequested();
                }
            }
        })
        {
            IsBackground = true,
            Name = "Juice single instance listener"
        };
        _listener.Start();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        // Wake the listener so it can observe the flag and leave its loop.
        _showWindowEvent.Set();
        _listener?.Join(TimeSpan.FromMilliseconds(500));

        try
        {
            _mutex.ReleaseMutex();
        }
        catch (Exception)
        {
            // Not owned by the calling thread; the handle is closed below anyway.
        }

        _showWindowEvent.Dispose();
        _mutex.Dispose();
    }
}
