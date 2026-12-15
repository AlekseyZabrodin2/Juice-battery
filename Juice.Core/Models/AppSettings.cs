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
}
