using LinkSteer.Core.Adapters;

namespace LinkSteer.Tests;

public sealed class AdapterMatcherTests
{
    private static NetworkAdapterInfo MakeAdapter(
        string guid,
        string name = "Ethernet",
        string mac = "34-5A-60-A7-07-87",
        string desc = "Realtek PCIe GbE",
        AdapterKind kind = AdapterKind.Ethernet,
        AdapterStatus status = AdapterStatus.Up,
        string ip = "192.168.1.10",
        string gw = "192.168.1.1") =>
        new(
            InterfaceGuid: guid,
            MacAddress: mac,
            Name: name,
            Description: desc,
            Kind: kind,
            Status: status,
            InterfaceIndex: 10,
            IPv4Addresses: string.IsNullOrEmpty(ip) ? [] : [ip],
            IPv6Addresses: [],
            IPv4Gateways: string.IsNullOrEmpty(gw) ? [] : [gw],
            LinkSpeedBps: 1_000_000_000);

    [Fact]
    public void ResolveMatchesByGuidEvenWhenNameAndMacChange()
    {
        var saved = new AdapterRef("{GUID-1}", "AA-BB-CC-DD-EE-01", "Samsung RNDIS");
        var live = new[]
        {
            MakeAdapter("{GUID-1}", name: "Ethernet 5", mac: "EE-07-E1-51-B2-0E", desc: "Samsung RNDIS")
        };

        var match = AdapterMatcher.Resolve(saved, live);

        Assert.NotNull(match);
        Assert.Equal("{GUID-1}", match.InterfaceGuid);
    }

    [Fact]
    public void ResolveFallsBackToUniqueMacWhenGuidChanges()
    {
        var saved = new AdapterRef("{OLD-GUID}", "34-5A-60-A7-07-87", "Realtek PCIe GbE");
        var live = new[]
        {
            MakeAdapter("{NEW-GUID}", mac: "34-5A-60-A7-07-87", desc: "Different Desc")
        };

        var match = AdapterMatcher.Resolve(saved, live);

        Assert.NotNull(match);
        Assert.Equal("{NEW-GUID}", match.InterfaceGuid);
    }

    [Fact]
    public void ResolveReturnsNullWhenMacIsAmbiguousAndGuidMissing()
    {
        var saved = new AdapterRef("{OLD-GUID}", "34-5A-60-A7-07-87", "");
        var live = new[]
        {
            MakeAdapter("{GUID-A}", mac: "34-5A-60-A7-07-87", desc: "Adapter A"),
            MakeAdapter("{GUID-B}", mac: "34-5A-60-A7-07-87", desc: "Adapter B")
        };

        Assert.Null(AdapterMatcher.Resolve(saved, live));
    }

    [Fact]
    public void ResolveFallsBackToUniqueDescription()
    {
        var saved = new AdapterRef("{OLD-GUID}", "00-00-00-00-00-01", "SAMSUNG Mobile USB Remote NDIS");
        var live = new[]
        {
            MakeAdapter("{NEW-GUID}", mac: "02-00-00-00-00-02", desc: "SAMSUNG Mobile USB Remote NDIS")
        };

        var match = AdapterMatcher.Resolve(saved, live);

        Assert.NotNull(match);
        Assert.Equal("{NEW-GUID}", match.InterfaceGuid);
    }

    [Fact]
    public void DiffDetectsAddedRemovedAndUpdated()
    {
        var a1 = MakeAdapter("{G1}", status: AdapterStatus.Up);
        var a2 = MakeAdapter("{G2}", name: "Ethernet 2", ip: "10.0.0.2");

        var a1Down = a1 with { Status = AdapterStatus.Down };
        var a3 = MakeAdapter("{G3}", name: "Wi-Fi", kind: AdapterKind.Wifi);

        var diff = AdapterMatcher.Diff([a1, a2], [a1Down, a3]);

        Assert.True(diff.HasChanges);
        Assert.Single(diff.Added, a => a.InterfaceGuid == "{G3}");
        Assert.Single(diff.Removed, a => a.InterfaceGuid == "{G2}");
        Assert.Single(diff.Updated, a => a.InterfaceGuid == "{G1}" && a.Status == AdapterStatus.Down);
    }

    [Fact]
    public void DiffNoChangesWhenSnapshotsEqual()
    {
        var a1 = MakeAdapter("{G1}");
        var a1Copy = MakeAdapter("{G1}");

        var diff = AdapterMatcher.Diff([a1], [a1Copy]);

        Assert.False(diff.HasChanges);
    }

    [Fact]
    public void IsRoutableRequiresUpIpAndGateway()
    {
        Assert.True(MakeAdapter("{G1}").IsRoutable);
        Assert.False(MakeAdapter("{G1}", status: AdapterStatus.Down).IsRoutable);
        Assert.False(MakeAdapter("{G1}", gw: "").IsRoutable);
        Assert.False(MakeAdapter("{G1}", ip: "").IsRoutable);
        Assert.False(MakeAdapter("{G1}", kind: AdapterKind.Loopback).IsRoutable);
    }
}
