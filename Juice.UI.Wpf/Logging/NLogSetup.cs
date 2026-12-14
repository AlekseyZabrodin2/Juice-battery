using System.IO;
using System.Text;
using NLog;
using NLog.Config;
using NLog.Targets;

namespace Juice.UI.Wpf.Logging;

/// <summary>
/// NLog configuration for the UI host. Writes Information and above to a daily rolling file
/// (%LocalAppData%\Juice\logs\juice.log, 7 days). The log is not shown in the window: the file is the only sink.
/// Core and Infrastructure only depend on ILogger&lt;T&gt;; the sink is chosen here.
/// </summary>
public static class NLogSetup
{
    private const string LayoutText =
        "${longdate}|${level:uppercase=true:padding=-11}|${logger:shortName=true}|${message}${onexception:${newline}${exception:format=tostring}}";

    public static void Configure(string logsDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logsDirectory);

        Directory.CreateDirectory(logsDirectory);

        var configuration = new LoggingConfiguration();

        var file = new FileTarget("file")
        {
            FileName = Path.Combine(logsDirectory, "juice.log"),
            Layout = LayoutText,
            Encoding = Encoding.UTF8,
            ArchiveEvery = FileArchivePeriod.Day,
            MaxArchiveFiles = 7,
            KeepFileOpen = true
        };

        configuration.AddTarget(file);
        configuration.AddRule(LogLevel.Info, LogLevel.Fatal, file);

        LogManager.Configuration = configuration;
    }
}
