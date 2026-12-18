using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Juice.UI.Wpf.Tray;

/// <summary>
/// Tray icon Guids. H.NotifyIcon requires a unique <c>Id</c> per icon in the same process;
/// otherwise Windows only shows one of them.
/// </summary>
/// <remarks>
/// Guids are derived from the path of the running executable. Windows keeps notification-area records
/// per Guid, and a record left by an old install location (or a previous test build) blocks a new
/// registration with the same Guid ("TryCreate failed"). A different install folder therefore gets
/// different Guids. Velopack updates keep the same folder (<c>%LocalAppData%\Juice\current</c>),
/// so the Guids stay the same across updates.
/// </remarks>
internal static class TrayIconId
{
    // Must be declared before Main and the device Guids: static initializers run in textual order.
    private static readonly string ExecutableKey = Path
        .GetFullPath(Environment.ProcessPath ?? AppContext.BaseDirectory)
        .ToUpperInvariant();

    public static readonly Guid Main = Derive("main");

    /// <summary>
    /// Deterministic Guid per device: the same <paramref name="deviceId"/> always maps to the same icon,
    /// and two devices of the same type (e.g. two mice) get different icons.
    /// </summary>
    public static Guid ForDevice(string deviceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);

        return Derive("device:" + deviceId);
    }

    private static Guid Derive(string key)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"juice-tray|{ExecutableKey}|{key}"));
        return new Guid(hash[..16]);
    }
}
