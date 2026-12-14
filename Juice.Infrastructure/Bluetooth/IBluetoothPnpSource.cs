namespace Juice.Infrastructure.Bluetooth;

/// <summary>Enumerates Bluetooth PnP nodes and their properties (read-only, no pairing or GATT connections).</summary>
public interface IBluetoothPnpSource
{
    IReadOnlyList<BluetoothPnpNode> EnumerateNodes();
}
