using System.IO;
using Juice.Core.Models;

namespace Juice.UI.Wpf.Notifications;

/// <summary>Builds the list of sound choices shown in the settings window.</summary>
public static class NotificationSoundCatalog
{
    private static readonly string[] PreferredMediaFiles =
    [
        "Windows Notify System Generic.wav",
        "Windows Notify Email.wav",
        "Windows Notify Messaging.wav",
        "Windows Notify Calendar.wav",
        "Windows Background.wav",
        "Windows Foreground.wav",
        "Windows Proximity Notification.wav",
        "Alarm01.wav",
        "Alarm02.wav",
        "Alarm03.wav",
        "chimes.wav",
        "chord.wav",
        "ding.wav",
        "notify.wav",
        "tada.wav"
    ];

    public static IReadOnlyList<SoundChoiceItem> BuildChoices()
    {
        var items = new List<SoundChoiceItem>
        {
            new("none", "Без звука", new NotificationSoundSettings { Kind = NotificationSoundKind.None }),
            new("sys-asterisk", "Системный: Asterisk", new NotificationSoundSettings { Kind = NotificationSoundKind.SystemAsterisk }),
            new("sys-exclamation", "Системный: Exclamation", new NotificationSoundSettings { Kind = NotificationSoundKind.SystemExclamation }),
            new("sys-hand", "Системный: Hand (критический)", new NotificationSoundSettings { Kind = NotificationSoundKind.SystemHand }),
            new("sys-question", "Системный: Question", new NotificationSoundSettings { Kind = NotificationSoundKind.SystemQuestion }),
            new("sys-beep", "Системный: Beep", new NotificationSoundSettings { Kind = NotificationSoundKind.SystemBeep })
        };

        var mediaDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media");
        if (Directory.Exists(mediaDir))
        {
            foreach (var fileName in PreferredMediaFiles)
            {
                var path = Path.Combine(mediaDir, fileName);
                if (!File.Exists(path))
                {
                    continue;
                }

                items.Add(new(
                    $"media:{fileName}",
                    $"Windows Media: {Path.GetFileNameWithoutExtension(fileName)}",
                    new NotificationSoundSettings
                    {
                        Kind = NotificationSoundKind.WindowsMedia,
                        FileName = fileName
                    }));
            }
        }

        items.Add(new(
            "custom",
            "Свой файл…",
            new NotificationSoundSettings { Kind = NotificationSoundKind.Custom }));

        return items;
    }

    public static string ToChoiceId(NotificationSoundSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        return settings.Kind switch
        {
            NotificationSoundKind.None => "none",
            NotificationSoundKind.SystemAsterisk => "sys-asterisk",
            NotificationSoundKind.SystemExclamation => "sys-exclamation",
            NotificationSoundKind.SystemHand => "sys-hand",
            NotificationSoundKind.SystemQuestion => "sys-question",
            NotificationSoundKind.SystemBeep => "sys-beep",
            NotificationSoundKind.WindowsMedia when !string.IsNullOrWhiteSpace(settings.FileName)
                => $"media:{settings.FileName}",
            NotificationSoundKind.Custom => "custom",
            _ => "sys-exclamation"
        };
    }

    public static NotificationSoundSettings FromChoice(
        SoundChoiceItem? choice,
        string? customPath,
        NotificationSoundSettings? previous = null)
    {
        if (choice is null)
        {
            return previous ?? new NotificationSoundSettings();
        }

        if (choice.Settings.Kind == NotificationSoundKind.Custom)
        {
            return new NotificationSoundSettings
            {
                Kind = NotificationSoundKind.Custom,
                CustomPath = string.IsNullOrWhiteSpace(customPath) ? previous?.CustomPath : customPath
            };
        }

        return choice.Settings;
    }

    public sealed record SoundChoiceItem(string Id, string Label, NotificationSoundSettings Settings)
    {
        public override string ToString() => Label;
    }
}
