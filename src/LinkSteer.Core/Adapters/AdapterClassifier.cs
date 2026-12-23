using System.Net.NetworkInformation;

namespace LinkSteer.Core.Adapters;

/// <summary>Classifies Windows network interfaces into user-facing adapter categories.</summary>
public static class AdapterClassifier
{
    private static readonly string[] VpnKeywords =
    [
        "wireguard", "wintun", "openvpn", "tap-windows", "tailscale", "zerotier",
        "mullvad", "nordlynx", "proton", "cloudflare warp", "fortinet", "cisco anyconnect", "vpn"
    ];

    private static readonly string[] VirtualKeywords =
    [
        "hyper-v", "vethernet", "vmware", "virtualbox", "wsl", "docker", "npcap", "virtual"
    ];

    private static readonly string[] MobileUsbKeywords =
    [
        "rndis", "remote ndis", "tethering", "android", "iphone", "apple mobile device", "usb"
    ];

    /// <summary>Determines the <see cref="AdapterKind"/> from interface type, alias, and description.</summary>
    public static AdapterKind Classify(NetworkInterfaceType type, string name, string description)
    {
        if (type == NetworkInterfaceType.Loopback)
        {
            return AdapterKind.Loopback;
        }

        string text = $"{name} {description}";

        if (type is NetworkInterfaceType.Ppp or NetworkInterfaceType.Tunnel || ContainsAny(text, VpnKeywords))
        {
            return AdapterKind.Vpn;
        }

        if (ContainsAny(text, VirtualKeywords))
        {
            return AdapterKind.Virtual;
        }

        if (text.Contains("bluetooth", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("personal area network", StringComparison.OrdinalIgnoreCase))
        {
            return AdapterKind.Bluetooth;
        }

        if (type == NetworkInterfaceType.Wireless80211)
        {
            return AdapterKind.Wifi;
        }

        if (type is NetworkInterfaceType.Wwanpp or NetworkInterfaceType.Wwanpp2 ||
            ContainsAny(text, MobileUsbKeywords))
        {
            return AdapterKind.MobileUsb;
        }

        if (type is NetworkInterfaceType.Ethernet
            or NetworkInterfaceType.GigabitEthernet
            or NetworkInterfaceType.FastEthernetT
            or NetworkInterfaceType.FastEthernetFx
            or NetworkInterfaceType.Ethernet3Megabit)
        {
            return AdapterKind.Ethernet;
        }

        return AdapterKind.Other;
    }

    private static bool ContainsAny(string haystack, string[] needles)
    {
        foreach (string needle in needles)
        {
            if (haystack.Contains(needle, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }
}
