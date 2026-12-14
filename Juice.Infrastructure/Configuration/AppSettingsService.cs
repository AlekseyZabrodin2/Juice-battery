using System.Text;
using System.Text.Json;
using Juice.Core.Interfaces;
using Juice.Core.Models;
using Juice.Core.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Juice.Infrastructure.Configuration;

/// <summary>
/// Reads and writes settings as JSON. A missing or damaged file yields defaults and never blocks startup.
/// Writes go to a temporary file first, so a crash during save cannot leave a half-written file.
/// </summary>
public sealed class AppSettingsService : ISettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _filePath;
    private readonly ILogger<AppSettingsService> _logger;
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private volatile AppSettings _current;

    public AppSettingsService(string filePath, ILogger<AppSettingsService>? logger = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        _filePath = filePath;
        _logger = logger ?? NullLogger<AppSettingsService>.Instance;
        _current = Load();
    }

    public AppSettings Current => _current;

    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var normalized = AppSettingsValidator.Normalize(settings);
        var json = JsonSerializer.Serialize(normalized, JsonOptions);

        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var temporary = _filePath + ".tmp";
            await File.WriteAllTextAsync(temporary, json, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
            File.Move(temporary, _filePath, overwrite: true);

            _current = normalized;
            _logger.LogInformation("Settings saved to {Path}", _filePath);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private AppSettings Load()
    {
        if (!File.Exists(_filePath))
        {
            return AppSettingsValidator.Normalize(new AppSettings());
        }

        try
        {
            var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_filePath, Encoding.UTF8));
            return loaded is null
                ? AppSettingsValidator.Normalize(new AppSettings())
                : AppSettingsValidator.Normalize(loaded);
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            _logger.LogWarning(ex, "Settings file {Path} could not be read; using defaults", _filePath);
            return AppSettingsValidator.Normalize(new AppSettings());
        }
    }
}
