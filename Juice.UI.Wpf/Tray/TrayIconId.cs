using System.Security.Cryptography;
using System.Text;

namespace Juice.UI.Wpf.Tray;

/// <summary>
/// Stable tray icon Guids. H.NotifyIcon requires a unique <c>Id</c> per icon in the same process;
/// otherwise Windows only shows one of them.
/// </summary>
internal static class TrayIconId
{
    // Fixed Guid — do not randomize; the shell remembers visibility per Id+exe path.
    public static readonly Guid Main = new("6B3C9A1E-4F2D-4B8A-9C11-A7E2D41F0B01");

    /// <summary>
    /// Deterministic Guid per device: the same <paramref name="deviceId"/> always maps to the same icon,
    /// and two devices of the same type (e.g. two mice) get different icons.
    /// </summary>
    public static Guid ForDevice(string deviceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes("juice-tray-device:" + deviceId));
        return new Guid(hash[..16]);
    }
}
