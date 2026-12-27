using LinkSteer.Core.Adapters;
using LinkSteer.Core.Rules;

namespace LinkSteer.Tests;

public sealed class RuleEvaluatorTests
{
    private static NetworkAdapterInfo MakeAdapter(string guid, bool up = true, string ip = "10.0.0.2", string gw = "10.0.0.1", int ifIdx = 6) =>
        new(
            InterfaceGuid: guid,
            MacAddress: "CE-90-8D-94-5F-8B",
            Name: "Ethernet 2",
            Description: "Samsung RNDIS",
            Kind: AdapterKind.MobileUsb,
            Status: up ? AdapterStatus.Up : AdapterStatus.Down,
            InterfaceIndex: ifIdx,
            IPv4Addresses: string.IsNullOrEmpty(ip) ? [] : [ip],
            IPv6Addresses: [],
            IPv4Gateways: string.IsNullOrEmpty(gw) ? [] : [gw],
            LinkSpeedBps: 426_000_000);

    [Fact]
    public void EvaluateRoutesToAdapterWhenUpAndRoutable()
    {
        var adapter = MakeAdapter("{G-USB}");
        var rule = new AppRule(Guid.NewGuid(), "FC27.exe", adapter.ToRef());

        var action = RuleEvaluator.Evaluate(rule, [adapter], globalEnabled: true);

        Assert.Equal(RuleActionKind.RouteToAdapter, action.Kind);
        Assert.Equal(6, action.InterfaceIndex);
        Assert.Equal("10.0.0.2", action.SourceIPv4);
    }

    [Fact]
    public void EvaluateFallsBackToDefaultWhenAdapterDownAndFallbackIsDefault()
    {
        var adapter = MakeAdapter("{G-USB}", up: false);
        var rule = new AppRule(Guid.NewGuid(), "FC27.exe", adapter.ToRef(), Fallback: FallbackBehavior.UseDefaultRoute);

        var action = RuleEvaluator.Evaluate(rule, [adapter], globalEnabled: true);

        Assert.Equal(RuleActionKind.PassThrough, action.Kind);
    }

    [Fact]
    public void EvaluateBlocksAppWhenAdapterDownAndFallbackIsBlock()
    {
        var adapter = MakeAdapter("{G-USB}", up: false);
        var rule = new AppRule(Guid.NewGuid(), "FC27.exe", adapter.ToRef(), Fallback: FallbackBehavior.BlockApp);

        var action = RuleEvaluator.Evaluate(rule, [adapter], globalEnabled: true);

        Assert.Equal(RuleActionKind.Block, action.Kind);
    }

    [Fact]
    public void EvaluatePassesThroughWhenGlobalDisabledOrRuleDisabled()
    {
        var adapter = MakeAdapter("{G-USB}");
        var rule = new AppRule(Guid.NewGuid(), "FC27.exe", adapter.ToRef(), Fallback: FallbackBehavior.BlockApp);

        Assert.Equal(RuleActionKind.PassThrough, RuleEvaluator.Evaluate(rule, [adapter], globalEnabled: false).Kind);
        Assert.Equal(RuleActionKind.PassThrough, RuleEvaluator.Evaluate(rule with { Enabled = false }, [adapter], globalEnabled: true).Kind);
    }

    [Fact]
    public void MatchProcessMatchesFullPathOrFileNameAndOptionalChild()
    {
        var adapterRef = new AdapterRef("{G-USB}", "", "");
        var launcherRule = new AppRule(Guid.NewGuid(), @"C:\Program Files\EA\EADesktop.exe", adapterRef, IncludeChildProcesses: true);
        var steamRule = new AppRule(Guid.NewGuid(), "steam.exe", adapterRef, IncludeChildProcesses: false);

        var procs = new Dictionary<uint, (string ExePath, uint ParentPid)>
        {
            [100] = (@"C:\Program Files\EA\EADesktop.exe", 1),
            [200] = (@"C:\Games\FC27\FC27.exe", 100),
            [300] = (@"D:\Steam\steam.exe", 1),
            [400] = (@"D:\Steam\steamapps\game.exe", 300)
        };

        var rules = new[] { launcherRule, steamRule };

        Assert.Equal(launcherRule.Id, RuleEvaluator.MatchProcess(@"C:\Games\FC27\FC27.exe", 200, procs, rules)?.Id);
        Assert.Equal(steamRule.Id, RuleEvaluator.MatchProcess(@"D:\Steam\steam.exe", 300, procs, rules)?.Id);
        Assert.Null(RuleEvaluator.MatchProcess(@"D:\Steam\steamapps\game.exe", 400, procs, rules));
    }

