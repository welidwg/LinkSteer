using System.Net.NetworkInformation;
using System.Net.Sockets;
using LinkSteer.Core.Adapters;

namespace LinkSteer.Service.Adapters;

/// <summary>Reads live Windows network adapter state via <see cref="NetworkInterface"/>.</summary>
public static class NetworkAdapterReader
{
    private static readonly string[] IgnoredFilterSuffixes =
    [
        "-QoS Packet Scheduler-0000",
        "-WFP Native MAC Layer LightWeight Filter-0000",
        "-WFP 802.3 MAC Layer LightWeight Filter-0000",
        "-Native WiFi Filter Driver-0000",
        "-Virtual WiFi Filter Driver-0000"
    ];

    private static readonly string[] IgnoredSystemDescriptions =
    [
        "Microsoft Kernel Debug Network Adapter",
        "Microsoft 6to4 Adapter",
        "Microsoft IP-HTTPS Platform",
        "Teredo Tunneling Pseudo-Interface",
        "Microsoft Teredo Tunneling",
        "RAS Async Adapter",
        "WAN Miniport"
    ];

    /// <summary>Captures a snapshot of all current network adapters.</summary>
    public static IReadOnlyList<NetworkAdapterInfo> GetSnapshot(bool includeLoopback = false)
    {
        var result = new List<NetworkAdapterInfo>();
        foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (IsSystemFilterOrPseudo(nic))
            {
                continue;
            }

            var kind = AdapterClassifier.Classify(nic.NetworkInterfaceType, nic.Name, nic.Description);
            if (!includeLoopback && kind == AdapterKind.Loopback)
            {
                continue;
            }

            result.Add(ReadAdapter(nic, kind));
        }

        result.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return result;
    }

    private static bool IsSystemFilterOrPseudo(NetworkInterface nic)
    {
        foreach (string suffix in IgnoredFilterSuffixes)
        {
            if (nic.Name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ||
                nic.Description.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        foreach (string ignored in IgnoredSystemDescriptions)
        {
            if (nic.Description.Contains(ignored, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static NetworkAdapterInfo ReadAdapter(NetworkInterface nic, AdapterKind kind)
    {
        var ipv4 = new List<string>();
        var ipv6 = new List<string>();
        var gateways = new List<string>();
        var dnsV4 = new List<string>();
        int ifIndex = 0;

        try
        {
            IPInterfaceProperties props = nic.GetIPProperties();
            foreach (UnicastIPAddressInformation uni in props.UnicastAddresses)
            {
                if (uni.Address.AddressFamily == AddressFamily.InterNetwork)
                {
                    ipv4.Add(uni.Address.ToString());
                }
                else if (uni.Address.AddressFamily == AddressFamily.InterNetworkV6 && !uni.Address.IsIPv6LinkLocal)
                {
                    ipv6.Add(uni.Address.ToString());
                }
            }

            foreach (GatewayIPAddressInformation gw in props.GatewayAddresses)
            {
                if (gw.Address.AddressFamily == AddressFamily.InterNetwork)
                {
                    gateways.Add(gw.Address.ToString());
                }
            }

            foreach (System.Net.IPAddress dns in props.DnsAddresses)
            {
                if (dns.AddressFamily == AddressFamily.InterNetwork && !System.Net.IPAddress.IsLoopback(dns))
                {
                    dnsV4.Add(dns.ToString());
                }
            }

            if (nic.Supports(NetworkInterfaceComponent.IPv4))
            {
                ifIndex = props.GetIPv4Properties()?.Index ?? 0;
            }
        }
        catch (NetworkInformationException)
        {
            // Transient error when an adapter is disconnecting mid-enumeration.
        }

        AdapterStatus status = nic.OperationalStatus switch
        {
            OperationalStatus.Up => AdapterStatus.Up,
            OperationalStatus.Down => AdapterStatus.Down,
            _ => AdapterStatus.Other
        };

        string mac = FormatMac(nic.GetPhysicalAddress());
        long speed = nic.Speed > 0 ? nic.Speed : 0;

        return new NetworkAdapterInfo(
            InterfaceGuid: nic.Id,
            MacAddress: mac,
            Name: nic.Name,
            Description: nic.Description,
            Kind: kind,
            Status: status,
            InterfaceIndex: ifIndex,
            IPv4Addresses: ipv4,
            IPv6Addresses: ipv6,
            IPv4Gateways: gateways,
            LinkSpeedBps: speed,
            IPv4DnsServers: dnsV4);
    }

    private static string FormatMac(PhysicalAddress address)
    {
        byte[] bytes = address.GetAddressBytes();
        return bytes.Length == 0 ? string.Empty : string.Join("-", bytes.Select(b => b.ToString("X2", System.Globalization.CultureInfo.InvariantCulture)));
    }
}
