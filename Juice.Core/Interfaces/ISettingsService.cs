using Juice.Core.Models;

namespace Juice.Core.Interfaces;

public interface ISettingsService
{
    /// <summary>Settings in effect. Always normalized and valid.</summary>
    AppSettings Current { get; }

    /// <summary>Validates, normalizes and writes the settings to disk, then makes them current.</summary>
    Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default);
}
