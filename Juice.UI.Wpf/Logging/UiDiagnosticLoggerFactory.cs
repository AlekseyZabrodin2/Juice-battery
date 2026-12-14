using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Juice.UI.Wpf.Logging;

public sealed class UiDiagnosticLoggerFactory : ILoggerFactory
{
    private readonly Action<string>? _sink;

    public UiDiagnosticLoggerFactory(Action<string>? sink = null)
    {
        _sink = sink;
    }

    public void AddProvider(ILoggerProvider provider)
    {
    }

    public ILogger CreateLogger(string categoryName)
    {
        var shortCategory = categoryName.Contains('.')
            ? categoryName[(categoryName.LastIndexOf('.') + 1)..]
            : categoryName;

        return new UiDiagnosticLogger(shortCategory, _sink);
    }

    public void Dispose()
    {
    }

    private sealed class UiDiagnosticLogger(string category, Action<string>? sink) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Debug;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            var line = $"[{DateTime.Now:HH:mm:ss.fff}] [{logLevel,-11}] [{category}] {formatter(state, exception)}";
            if (exception is not null)
            {
                line += $"{Environment.NewLine}{exception}";
            }

            Debug.WriteLine(line);
            sink?.Invoke(line);
        }
    }
}
