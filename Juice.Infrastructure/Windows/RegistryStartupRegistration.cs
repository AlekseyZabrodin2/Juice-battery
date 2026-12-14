using System.Runtime.Versioning;
using Juice.Core.Interfaces;
using Microsoft.Win32;

namespace Juice.Infrastructure.Windows;

/// <summary>
/// Autostart through the per-user Run key (HKCU), so no administrator rights are needed.
/// The entry starts the app with <c>--tray</c>, so it comes up in the notification area without a window.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class RegistryStartupRegistration : IStartupRegistration
{
    public const string TrayArgument = "--tray";

    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Juice";

    private readonly string _executablePath;

    public RegistryStartupRegistration(string executablePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        _executablePath = executablePath;
    }

    public bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(ValueName) is string;
        }
    }

    public void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
        if (enabled)
        {
            key.SetValue(ValueName, $"\"{_executablePath}\" {TrayArgument}", RegistryValueKind.String);
        }
        else if (key.GetValue(ValueName) is not null)
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }
}
