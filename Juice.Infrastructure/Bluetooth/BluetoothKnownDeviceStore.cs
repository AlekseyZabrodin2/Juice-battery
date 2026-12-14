using Juice.Core.Enums;
using Juice.Infrastructure.KnownDevices;

namespace Juice.Infrastructure.Bluetooth;

/// <summary>
/// Last battery value of a Bluetooth device, kept between application runs.
/// <see cref="DeviceType"/> defaults to Headphones so that records written before the type was stored still load.
/// </summary>
public sealed record BluetoothKnownDeviceRecord(
    string DeviceId,
    string Name,
    int BatteryLevel,
    DateTimeOffset LastUpdated,
    BatteryDeviceType DeviceType = BatteryDeviceType.Headphones);

public interface IBluetoothKnownDeviceStore
{
    IReadOnlyList<BluetoothKnownDeviceRecord> Load();

    void Save(IReadOnlyList<BluetoothKnownDeviceRecord> devices);
}

/// <summary>
/// Keeps Bluetooth devices and their last known battery level in the <c>Bluetooth</c> section of devices.json,
/// so that headphones switched off at application start are still shown with their last value.
/// </summary>
public sealed class JsonBluetoothKnownDeviceStore : IBluetoothKnownDeviceStore
{
    private readonly string _filePath;

    public JsonBluetoothKnownDeviceStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = filePath;
    }

    public string FilePath => _filePath;

    public IReadOnlyList<BluetoothKnownDeviceRecord> Load() =>
        KnownDevicesFile.LoadSection<BluetoothKnownDeviceRecord>(_filePath, KnownDevicesFile.BluetoothSection);

    public void Save(IReadOnlyList<BluetoothKnownDeviceRecord> devices)
    {
        ArgumentNullException.ThrowIfNull(devices);
        KnownDevicesFile.SaveSection(_filePath, KnownDevicesFile.BluetoothSection, devices);
    }
}
