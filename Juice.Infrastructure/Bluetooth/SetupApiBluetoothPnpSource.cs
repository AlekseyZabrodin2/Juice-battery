using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace Juice.Infrastructure.Bluetooth;

/// <summary>
/// Reads Bluetooth PnP nodes through SetupAPI (setupapi.dll). Only device properties are read:
/// Windows already holds the battery value reported by the headset, so no GATT connection is made.
/// Classic Bluetooth devices (BTHENUM) and Bluetooth LE devices (BTHLE) are both read.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class SetupApiBluetoothPnpSource : IBluetoothPnpSource
{
    private const string ClassicEnumerator = "BTHENUM";

    // Bluetooth LE devices (many modern mice and keyboards) are listed under their own enumerator.
    private const string LowEnergyEnumerator = "BTHLE";

    // Without a class GUID SetupAPI requires DIGCF_ALLCLASSES; the enumerator narrows the set to one enumerator's nodes.
    private const uint DigcfPresent = 0x00000002;
    private const uint DigcfAllClasses = 0x00000004;
    private const int ErrorNoMoreItems = 259;
    private const int ErrorInsufficientBuffer = 122;

    // DEVPROP_TYPE values from devpropdef.h
    private const uint DevPropTypeByte = 0x03;
    private const uint DevPropTypeBoolean = 0x11;
    private const uint DevPropTypeString = 0x12;

    private static readonly IntPtr InvalidHandle = new(-1);

    public IReadOnlyList<BluetoothPnpNode> EnumerateNodes()
    {
        // Classic enumerator is required. Failing to open the LE enumerator must not hide classic devices.
        var nodes = EnumerateByEnumerator(ClassicEnumerator, required: true);
        nodes.AddRange(EnumerateByEnumerator(LowEnergyEnumerator, required: false));
        return nodes;
    }

    private static List<BluetoothPnpNode> EnumerateByEnumerator(string enumerator, bool required)
    {
        var nodes = new List<BluetoothPnpNode>();

        var set = SetupDiGetClassDevsW(IntPtr.Zero, enumerator, IntPtr.Zero, DigcfPresent | DigcfAllClasses);
        if (set == InvalidHandle)
        {
            if (required)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), $"SetupDiGetClassDevs failed for {enumerator}");
            }

            return nodes;
        }

        try
        {
            for (uint index = 0; ; index++)
            {
                var data = new SpDevinfoData { CbSize = (uint)Marshal.SizeOf<SpDevinfoData>() };
                if (!SetupDiEnumDeviceInfo(set, index, ref data))
                {
                    var error = Marshal.GetLastWin32Error();
                    if (error == ErrorNoMoreItems)
                    {
                        break;
                    }

                    throw new Win32Exception(error, "SetupDiEnumDeviceInfo failed");
                }

                nodes.Add(ReadNode(set, ref data));
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }

        return nodes;
    }

    private static BluetoothPnpNode ReadNode(IntPtr set, ref SpDevinfoData data)
    {
        var instanceId = GetInstanceId(set, ref data);

        var friendlyName = ReadString(set, ref data, DevPropKeys.FriendlyName);
        var address = ReadString(set, ref data, DevPropKeys.BluetoothDeviceAddress);
        var isConnected = ReadBoolean(set, ref data, DevPropKeys.IsConnected);
        var battery = ReadByte(set, ref data, DevPropKeys.BatteryLevel);

        return new BluetoothPnpNode(instanceId, address, friendlyName, isConnected, battery);
    }

    private static string GetInstanceId(IntPtr set, ref SpDevinfoData data)
    {
        var buffer = new StringBuilder(512);
        if (!SetupDiGetDeviceInstanceIdW(set, ref data, buffer, (uint)buffer.Capacity, out _))
        {
            return string.Empty;
        }

        return buffer.ToString();
    }

    private static string? ReadString(IntPtr set, ref SpDevinfoData data, DevPropKey key)
    {
        var raw = ReadProperty(set, ref data, key, DevPropTypeString);
        if (raw is null)
        {
            return null;
        }

        var text = Encoding.Unicode.GetString(raw).TrimEnd('\0').Trim();
        return string.IsNullOrEmpty(text) ? null : text;
    }

    private static bool? ReadBoolean(IntPtr set, ref SpDevinfoData data, DevPropKey key)
    {
        var raw = ReadProperty(set, ref data, key, DevPropTypeBoolean);
        return raw is { Length: > 0 } ? raw[0] != 0 : null;
    }

    private static int? ReadByte(IntPtr set, ref SpDevinfoData data, DevPropKey key)
    {
        var raw = ReadProperty(set, ref data, key, DevPropTypeByte);
        if (raw is not { Length: > 0 })
        {
            return null;
        }

        // Battery levels above 100 are not valid percentages; treat them as unavailable rather than guessing.
        return raw[0] <= 100 ? raw[0] : null;
    }

    private static byte[]? ReadProperty(IntPtr set, ref SpDevinfoData data, DevPropKey key, uint expectedType)
    {
        if (!SetupDiGetDevicePropertyW(set, ref data, ref key, out var type, null, 0, out var required, 0))
        {
            var error = Marshal.GetLastWin32Error();
            if (error != ErrorInsufficientBuffer || required == 0)
            {
                // Property is absent on this node (ERROR_NOT_FOUND) or cannot be read.
                return null;
            }
        }

        if (type != expectedType)
        {
            return null;
        }

        var buffer = new byte[required];
        if (!SetupDiGetDevicePropertyW(set, ref data, ref key, out type, buffer, required, out _, 0))
        {
            return null;
        }

        return buffer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SpDevinfoData
    {
        public uint CbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct DevPropKey(Guid FormatId, uint PropertyId);

    private static class DevPropKeys
    {
        // Keys verified against live Windows 11 data (see docs/ARCHITECTURE.md, Stage 3).
        public static readonly DevPropKey FriendlyName = new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 14);
        public static readonly DevPropKey BluetoothDeviceAddress = new(new Guid("2bd67d8b-8beb-48d5-87e0-6cda3428040a"), 1);
        public static readonly DevPropKey IsConnected = new(new Guid("83da6326-97a6-4088-9453-a1923f573b29"), 15);
        public static readonly DevPropKey BatteryLevel = new(new Guid("104ea319-6ee2-4701-bd47-8ddbf425bbe5"), 2);
    }

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr SetupDiGetClassDevsW(IntPtr classGuid, string? enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInfo(IntPtr deviceInfoSet, uint memberIndex, ref SpDevinfoData deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool SetupDiGetDeviceInstanceIdW(
        IntPtr deviceInfoSet,
        ref SpDevinfoData deviceInfoData,
        StringBuilder deviceInstanceId,
        uint deviceInstanceIdSize,
        out uint requiredSize);

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool SetupDiGetDevicePropertyW(
        IntPtr deviceInfoSet,
        ref SpDevinfoData deviceInfoData,
        ref DevPropKey propertyKey,
        out uint propertyType,
        byte[]? propertyBuffer,
        uint propertyBufferSize,
        out uint requiredSize,
        uint flags);
}
