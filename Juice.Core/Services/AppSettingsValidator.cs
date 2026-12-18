using Juice.Core.Models;

namespace Juice.Core.Services;

/// <summary>
/// Rules for user settings. <see cref="Validate"/> reports problems for the settings window;
/// <see cref="Normalize"/> repairs values read from a file that was edited by hand or damaged.
/// </summary>
public static class AppSettingsValidator
{
    public const int MinIntervalSeconds = 10;
    public const int MaxIntervalSeconds = 3600;
    public const int MinThreshold = 1;
    public const int MaxThreshold = 100;
    public const double MinBlinkIntervalSeconds = 1;
    public const double MaxBlinkIntervalSeconds = 10;

    public static IReadOnlyList<string> Validate(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var errors = new List<string>();
        var monitoring = settings.Monitoring;

        if (monitoring.RefreshIntervalSeconds is < MinIntervalSeconds or > MaxIntervalSeconds)
        {
            errors.Add($"Интервал опроса: от {MinIntervalSeconds} до {MaxIntervalSeconds} секунд.");
        }

        if (monitoring.LowBatteryThreshold is < MinThreshold or > MaxThreshold)
        {
            errors.Add($"Порог предупреждения: от {MinThreshold} до {MaxThreshold}%.");
        }

        if (monitoring.CriticalBatteryThreshold is < MinThreshold or > MaxThreshold)
        {
            errors.Add($"Критический порог: от {MinThreshold} до {MaxThreshold}%.");
        }

        if (monitoring.CriticalBatteryThreshold >= monitoring.LowBatteryThreshold)
        {
            errors.Add("Критический порог должен быть ниже порога предупреждения.");
        }

        return errors;
    }

    /// <summary>Clamps every value into its allowed range and keeps critical below low.</summary>
    public static AppSettings Normalize(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var monitoring = settings.Monitoring ?? new MonitoringSettings();
        var interval = Math.Clamp(monitoring.RefreshIntervalSeconds, MinIntervalSeconds, MaxIntervalSeconds);
        var low = Math.Clamp(monitoring.LowBatteryThreshold, MinThreshold + 1, MaxThreshold);
        var critical = Math.Clamp(monitoring.CriticalBatteryThreshold, MinThreshold, low - 1);

        return settings with
        {
            Monitoring = monitoring with
            {
                RefreshIntervalSeconds = interval,
                LowBatteryThreshold = low,
                CriticalBatteryThreshold = critical
            },
            Notifications = NormalizeNotifications(settings.Notifications),
            Application = NormalizeApplication(settings.Application)
        };
    }

    private static ApplicationSettings NormalizeApplication(ApplicationSettings? application)
    {
        var value = application ?? new ApplicationSettings();
        var icons = value.TrayDeviceIcons ?? new TrayDeviceIconSettings();
        var hidden = NormalizeDeviceIdList(icons.HiddenDeviceIds);
        var percentage = NormalizeDeviceIdList(icons.PercentageDeviceIds);

        return value with
        {
            TrayDeviceIcons = icons with
            {
                HiddenDeviceIds = hidden,
                PercentageDeviceIds = percentage,
                BlinkIntervalSeconds = Math.Clamp(icons.BlinkIntervalSeconds, MinBlinkIntervalSeconds, MaxBlinkIntervalSeconds)
            },
            CustomDeviceNames = NormalizeCustomNames(value.CustomDeviceNames)
        };
    }

    private static IReadOnlyList<string> NormalizeDeviceIdList(IReadOnlyList<string>? source)
    {
        if (source is null || source.Count == 0)
        {
            return Array.Empty<string>();
        }

        return source
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    private static IReadOnlyDictionary<string, string> NormalizeCustomNames(IReadOnlyDictionary<string, string>? source)
    {
        if (source is null || source.Count == 0)
        {
            return ApplicationSettings.NoCustomDeviceNames;
        }

        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (deviceId, name) in source)
        {
            var normalized = DeviceNameOverrides.Normalize(name);
            if (!string.IsNullOrWhiteSpace(deviceId) && normalized is not null)
            {
                names[deviceId] = normalized;
            }
        }

        // Keep the original instance when nothing changed, so equality checks stay stable.
        var unchanged = names.Count == source.Count
            && source.All(pair => names.TryGetValue(pair.Key, out var value) && value == pair.Value);
        return unchanged ? source : names;
    }

    private static NotificationSettings NormalizeNotifications(NotificationSettings? notifications)
    {
        var value = notifications ?? new NotificationSettings();
        return value with
        {
            LowBatterySound = value.LowBatterySound ?? new NotificationSoundSettings
            {
                Kind = NotificationSoundKind.SystemExclamation
            },
            CriticalBatterySound = value.CriticalBatterySound ?? new NotificationSoundSettings
            {
                Kind = NotificationSoundKind.SystemHand
            }
        };
    }
}
