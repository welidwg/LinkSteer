using System.Net.NetworkInformation;
using LinkSteer.Core.Adapters;

namespace LinkSteer.Tests;

public sealed class AdapterClassifierTests
{
    [Theory]
    [InlineData(NetworkInterfaceType.Ethernet, "Ethernet", "Realtek PCIe GbE Family Controller", AdapterKind.Ethernet)]
    [InlineData(NetworkInterfaceType.Wireless80211, "Wi-Fi", "Intel(R) Wi-Fi 6E AX211", AdapterKind.Wifi)]
    [InlineData(NetworkInterfaceType.Wireless80211, "Wi-Fi", "TP-Link Wireless USB Adapter", AdapterKind.Wifi)]
    [InlineData(NetworkInterfaceType.Ethernet, "Ethernet 2", "SAMSUNG Mobile USB Remote NDIS Network Device", AdapterKind.MobileUsb)]
    [InlineData(NetworkInterfaceType.Ethernet, "Ethernet 3", "Apple Mobile Device Ethernet", AdapterKind.MobileUsb)]
    [InlineData(NetworkInterfaceType.Tunnel, "WireGuard", "WireGuard Tunnel", AdapterKind.Vpn)]
    [InlineData(NetworkInterfaceType.Ethernet, "NordLynx", "NordLynx Tunnel", AdapterKind.Vpn)]
    [InlineData(NetworkInterfaceType.Ethernet, "vEthernet (Default Switch)", "Hyper-V Virtual Ethernet Adapter", AdapterKind.Virtual)]
    [InlineData(NetworkInterfaceType.Ethernet, "Bluetooth Network Connection", "Bluetooth Device (Personal Area Network)", AdapterKind.Bluetooth)]
    [InlineData(NetworkInterfaceType.Loopback, "Loopback Pseudo-Interface 1", "Software Loopback Interface 1", AdapterKind.Loopback)]
    public void ClassifyMapsExpectedKind(
        NetworkInterfaceType type,
        string name,
        string description,
        AdapterKind expected)
    {
        AdapterKind actual = AdapterClassifier.Classify(type, name, description);
        Assert.Equal(expected, actual);
    }
}
