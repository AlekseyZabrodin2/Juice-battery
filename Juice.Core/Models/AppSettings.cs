using Juice.Core.Enums;

namespace Juice.Core.Models;

/// <summary>User settings persisted to %LocalAppData%\Juice\settings.json. Structure follows ARCHITECTURE.md, section 8.</summary>
public sealed record AppSettings
{
    public MonitoringSettings Monitoring { get; init; } = new();

    public NotificationSettings Notifications { get; init; } = new();

    public ApplicationSettings Application { get; init; } = new();
}

public sealed record MonitoringSettings
{
    public int RefreshIntervalSeconds { get; init; } = 60;

    public int LowBatteryThreshold { get; init; } = 20;

    public int CriticalBatteryThreshold { get; init; } = 10;
}

public sealed record NotificationSettings
{
    public bool Enabled { get; init; } = true;

    public bool NotifyLowBattery { get; init; } = true;

    public bool NotifyCriticalBattery { get; init; } = true;

    /// <summary>Master switch for Juice-played notification sounds.</summary>
    public bool SoundEnabled { get; init; } = true;

    public NotificationSoundSettings LowBatterySound { get; init; } = new()
    {
        Kind = NotificationSoundKind.SystemExclamation
    };

    public NotificationSoundSettings CriticalBatterySound { get; init; } = new()
    {
        Kind = NotificationSoundKind.SystemHand
    };
}

public sealed record ApplicationSettings
{
    public bool StartWithWindows { get; init; }

    public bool MinimizeToTray { get; init; } = true;

    public bool CloseToTray { get; init; } = true;

    /// <summary>Show "Battery / Updated" line on device cards.</summary>
    public bool ShowBatteryDetails { get; init; } = true;

    /// <summary>Show "Updates in …" countdown on device cards.</summary>
    public bool ShowNextRefreshCountdown { get; init; } = true;

    /// <summary>Automatically check GitHub Releases on startup and every 24 hours.</summary>
    public bool AutoCheckUpdates { get; init; } = true;

    /// <summary>Show the hover/pinned battery flyout when pointing at the main tray icon.</summary>
    public bool ShowTrayFlyout { get; init; } = true;

    /// <summary>Which device-type glyphs appear in the notification area.</summary>
    public TrayDeviceIconSettings TrayDeviceIcons { get; init; } = new();

    /// <summary>User-given display names by DeviceId. A missing entry means the name reported by Windows is used.</summary>
    public IReadOnlyDictionary<string, string> CustomDeviceNames { get; init; } = NoCustomDeviceNames;

    /// <summary>Where the user dragged the pinned tray panel. Null: the panel opens next to the tray icon.</summary>
    public PinnedFlyoutPosition? PinnedFlyoutPosition { get; init; }

    /// <summary>Shared empty value: records compare dictionaries by reference, so defaults must not create new instances.</summary>
    public static IReadOnlyDictionary<string, string> NoCustomDeviceNames { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal);
}

/// <summary>Top-left corner of the pinned panel in physical screen pixels.</summary>
public sealed record PinnedFlyoutPosition(int X, int Y);

/// <summary>Per-type tray icons next to the main Juice icon. Defaults: all on.</summary>
public sealed record TrayDeviceIconSettings
{
    public bool Mouse { get; init; } = true;

    public bool Keyboard { get; init; } = true;

    public bool Headphones { get; init; } = true;

    public bool Other { get; init; } = true;

    /// <summary>DeviceIds explicitly hidden from the notification area via the tray icon context menu.</summary>
    public IReadOnlyList<string> HiddenDeviceIds { get; init; } = Array.Empty<string>();

    /// <summary>DeviceIds whose tray icon displays the numeric battery percentage instead of the device-type glyph.</summary>
    public IReadOnlyList<string> PercentageDeviceIds { get; init; } = Array.Empty<string>();

    /// <summary>How often a low-battery icon alternates between the device glyph and the digits, in seconds.</summary>
    public double BlinkIntervalSeconds { get; init; } = 2.5;

    /// <summary>When true, percentage blinking runs at any charge level (up to 100%), not only below the low threshold.</summary>
    public bool AlwaysBlinkPercentage { get; init; }

    /// <summary>When true, tray icons for disconnected/sleeping devices are hidden until the device comes back online.</summary>
    public bool HideOfflineDevices { get; init; }

    public bool IsEnabled(BatteryDeviceType type) => type switch
    {
        BatteryDeviceType.Mouse => Mouse,
        BatteryDeviceType.Keyboard => Keyboard,
        BatteryDeviceType.Headphones or BatteryDeviceType.Headset => Headphones,
        BatteryDeviceType.Other => Other,
        _ => false
    };

    public bool IsDeviceHidden(string deviceId) =>
        HiddenDeviceIds.Contains(deviceId, StringComparer.Ordinal);

    public TrayDeviceIconSettings WithDeviceVisible(string deviceId, bool visible)
    {
        var updated = HiddenDeviceIds
            .Where(id => !string.Equals(id, deviceId, StringComparison.Ordinal))
            .ToList();

        if (!visible)
        {
            updated.Add(deviceId);
        }

        return this with { HiddenDeviceIds = updated };
    }

    public bool ShowsPercentage(string deviceId) =>
        PercentageDeviceIds.Contains(deviceId, StringComparer.Ordinal);

    public TrayDeviceIconSettings WithDevicePercentage(string deviceId, bool showPercentage)
    {
        var updated = PercentageDeviceIds
            .Where(id => !string.Equals(id, deviceId, StringComparison.Ordinal))
            .ToList();

        if (showPercentage)
        {
            updated.Add(deviceId);
        }

        return this with { PercentageDeviceIds = updated };
    }
}
