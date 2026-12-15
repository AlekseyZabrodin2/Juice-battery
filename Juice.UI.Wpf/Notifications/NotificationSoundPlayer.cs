using System.IO;
using System.Media;
using Juice.Core.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Juice.UI.Wpf.Notifications;

/// <summary>
/// Plays notification sounds: built-in SystemSounds, files from %WINDIR%\Media, or a user-picked .wav.
/// Missing custom/media files fall back to a system sound so an alert is never silent by accident
/// (unless the user explicitly chose <see cref="NotificationSoundKind.None"/>).
/// </summary>
public sealed class NotificationSoundPlayer
{
    private readonly ILogger<NotificationSoundPlayer> _logger;

    public NotificationSoundPlayer(ILogger<NotificationSoundPlayer>? logger = null)
    {
        _logger = logger ?? NullLogger<NotificationSoundPlayer>.Instance;
    }

    public void Play(NotificationSettings preferences, bool critical)
    {
        ArgumentNullException.ThrowIfNull(preferences);

        if (!preferences.SoundEnabled)
        {
            return;
        }

        var settings = critical ? preferences.CriticalBatterySound : preferences.LowBatterySound;
        settings ??= new NotificationSoundSettings();

        try
        {
            if (!TryPlay(settings, critical, out var reason) && settings.Kind != NotificationSoundKind.None)
            {
                _logger.LogWarning("Notification sound failed ({Reason}); playing system fallback", reason);
                PlaySystemFallback(critical);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Notification sound threw; playing system fallback");
            try
            {
                PlaySystemFallback(critical);
            }
            catch (Exception fallbackEx)
            {
                _logger.LogWarning(fallbackEx, "System fallback sound also failed");
            }
        }
    }

    /// <summary>Preview from the settings window. Returns an error message when playback fails.</summary>
    public string? Preview(NotificationSoundSettings settings, bool critical)
    {
        ArgumentNullException.ThrowIfNull(settings);

        try
        {
            if (TryPlay(settings, critical, out var reason))
            {
                return null;
            }

            if (settings.Kind == NotificationSoundKind.None)
            {
                return null;
            }

            PlaySystemFallback(critical);
            return $"Файл недоступен ({reason}). Проигран системный звук.";
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    private bool TryPlay(NotificationSoundSettings settings, bool critical, out string reason)
    {
        reason = string.Empty;

        switch (settings.Kind)
        {
            case NotificationSoundKind.None:
                return true;

            case NotificationSoundKind.SystemAsterisk:
                SystemSounds.Asterisk.Play();
                return true;

            case NotificationSoundKind.SystemExclamation:
                SystemSounds.Exclamation.Play();
                return true;

            case NotificationSoundKind.SystemHand:
                SystemSounds.Hand.Play();
                return true;

            case NotificationSoundKind.SystemQuestion:
                SystemSounds.Question.Play();
                return true;

            case NotificationSoundKind.SystemBeep:
                SystemSounds.Beep.Play();
                return true;

            case NotificationSoundKind.WindowsMedia:
            {
                var path = ResolveWindowsMediaPath(settings.FileName);
                if (path is null)
                {
                    reason = "файл Windows Media не найден";
                    return false;
                }

                PlayWaveFile(path);
                return true;
            }

            case NotificationSoundKind.Custom:
            {
                var path = settings.CustomPath;
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                {
                    reason = "свой файл не найден";
                    return false;
                }

                PlayWaveFile(path);
                return true;
            }

            default:
                reason = "неизвестный тип звука";
                return false;
        }
    }

    private static void PlaySystemFallback(bool critical)
    {
        if (critical)
        {
            SystemSounds.Hand.Play();
        }
        else
        {
            SystemSounds.Exclamation.Play();
        }
    }

    private static void PlayWaveFile(string path)
    {
        using var player = new SoundPlayer(path);
        player.Play();
    }

    public static string? ResolveWindowsMediaPath(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return null;
        }

        // Reject path tricks: only a plain file name under Windows\Media is allowed.
        if (fileName.IndexOfAny(['/', '\\', ':']) >= 0)
        {
            return null;
        }

        var path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "Media",
            fileName);

        return File.Exists(path) ? path : null;
    }
}
