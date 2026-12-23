using System.Runtime.InteropServices;

namespace LinkSteer.Engine;

internal enum DivertLayer
{
    Network = 0,
    NetworkForward = 1,
    Flow = 2,
    Socket = 3,
    Reflect = 4
}

[Flags]
internal enum DivertOpenFlags : ulong
{
    None = 0,
    Sniff = 0x1,
    Drop = 0x2,
    RecvOnly = 0x4,
    SendOnly = 0x8
}

internal static class DivertSocketEvent
{
    public const byte Bind = 5;
    public const byte Connect = 6;
    public const byte Listen = 7;
    public const byte Accept = 8;
    public const byte Close = 9;
}

/// <summary>WINDIVERT_ADDRESS (80 bytes).</summary>
[StructLayout(LayoutKind.Explicit, Size = 80)]
internal struct DivertAddress
{
    [FieldOffset(0)] public long Timestamp;
    [FieldOffset(8)] public uint Bits;
    [FieldOffset(16)] public uint IfIdx;
    [FieldOffset(20)] public uint SubIfIdx;
    [FieldOffset(32)] public uint ProcessId;
    [FieldOffset(68)] public ushort LocalPort;
    [FieldOffset(70)] public ushort RemotePort;
    [FieldOffset(72)] public byte Protocol;

    public readonly byte Event => (byte)((Bits >> 8) & 0xFF);
}

internal static unsafe class WinDivertNative
{
    private const string Dll = "WinDivert.dll";

    [DllImport(Dll, SetLastError = true, CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory)]
    public static extern nint WinDivertOpen(
        [MarshalAs(UnmanagedType.LPStr)] string filter,
        DivertLayer layer,
        short priority,
        DivertOpenFlags flags);

    [DllImport(Dll, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool WinDivertRecv(nint handle, byte* packet, uint packetLen, out uint recvLen, DivertAddress* addr);

    [DllImport(Dll, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool WinDivertSend(nint handle, byte* packet, uint packetLen, out uint sendLen, DivertAddress* addr);

    [DllImport(Dll, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool WinDivertShutdown(nint handle, int how);

    [DllImport(Dll, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool WinDivertClose(nint handle);

    [DllImport(Dll)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool WinDivertHelperCalcChecksums(byte* packet, uint packetLen, DivertAddress* addr, ulong flags);
}

internal static class IpHlpNative
{
    [DllImport("iphlpapi.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetExtendedTcpTable(nint table, ref int size, [MarshalAs(UnmanagedType.Bool)] bool order, int af, int tableClass, uint reserved);

    [DllImport("iphlpapi.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetExtendedUdpTable(nint table, ref int size, [MarshalAs(UnmanagedType.Bool)] bool order, int af, int tableClass, uint reserved);

    private const int AfInet = 2;
    private const int AfInet6 = 23;
    private const int TcpTableOwnerPidAll = 5;
    private const int UdpTableOwnerPid = 1;

    /// <summary>Looks up the owning PID of a local TCP/UDP port, or returns 0 if not found.</summary>
    public static uint FindPortOwner(byte proto, ushort localPort, bool isV6)
    {
        int af = isV6 ? AfInet6 : AfInet;
        bool tcp = proto == 6;
        int rowSize = tcp ? (isV6 ? 56 : 24) : (isV6 ? 28 : 12);
        int portOff = tcp ? (isV6 ? 20 : 8) : (isV6 ? 20 : 4);
        int pidOff = rowSize - 4;
        int size = 0;

        _ = tcp
            ? GetExtendedTcpTable(0, ref size, false, af, TcpTableOwnerPidAll, 0)
            : GetExtendedUdpTable(0, ref size, false, af, UdpTableOwnerPid, 0);

        for (int attempt = 0; attempt < 3; attempt++)
        {
            size += 4096;
            nint buf = Marshal.AllocHGlobal(size);
            try
            {
                uint rc = tcp
                    ? GetExtendedTcpTable(buf, ref size, false, af, TcpTableOwnerPidAll, 0)
                    : GetExtendedUdpTable(buf, ref size, false, af, UdpTableOwnerPid, 0);
                if (rc == 122) // ERROR_INSUFFICIENT_BUFFER
                {
                    continue;
                }
                if (rc != 0)
                {
                    return 0;
                }

                int count = Marshal.ReadInt32(buf);
                for (int i = 0; i < count; i++)
                {
                    nint row = buf + 4 + (i * rowSize);
                    int raw = Marshal.ReadInt32(row + portOff);
                    ushort port = (ushort)(((raw & 0xFF) << 8) | ((raw >> 8) & 0xFF));
                    if (port == localPort)
                    {
                        return (uint)Marshal.ReadInt32(row + pidOff);
                    }
                }
                return 0;
            }
            finally
            {
                Marshal.FreeHGlobal(buf);
            }
        }

        return 0;
    }
}
