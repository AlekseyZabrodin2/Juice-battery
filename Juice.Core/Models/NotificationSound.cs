namespace Juice.Core.Models;

/// <summary>How Juice picks a sound for a battery alert.</summary>
public enum NotificationSoundKind
{
    /// <summary>No sound from Juice (the tray balloon may still use a system cue).</summary>
    None = 0,

    SystemAsterisk = 1,
    SystemExclamation = 2,
    SystemHand = 3,
    SystemQuestion = 4,
    SystemBeep = 5,

    /// <summary>A .wav under %WINDIR%\Media. <see cref="NotificationSoundSettings.FileName"/> is the file name only.</summary>
    WindowsMedia = 6,

    /// <summary>User-picked .wav path in <see cref="NotificationSoundSettings.CustomPath"/>.</summary>
    Custom = 7
}

/// <summary>Sound choice for one alert level (low or critical).</summary>
public sealed record NotificationSoundSettings
{
    public NotificationSoundKind Kind { get; init; } = NotificationSoundKind.SystemExclamation;

    /// <summary>File name only, used when <see cref="Kind"/> is <see cref="NotificationSoundKind.WindowsMedia"/>.</summary>
    public string? FileName { get; init; }

    /// <summary>Full path, used when <see cref="Kind"/> is <see cref="NotificationSoundKind.Custom"/>.</summary>
    public string? CustomPath { get; init; }
}