    [Fact]
    public void EvaluateUsesAdapterConfiguredIPv4DnsServer()
    {
        NetworkAdapterInfo adapter = MakeAdapter("{G-USB}") with
        {
            IPv4DnsServers = ["172.20.10.1", "8.8.8.8"]
        };
        var rule = new AppRule(Guid.NewGuid(), "FC27.exe", adapter.ToRef());

        EvaluatedRuleAction action = RuleEvaluator.Evaluate(rule, [adapter], globalEnabled: true);

        Assert.Equal(RuleActionKind.RouteToAdapter, action.Kind);
        Assert.Equal("172.20.10.1", action.TargetDnsIPv4);
        Assert.NotNull(action.AdapterDnsIPv4s);
        Assert.Equal(["172.20.10.1", "8.8.8.8"], action.AdapterDnsIPv4s);
    }

    [Fact]
    public void EvaluateSkipsInvalidOrApipaDnsAndFallsBackToCloudflare()
    {
        NetworkAdapterInfo adapter = MakeAdapter("{G-USB}") with
        {
            IPv4DnsServers = ["127.0.0.1", "169.254.1.1", "0.0.0.0", "fec0:0:0:ffff::1"]
        };
        var rule = new AppRule(Guid.NewGuid(), "FC27.exe", adapter.ToRef());

        EvaluatedRuleAction action = RuleEvaluator.Evaluate(rule, [adapter], globalEnabled: true);

        Assert.Equal(RuleActionKind.RouteToAdapter, action.Kind);
        Assert.Equal(RuleEvaluator.FallbackDnsIPv4, action.TargetDnsIPv4);
        Assert.Empty(action.AdapterDnsIPv4s!);

        NetworkAdapterInfo noDns = MakeAdapter("{G-WIFI}") with { IPv4DnsServers = [] };
        Assert.Equal(RuleEvaluator.FallbackDnsIPv4, RuleEvaluator.SelectAdapterDnsIPv4(noDns));
    }

    private static NetworkAdapterInfo MakeTypedAdapter(
        string guid,
        AdapterKind kind,
        int ifIdx,
        string ip,
        string gw = "10.0.0.1",
        bool up = true,
        IReadOnlyList<string>? dns = null) =>
        new(
            InterfaceGuid: guid,
            MacAddress: "00-11-22-33-44-55",
            Name: $"{kind} {ifIdx}",
            Description: $"{kind} adapter",
            Kind: kind,
            Status: up ? AdapterStatus.Up : AdapterStatus.Down,
            InterfaceIndex: ifIdx,
            IPv4Addresses: string.IsNullOrEmpty(ip) ? [] : [ip],
            IPv6Addresses: [],
            IPv4Gateways: string.IsNullOrEmpty(gw) ? [] : [gw],
            LinkSpeedBps: 1_000_000_000,
            IPv4DnsServers: dns);

    [Fact]
    public void EvaluateCombinesMultipleRoutablePhysicalAdapters()
    {
        var eth = MakeTypedAdapter("{G-ETH}", AdapterKind.Ethernet, 12, "192.168.1.10", "192.168.1.1", dns: ["192.168.1.1"]);
        var usb = MakeTypedAdapter("{G-USB}", AdapterKind.MobileUsb, 6, "172.20.10.2", "172.20.10.1", dns: ["172.20.10.1"]);
        var wifi = MakeTypedAdapter("{G-WIFI}", AdapterKind.Wifi, 18, "192.168.2.20", "192.168.2.1");
        var rule = new AppRule(Guid.NewGuid(), "steam.exe", new AdapterRef("", "", ""), Mode: RoutingMode.CombineLines);

        EvaluatedRuleAction action = RuleEvaluator.Evaluate(rule, [eth, usb, wifi], globalEnabled: true);

        Assert.Equal(RuleActionKind.CombineAdapters, action.Kind);
        Assert.NotNull(action.CombineTargets);
        Assert.Equal(3, action.CombineTargets.Count);
        Assert.Equal([6, 12, 18], action.CombineTargets.Select(t => t.InterfaceIndex).ToArray());
        Assert.Equal("172.20.10.1", action.CombineTargets[0].TargetDnsIPv4);
        Assert.Equal("192.168.1.1", action.CombineTargets[1].TargetDnsIPv4);
        Assert.Equal(RuleEvaluator.FallbackDnsIPv4, action.CombineTargets[2].TargetDnsIPv4);
    }

