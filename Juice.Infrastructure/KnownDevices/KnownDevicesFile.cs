using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Juice.Infrastructure.KnownDevices;

/// <summary>
/// Single JSON file (%LocalAppData%\Juice\devices.json) with one section per provider:
/// <c>{ "Logitech": [...], "Bluetooth": [...] }</c>.
/// Providers run in parallel, so all reads and writes go through one lock. Each write replaces only its own section.
/// A file in the old format (a bare array of Logitech records) is read as the <c>Logitech</c> section.
/// </summary>
internal static class KnownDevicesFile
{
    public const string LogitechSection = "Logitech";
    public const string BluetoothSection = "Bluetooth";

    private static readonly object SyncRoot = new();

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static IReadOnlyList<T> LoadSection<T>(string filePath, string section)
    {
        lock (SyncRoot)
        {
            var root = ReadRoot(filePath);
            if (root?[section] is not { } node)
            {
                return [];
            }

            try
            {
                return node.Deserialize<List<T>>(Options) ?? [];
            }
            catch (JsonException)
            {
                // A damaged section must not block startup: start empty and overwrite it on the next save.
                return [];
            }
        }
    }

    public static void SaveSection<T>(string filePath, string section, IReadOnlyList<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        lock (SyncRoot)
        {
            var root = ReadRoot(filePath) ?? new JsonObject();
            var newNode = JsonSerializer.SerializeToNode(items, Options)!;

            if (root[section] is { } existing && existing.ToJsonString() == newNode.ToJsonString())
            {
                return;
            }

            root[section] = newNode;
            Write(filePath, root.ToJsonString(Options));
        }
    }

    private static JsonObject? ReadRoot(string filePath)
    {
        if (!File.Exists(filePath))
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(File.ReadAllText(filePath)) switch
            {
                JsonObject obj => obj,
                JsonArray legacy => new JsonObject { [LogitechSection] = legacy },
                _ => null
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void Write(string filePath, string content)
    {
        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = filePath + ".tmp";
        File.WriteAllText(tempPath, content);
        File.Move(tempPath, filePath, overwrite: true);
    }
}
