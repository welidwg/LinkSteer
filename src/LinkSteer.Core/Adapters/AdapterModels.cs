namespace LinkSteer.Core.Adapters;

/// <summary>Normalized category of a Windows network adapter.</summary>
public enum AdapterKind
{
    Ethernet,
    Wifi,
    MobileUsb,
    Vpn,
    Bluetooth,
    Virtual,
    Loopback,
    Other
}

/// <summary>Operational state of a network adapter.</summary>
public enum AdapterStatus
{
    Up,
    Down,
    Other
}

/// <summary>Snapshot of a single network adapter and its IP configuration.</summary>
public sealed record NetworkAdapterInfo(
    string InterfaceGuid,
    string MacAddress,
    string Name,
    string Description,
    AdapterKind Kind,
    AdapterStatus Status,
    int InterfaceIndex,
    IReadOnlyList<string> IPv4Addresses,
    IReadOnlyList<string> IPv6Addresses,
    IReadOnlyList<string> IPv4Gateways,
    long LinkSpeedBps,
    IReadOnlyList<string>? IPv4DnsServers = null)
{
    /// <summary>Non-null view of configured IPv4 DNS servers on this adapter.</summary>
    public IReadOnlyList<string> DnsServers => IPv4DnsServers ?? [];

    /// <summary>True when the adapter is up, has an IPv4 address and gateway, and is not loopback.</summary>
    public bool IsRoutable =>
        Status == AdapterStatus.Up &&
        Kind != AdapterKind.Loopback &&
        IPv4Addresses.Count > 0 &&
        IPv4Gateways.Count > 0;

    /// <summary>Creates a stable reference for persisting rules.</summary>
    public AdapterRef ToRef() => new(InterfaceGuid, MacAddress, Description);
}

/// <summary>Stable adapter identity persisted in rules (never matched by display name).</summary>
public sealed record AdapterRef(string InterfaceGuid, string MacAddress, string Description);