    [Fact]
    public void EvaluateCombineExcludesVpnVirtualLoopbackAndDownAdapters()
    {
        var eth = MakeTypedAdapter("{G-ETH}", AdapterKind.Ethernet, 5, "192.168.1.10", "192.168.1.1");
        var usb = MakeTypedAdapter("{G-USB}", AdapterKind.MobileUsb, 6, "172.20.10.2", "172.20.10.1");
        var vpn = MakeTypedAdapter("{G-VPN}", AdapterKind.Vpn, 7, "10.8.0.2", "10.8.0.1");
        var virt = MakeTypedAdapter("{G-VIRT}", AdapterKind.Virtual, 8, "172.18.0.1", "172.18.0.254");
        var loop = MakeTypedAdapter("{G-LOOP}", AdapterKind.Loopback, 1, "127.0.0.1", "127.0.0.1");
        var down = MakeTypedAdapter("{G-WIFI}", AdapterKind.Wifi, 9, "192.168.2.5", "192.168.2.1", up: false);
        var rule = new AppRule(Guid.NewGuid(), "steam.exe", new AdapterRef("", "", ""), Mode: RoutingMode.CombineLines);

        EvaluatedRuleAction action = RuleEvaluator.Evaluate(rule, [eth, usb, vpn, virt, loop, down], globalEnabled: true);

        Assert.Equal(RuleActionKind.CombineAdapters, action.Kind);
        Assert.NotNull(action.CombineTargets);
        Assert.Equal([5, 6], action.CombineTargets.Select(t => t.InterfaceIndex).ToArray());
    }

    [Fact]
    public void EvaluateCombineFallsBackToSingleAdapterWhenOnlyOneUp()
    {
        var eth = MakeTypedAdapter("{G-ETH}", AdapterKind.Ethernet, 5, "192.168.1.10", "192.168.1.1", dns: ["8.8.8.8"]);
        var down = MakeTypedAdapter("{G-USB}", AdapterKind.MobileUsb, 6, "172.20.10.2", "172.20.10.1", up: false);
        var rule = new AppRule(Guid.NewGuid(), "steam.exe", new AdapterRef("", "", ""), Mode: RoutingMode.CombineLines);

        EvaluatedRuleAction action = RuleEvaluator.Evaluate(rule, [eth, down], globalEnabled: true);

        Assert.Equal(RuleActionKind.RouteToAdapter, action.Kind);
        Assert.Equal(5, action.InterfaceIndex);
        Assert.Equal("192.168.1.10", action.SourceIPv4);
        Assert.Equal("8.8.8.8", action.TargetDnsIPv4);
    }

    [Fact]
    public void EvaluateCombineRespectsFallbackWhenNoPhysicalAdaptersUp()
    {
        var down = MakeTypedAdapter("{G-ETH}", AdapterKind.Ethernet, 5, "192.168.1.10", "192.168.1.1", up: false);
        var vpn = MakeTypedAdapter("{G-VPN}", AdapterKind.Vpn, 7, "10.8.0.2", "10.8.0.1");
        var defaultRule = new AppRule(Guid.NewGuid(), "steam.exe", new AdapterRef("", "", ""), Fallback: FallbackBehavior.UseDefaultRoute, Mode: RoutingMode.CombineLines);
        var blockRule = defaultRule with { Fallback = FallbackBehavior.BlockApp };

        Assert.Equal(RuleActionKind.PassThrough, RuleEvaluator.Evaluate(defaultRule, [down, vpn], globalEnabled: true).Kind);
        Assert.Equal(RuleActionKind.Block, RuleEvaluator.Evaluate(blockRule, [down, vpn], globalEnabled: true).Kind);
    }
}
