using Juice.Infrastructure.KnownDevices;

namespace Juice.Infrastructure.Logitech;

public interface ILogitechKnownDeviceStore
{
    IReadOnlyList<LogitechKnownDeviceRecord> Load();

    void Save(IReadOnlyList<LogitechKnownDeviceRecord> devices);
}

/// <summary>
/// Keeps paired Logitech devices (DeviceId, name, slot, last battery value) in the <c>Logitech</c> section
/// of devices.json, so that after a restart a sleeping or switched-off device is still shown with its last known value.
/// </summary>
public sealed class JsonLogitechKnownDeviceStore : ILogitechKnownDeviceStore
{
    private readonly string _filePath;

    public JsonLogitechKnownDeviceStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = filePath;
    }

    public string FilePath => _filePath;

    public IReadOnlyList<LogitechKnownDeviceRecord> Load() =>
        KnownDevicesFile.LoadSection<LogitechKnownDeviceRecord>(_filePath, KnownDevicesFile.LogitechSection);

    public void Save(IReadOnlyList<LogitechKnownDeviceRecord> devices)
    {
        ArgumentNullException.ThrowIfNull(devices);
        KnownDevicesFile.SaveSection(_filePath, KnownDevicesFile.LogitechSection, devices);
    }
}
