using System.Reflection;
using Velopack;
using Velopack.Sources;

namespace Juice.UI.Wpf.Updates;

/// <summary>
/// Wraps Velopack's <see cref="UpdateManager"/> against GitHub Releases.
/// In local Debug runs (not installed via Juice-win-Setup.exe), <see cref="IsInstalled"/> is false.
/// </summary>
public sealed class AppUpdateService
{
    public const string RepositoryUrl = "https://github.com/AlekseyZabrodin2/Juice-battery";

    private readonly UpdateManager _manager;

    public AppUpdateService()
    {
        // GithubSource reads releases.win.json attached to GitHub Releases.
        var source = new GithubSource(RepositoryUrl, accessToken: null, prerelease: false);
        _manager = new UpdateManager(source);
    }

    /// <summary>True only when running from a Velopack-installed directory (%LocalAppData%\Juice\current).</summary>
    public bool IsInstalled => _manager.IsInstalled;

    /// <summary>Current app version (Velopack package version when installed, otherwise assembly version).</summary>
    public string CurrentVersion =>
        _manager.CurrentVersion?.ToString()
        ?? Assembly.GetExecutingAssembly().GetName().Version?.ToString(3)
        ?? "1.0.0";

    /// <summary>Checks GitHub Releases for a newer version. Returns null if already up to date.</summary>
    public Task<UpdateInfo?> CheckForUpdatesAsync() =>
        _manager.CheckForUpdatesAsync();

    /// <summary>Downloads the delta or full nupkg into Velopack's staging folder in the background.</summary>
    public Task DownloadUpdatesAsync(UpdateInfo info, Action<int>? progress = null) =>
        _manager.DownloadUpdatesAsync(info, progress);

    /// <summary>
    /// Launches Velopack's Update.exe, which waits for this process to exit, swaps the current/ folder,
    /// and starts the new Juice.exe. Call after releasing SingleInstance and tray icons.
    /// </summary>
    public void ApplyAndRestart(UpdateInfo info) =>
        _manager.ApplyUpdatesAndRestart(info);
}
