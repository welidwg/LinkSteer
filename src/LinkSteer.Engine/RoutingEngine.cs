using System.Collections.Concurrent;
using System.ComponentModel;
using System.Net;
using System.Runtime.InteropServices;
using LinkSteer.Core.Adapters;
using LinkSteer.Core.Ipc;
using LinkSteer.Core.Rules;

namespace LinkSteer.Engine;

/// <summary>
/// WinDivert-based per-process TCP/UDP routing engine.
/// Keeps all rules in memory; stopping or calling <see cref="PanicReset"/> immediately restores normal networking.
/// </summary>
public sealed unsafe class RoutingEngine : IDisposable
{
    private record struct NatKey(byte Proto, ushort LocalPort, uint RemoteIp, ushort RemotePort);
    private record struct FlowKey(byte Proto, ushort LocalPort, uint RemoteIp, ushort RemotePort);

    private sealed class FlowAssignment(int interfaceIndex)
    {
        public int InterfaceIndex { get; } = interfaceIndex;
        public long LastSeenTicks = Environment.TickCount64;
    }

    private readonly record struct ResolvedPidPolicy(Guid RuleId, EvaluatedRuleAction Action)
    {
        public static readonly ResolvedPidPolicy PassThrough = new(Guid.Empty, EvaluatedRuleAction.PassThrough);
    }
    private sealed class NatEntry(
        uint origSrcIp,
        uint origDstIp,
        uint origIfIdx,
        uint origSubIfIdx,
        string exePath,
        string adapterName,
        AdapterKind adapterKind)
    {
        public uint OrigSrcIp { get; } = origSrcIp;
        public uint OrigDstIp { get; } = origDstIp;
        public uint OrigIfIdx { get; } = origIfIdx;
        public uint OrigSubIfIdx { get; } = origSubIfIdx;
        public string ExePath { get; } = exePath;
        public string AdapterName { get; } = adapterName;
        public AdapterKind AdapterKind { get; } = adapterKind;
        public long LastSeenTicks = Environment.TickCount64;
    }

    private sealed record CompiledRoute(
        int InterfaceIndex,
        uint SourceIp,
        uint PrimaryDnsIp,
        HashSet<uint> AdapterDnsIps,
        string AdapterName,
        AdapterKind AdapterKind);

    private record struct PortOwnerCache(uint Pid, long ExpiresTicks);

    private sealed class TrafficCounter
    {
        public string ExePath { get; }
        public string AdapterName { get; set; }
        public AdapterKind AdapterKind { get; set; }
        public long TotalUp;
        public long TotalDown;
        public long LastSampleUp;
        public long LastSampleDown;

        public TrafficCounter(string exePath, string adapterName, AdapterKind adapterKind)
        {
            ExePath = exePath;
            AdapterName = adapterName;
            AdapterKind = adapterKind;
        }
    }

    private sealed class PolicySnapshot
    {
        public static readonly PolicySnapshot Empty = new([], [], [], [], [], [], null, false);

        public IReadOnlyList<(AppRule Rule, EvaluatedRuleAction Action)> EvaluatedRules { get; }
        public AppRule[] RulesOnly { get; }
        public HashSet<uint> TargetAdapterIps { get; }
        public Dictionary<int, CompiledRoute> RoutesByIfIdx { get; }
        public Dictionary<Guid, CompiledRoute[]> CombineRoutesByRuleId { get; }
        public HashSet<uint> DeadAdapterIps { get; }
        public CompiledRoute? RescueDnsRoute { get; }
        public ConcurrentDictionary<uint, ResolvedPidPolicy> PidActionCache { get; } = new();
        public bool HasActiveRules { get; }

        public PolicySnapshot(
            IReadOnlyList<(AppRule Rule, EvaluatedRuleAction Action)> evaluatedRules,
            AppRule[] rulesOnly,
            HashSet<uint> targetAdapterIps,
            Dictionary<int, CompiledRoute> routesByIfIdx,
            Dictionary<Guid, CompiledRoute[]> combineRoutesByRuleId,
            HashSet<uint> deadAdapterIps,
            CompiledRoute? rescueDnsRoute,
            bool hasActiveRules)
        {
            EvaluatedRules = evaluatedRules;
            RulesOnly = rulesOnly;
            TargetAdapterIps = targetAdapterIps;
            RoutesByIfIdx = routesByIfIdx;
            CombineRoutesByRuleId = combineRoutesByRuleId;
            DeadAdapterIps = deadAdapterIps;
            RescueDnsRoute = rescueDnsRoute;
            HasActiveRules = hasActiveRules;
        }
    }

    private readonly Lock _lifecycleGate = new();
    private readonly ProcessTracker _processes = new();
    private readonly ConcurrentDictionary<(byte Proto, ushort LocalPort), uint> _socketPorts = new();
    private readonly ConcurrentDictionary<(byte Proto, ushort LocalPort), PortOwnerCache> _ownerCache = new();
    private readonly ConcurrentDictionary<NatKey, NatEntry> _nat = new();
    private readonly ConcurrentDictionary<FlowKey, FlowAssignment> _combineFlows = new();
    private readonly ConcurrentDictionary<string, TrafficCounter> _traffic = new(StringComparer.OrdinalIgnoreCase);
    private long _lastTrafficSampleTicks = Environment.TickCount64;
    private long _combineCounter;

    private volatile PolicySnapshot _policy = PolicySnapshot.Empty;
    private volatile bool _running;
    private bool _disposed;
    private string _activeInboundFilter = string.Empty;

    private nint _hSocket = -1;
    private nint _hOut = -1;
    private nint _hIn = -1;
    private Thread? _socketThread;
    private Thread? _outThread;
    private Thread? _inThread;
    private Timer? _cleanupTimer;

    private long _routedOut;
    private long _routedIn;
    private long _blocked;
    private long _droppedV6;
    private long _passed;
    private long _dnsSteered;

    public bool IsRunning => _running;

    /// <summary>Updates the active routing policy and starts/stops the WinDivert loops as needed.</summary>
    public void ApplyPolicy(
        IReadOnlyList<AppRule> rules,
        IReadOnlyList<NetworkAdapterInfo> adapters,
        bool globalEnabled,
        IReadOnlyList<string>? deadAdapterIPv4s = null)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(adapters);

        var evaluated = new List<(AppRule Rule, EvaluatedRuleAction Action)>();
        var targetIps = new HashSet<uint>();
        var adapterMeta = new Dictionary<int, (string Name, AdapterKind Kind)>();
        var routesByIfIdx = new Dictionary<int, CompiledRoute>();
        var combineRoutesByRuleId = new Dictionary<Guid, CompiledRoute[]>();
        CompiledRoute? rescueRoute = null;
        foreach (NetworkAdapterInfo a in adapters)
        {
            if (a.InterfaceIndex > 0)
            {
                adapterMeta[a.InterfaceIndex] = (a.Name, a.Kind);
            }
        }

        CompiledRoute? RegisterRoute(int ifIdx, string? sourceIPv4, string? targetDnsIPv4, IReadOnlyList<string>? adapterDnsIPv4s)
        {
            if (!IPAddress.TryParse(sourceIPv4, out IPAddress? ip))
            {
                return null;
            }

            uint srcIpUint = BitConverter.ToUInt32(ip.GetAddressBytes());
            targetIps.Add(srcIpUint);

            if (!routesByIfIdx.TryGetValue(ifIdx, out CompiledRoute? route))
            {
                uint primaryDns = TryParseIPv4Uint(targetDnsIPv4 ?? RuleEvaluator.FallbackDnsIPv4);
                if (primaryDns == 0)
                {
                    primaryDns = TryParseIPv4Uint(RuleEvaluator.FallbackDnsIPv4);
                }

                var dnsSet = new HashSet<uint>();
                if (adapterDnsIPv4s is not null)
                {
                    foreach (string dnsStr in adapterDnsIPv4s)
                    {
                        uint dnsUint = TryParseIPv4Uint(dnsStr);
                        if (dnsUint != 0)
                        {
                            dnsSet.Add(dnsUint);
                        }
                    }
                }

                (string name, AdapterKind kind) = adapterMeta.TryGetValue(ifIdx, out var meta)
                    ? meta
                    : ($"if#{ifIdx}", AdapterKind.Other);
                route = new CompiledRoute(ifIdx, srcIpUint, primaryDns, dnsSet, name, kind);
                routesByIfIdx[ifIdx] = route;
            }

            rescueRoute ??= route;
            return route;
        }

        bool anyActive = false;

        if (globalEnabled)
        {
            foreach (AppRule rule in rules)
            {
                EvaluatedRuleAction action = RuleEvaluator.Evaluate(rule, adapters, globalEnabled: true);
                if (action.Kind == RuleActionKind.PassThrough)
                {
                    continue;
                }

                anyActive = true;
                evaluated.Add((rule, action));
                if (action.Kind == RuleActionKind.RouteToAdapter)
                {
                    _ = RegisterRoute(action.InterfaceIndex, action.SourceIPv4, action.TargetDnsIPv4, action.AdapterDnsIPv4s);
                }
                else if (action.Kind == RuleActionKind.CombineAdapters && action.CombineTargets is { Count: > 0 })
                {
                    var compiledList = new List<CompiledRoute>(action.CombineTargets.Count);
                    foreach (EvaluatedTarget target in action.CombineTargets)
                    {
                        CompiledRoute? compiled = RegisterRoute(target.InterfaceIndex, target.SourceIPv4, target.TargetDnsIPv4, target.AdapterDnsIPv4s);
                        if (compiled is not null)
                        {
                            compiledList.Add(compiled);
                        }
                    }

                    if (compiledList.Count > 0)
                    {
                        combineRoutesByRuleId[rule.Id] = compiledList.ToArray();
                    }
                }
            }
        }

        var deadIps = new HashSet<uint>();
        if (deadAdapterIPv4s is not null)
        {
            foreach (string ipStr in deadAdapterIPv4s)
            {
                uint deadIp = TryParseIPv4Uint(ipStr);
                if (deadIp != 0 && !targetIps.Contains(deadIp))
                {
                    deadIps.Add(deadIp);
                }
            }
        }

        var rulesOnly = new AppRule[evaluated.Count];
        for (int i = 0; i < evaluated.Count; i++)
        {
            rulesOnly[i] = evaluated[i].Rule;
        }

        _policy = new PolicySnapshot(evaluated, rulesOnly, targetIps, routesByIfIdx, combineRoutesByRuleId, deadIps, rescueRoute, anyActive);

        string nextInboundFilter = BuildInboundFilter(targetIps);

        lock (_lifecycleGate)
        {
            if (_disposed)
            {
                return;
            }

            if (anyActive && !_running)
            {
                _activeInboundFilter = nextInboundFilter;
                StartLocked();
            }
            else if (!anyActive && _running)
            {
                StopLocked();
            }
            else if (_running && !string.Equals(_activeInboundFilter, nextInboundFilter, StringComparison.Ordinal))
            {
                _activeInboundFilter = nextInboundFilter;
                RestartInboundLocked();
            }
        }
    }

    private static string BuildInboundFilter(HashSet<uint> targetIps)
    {
        if (targetIps.Count == 0)
        {
            return string.Empty;
        }

        const string protoFilter = "(tcp or (udp and udp.SrcPort != 67 and udp.DstPort != 67 and udp.SrcPort != 68 and udp.DstPort != 68))";
        string addrFilter = string.Join(" or ", targetIps.Select(ip => $"ip.DstAddr == {new IPAddress(ip)}"));
        return $"inbound and !loopback and ip and ({addrFilter}) and {protoFilter}";
    }

    /// <summary>Immediately stops routing and clears all in-memory NAT/port state.</summary>
    public void PanicReset()
    {
        _policy = PolicySnapshot.Empty;
        lock (_lifecycleGate)
        {
            StopLocked();
        }
    }

    private static uint TryParseIPv4Uint(string? ipStr) =>
        IPAddress.TryParse(ipStr, out IPAddress? parsed) &&
        parsed.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
            ? BitConverter.ToUInt32(parsed.GetAddressBytes())
            : 0;

    public EngineStatsDto GetStats() => new(
        Interlocked.Read(ref _routedOut),
        Interlocked.Read(ref _routedIn),
        Interlocked.Read(ref _blocked),
        Interlocked.Read(ref _droppedV6),
        Interlocked.Read(ref _passed),
        _nat.Count,
        Interlocked.Read(ref _dnsSteered));

    /// <summary>Computes per-app upload/download rates since the last sample.</summary>
    public IReadOnlyList<AppTrafficDto> SampleTraffic()
    {
        long now = Environment.TickCount64;
        long prev = Interlocked.Exchange(ref _lastTrafficSampleTicks, now);
        double secs = Math.Max((now - prev) / 1000.0, 0.25);

        var list = new List<AppTrafficDto>(_traffic.Count);
        foreach (TrafficCounter c in _traffic.Values)
        {
            long up = Interlocked.Read(ref c.TotalUp);
            long down = Interlocked.Read(ref c.TotalDown);
            long dUp = up - Interlocked.Exchange(ref c.LastSampleUp, up);
            long dDown = down - Interlocked.Exchange(ref c.LastSampleDown, down);

            list.Add(new AppTrafficDto(
                Path.GetFileNameWithoutExtension(c.ExePath),
                c.ExePath,
                c.AdapterName,
                c.AdapterKind,
                (long)(dUp / secs),
                (long)(dDown / secs),
                up,
                down));
        }

        list.Sort((a, b) => (b.UploadBytesPerSec + b.DownloadBytesPerSec).CompareTo(a.UploadBytesPerSec + a.DownloadBytesPerSec));
        return list;
    }

    private void RecordTraffic(string exePath, string adapterName, AdapterKind adapterKind, long bytes, bool upload)
    {
        if (string.IsNullOrEmpty(exePath))
        {
            return;
        }

        TrafficCounter counter = _traffic.GetOrAdd(exePath, p => new TrafficCounter(p, adapterName, adapterKind));
        counter.AdapterName = adapterName;
        counter.AdapterKind = adapterKind;
        if (upload)
        {
            Interlocked.Add(ref counter.TotalUp, bytes);
        }
        else
        {
            Interlocked.Add(ref counter.TotalDown, bytes);
        }
    }

    private void StartLocked()
    {
        if (_running)
        {
            return;
        }

        _processes.RefreshIfStale();

        const string protoFilter = "(tcp or (udp and udp.SrcPort != 67 and udp.DstPort != 67 and udp.SrcPort != 68 and udp.DstPort != 68))";
        _hSocket = WinDivertNative.WinDivertOpen("true", DivertLayer.Socket, 0, DivertOpenFlags.Sniff | DivertOpenFlags.RecvOnly);
        _hOut = WinDivertNative.WinDivertOpen($"outbound and !loopback and {protoFilter}", DivertLayer.Network, 0, DivertOpenFlags.None);
        _hIn = string.IsNullOrEmpty(_activeInboundFilter)
            ? -1
            : WinDivertNative.WinDivertOpen(_activeInboundFilter, DivertLayer.Network, 0, DivertOpenFlags.None);

        if (_hSocket == -1 || _hOut == -1 || (!string.IsNullOrEmpty(_activeInboundFilter) && _hIn == -1))
        {
            int err = Marshal.GetLastWin32Error();
            CloseHandles();
            throw new Win32Exception(err, $"Failed to open WinDivert handles (error {err}). Ensure the service runs as Administrator.");
        }

        _running = true;
        _socketThread = new Thread(SocketLoop) { IsBackground = true, Name = "LinkSteer.Socket" };
        _outThread = new Thread(OutboundLoop) { IsBackground = true, Name = "LinkSteer.Outbound", Priority = ThreadPriority.Highest };
        _socketThread.Start();
        _outThread.Start();

        if (_hIn != -1)
        {
            _inThread = new Thread(InboundLoop) { IsBackground = true, Name = "LinkSteer.Inbound", Priority = ThreadPriority.Highest };
            _inThread.Start();
        }

        _cleanupTimer = new Timer(_ => EvictStaleNatEntries(), null, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(60));
    }

    private void RestartInboundLocked()
    {
        if (_hIn != -1 && _hIn != 0)
        {
            WinDivertNative.WinDivertShutdown(_hIn, 3);
            WinDivertNative.WinDivertClose(_hIn);
            _hIn = -1;
        }

        _inThread?.Join(TimeSpan.FromSeconds(2));
        _inThread = null;

        if (!string.IsNullOrEmpty(_activeInboundFilter))
        {
            _hIn = WinDivertNative.WinDivertOpen(_activeInboundFilter, DivertLayer.Network, 0, DivertOpenFlags.None);
            if (_hIn != -1)
            {
                _inThread = new Thread(InboundLoop) { IsBackground = true, Name = "LinkSteer.Inbound", Priority = ThreadPriority.Highest };
                _inThread.Start();
            }
        }
    }

    private void EvictStaleNatEntries()
    {
        long cutoff = Environment.TickCount64 - 300_000; // 5 minutes idle TTL
        foreach (KeyValuePair<NatKey, NatEntry> kv in _nat)
        {
            if (Volatile.Read(ref kv.Value.LastSeenTicks) < cutoff)
            {
                _nat.TryRemove(kv.Key, out _);
            }
        }
        foreach (KeyValuePair<FlowKey, FlowAssignment> kv in _combineFlows)
        {
            if (Volatile.Read(ref kv.Value.LastSeenTicks) < cutoff)
            {
                _combineFlows.TryRemove(kv.Key, out _);
            }
        }
    }

    private void StopLocked()
    {
        if (!_running)
        {
            return;
        }

        _running = false;
        _activeInboundFilter = string.Empty;
        _cleanupTimer?.Dispose();
        _cleanupTimer = null;
        CloseHandles();

        _socketThread?.Join(TimeSpan.FromSeconds(2));
        _outThread?.Join(TimeSpan.FromSeconds(2));
        _inThread?.Join(TimeSpan.FromSeconds(2));
        _socketThread = null;
        _outThread = null;
        _inThread = null;

        _socketPorts.Clear();
        _ownerCache.Clear();
        _nat.Clear();
        _combineFlows.Clear();
        _traffic.Clear();
        _processes.Clear();
    }

    private void CloseHandles()
    {
        foreach (nint h in new[] { _hSocket, _hOut, _hIn })
        {
            if (h != -1 && h != 0)
            {
                WinDivertNative.WinDivertShutdown(h, 3);
                WinDivertNative.WinDivertClose(h);
            }
        }
        _hSocket = -1;
        _hOut = -1;
        _hIn = -1;
    }

    private void SocketLoop()
    {
        DivertAddress addr;
        while (_running)
        {
            if (!WinDivertNative.WinDivertRecv(_hSocket, null, 0, out _, &addr))
            {
                if (!_running)
                {
                    break;
                }
                continue;
            }

            var key = (addr.Protocol, addr.LocalPort);
            switch (addr.Event)
            {
                case DivertSocketEvent.Bind or DivertSocketEvent.Connect or DivertSocketEvent.Accept:
                    _socketPorts[key] = addr.ProcessId;
                    break;
                case DivertSocketEvent.Close:
                    _socketPorts.TryRemove(key, out _);
                    break;
            }
        }
    }

    private uint ResolvePortPid(byte proto, ushort localPort, bool isV6)
    {
        var key = (proto, localPort);
        if (_socketPorts.TryGetValue(key, out uint pid))
        {
            return pid;
        }

        long now = Environment.TickCount64;
        if (_ownerCache.TryGetValue(key, out PortOwnerCache cached) && cached.ExpiresTicks > now)
        {
            return cached.Pid;
        }

        pid = IpHlpNative.FindPortOwner(proto, localPort, isV6);
        _ownerCache[key] = new PortOwnerCache(pid, now + 2000);
        if (pid != 0)
        {
            _socketPorts[key] = pid;
        }
        return pid;
    }

    private ResolvedPidPolicy ResolveActionForPid(uint pid)
    {
        PolicySnapshot policy = _policy;
        if (!policy.HasActiveRules || pid == 0)
        {
            return ResolvedPidPolicy.PassThrough;
        }

        if (policy.PidActionCache.TryGetValue(pid, out ResolvedPidPolicy cached))
        {
            return cached;
        }

        if (!_processes.TryGetProcess(pid, out var procInfo))
        {
            return ResolvedPidPolicy.PassThrough;
        }

        AppRule? matched = RuleEvaluator.MatchProcess(procInfo.ExePath, pid, _processes.Snapshot, policy.RulesOnly);
        ResolvedPidPolicy resolved = ResolvedPidPolicy.PassThrough;
        if (matched is not null)
        {
            foreach (var (rule, action) in policy.EvaluatedRules)
            {
                if (rule.Id == matched.Id)
                {
                    resolved = new ResolvedPidPolicy(rule.Id, action);
                    break;
                }
            }
        }

        policy.PidActionCache[pid] = resolved;
        return resolved;
    }

    private CompiledRoute? SelectCombineRoute(byte proto, ushort sport, uint origDst, ushort dport, CompiledRoute[] routes)
    {
        if (routes.Length == 0)
        {
            return null;
        }

        long now = Environment.TickCount64;
        var flowKey = new FlowKey(proto, sport, origDst, dport);
        if (_combineFlows.TryGetValue(flowKey, out FlowAssignment? existing))
        {
            foreach (CompiledRoute r in routes)
            {
                if (r.InterfaceIndex == existing.InterfaceIndex)
                {
                    Volatile.Write(ref existing.LastSeenTicks, now);
                    return r;
                }
            }
        }

        CompiledRoute chosen = routes[(int)((ulong)Interlocked.Increment(ref _combineCounter) % (uint)routes.Length)];
        _combineFlows[flowKey] = new FlowAssignment(chosen.InterfaceIndex);
        return chosen;
    }

    private void OutboundLoop()
    {
        byte[] buf = new byte[65535];
        DivertAddress addr;
        fixed (byte* p = buf)
        {
            while (_running && _hIn != -1)
            {
                if (!WinDivertNative.WinDivertRecv(_hOut, p, (uint)buf.Length, out uint len, &addr))
                {
                    if (!_running)
                    {
                        break;
                    }
                    continue;
                }

                bool isV6 = (p[0] >> 4) == 6;
                int ihl = isV6 ? 40 : (p[0] & 0xF) * 4;
                byte proto = isV6 ? p[6] : p[9];
                if (proto is not (6 or 17) || len < (uint)(ihl + 4))
                {
                    WinDivertNative.WinDivertSend(_hOut, p, len, out _, &addr);
                    Interlocked.Increment(ref _passed);
                    continue;
                }

                ushort sport = (ushort)((p[ihl] << 8) | p[ihl + 1]);
                ushort dport = (ushort)((p[ihl + 2] << 8) | p[ihl + 3]);
                uint pid = ResolvePortPid(proto, sport, isV6);
                ResolvedPidPolicy resolved = ResolveActionForPid(pid);
                EvaluatedRuleAction action = resolved.Action;

                if (action.Kind == RuleActionKind.PassThrough)
                {
                    // Rescue system DNS (e.g. Dnscache svchost.exe) queries leaving an adapter whose internet dropped.
                    if (!isV6 && dport == 53 && len >= (uint)(ihl + 8))
                    {
                        PolicySnapshot curPolicy = _policy;
                        uint origSrc = *(uint*)(p + 12);
                        if (curPolicy.RescueDnsRoute is { } rescue && curPolicy.DeadAdapterIps.Contains(origSrc))
                        {
                            SteerIpv4Packet(p, len, &addr, proto, sport, dport, rescue, string.Empty);
                            continue;
                        }
                    }

                    if (_processes.TryGetProcess(pid, out var passProc))
                    {
                        RecordTraffic(passProc.ExePath, "Default", AdapterKind.Other, len, upload: true);
                    }
                    WinDivertNative.WinDivertSend(_hOut, p, len, out _, &addr);
                    Interlocked.Increment(ref _passed);
                    continue;
                }

                if (action.Kind == RuleActionKind.Block)
                {
                    Interlocked.Increment(ref _blocked);
                    continue;
                }

                if (isV6)
                {
                    // IPv6 leak prevention: reject IPv6 TCP SYN with an instant RST and UDP :53 with
                    // ICMPv6 Port Unreachable so apps fall back to IPv4 immediately without timeouts.
                    if (proto == 6 && len >= 60 && (p[53] & 0x12) == 0x02)
                    {
                        SendIpv6TcpRst(p, &addr);
                    }
                    else if (proto == 17 && dport == 53 && len >= 48)
                    {
                        SendIpv6IcmpDnsUnreachable(p, len, &addr);
                    }
                    Interlocked.Increment(ref _droppedV6);
                    continue;
                }

                PolicySnapshot policy = _policy;
                CompiledRoute? route;
                if (action.Kind == RuleActionKind.CombineAdapters)
                {
                    if (!policy.CombineRoutesByRuleId.TryGetValue(resolved.RuleId, out CompiledRoute[]? combineRoutes) ||
                        combineRoutes.Length == 0)
                    {
                        WinDivertNative.WinDivertSend(_hOut, p, len, out _, &addr);
                        Interlocked.Increment(ref _passed);
                        continue;
                    }

                    uint origDst = *(uint*)(p + 16);
                    route = SelectCombineRoute(proto, sport, origDst, dport, combineRoutes);
                    if (route is null)
                    {
                        WinDivertNative.WinDivertSend(_hOut, p, len, out _, &addr);
                        Interlocked.Increment(ref _passed);
                        continue;
                    }
                }
                else if (!policy.RoutesByIfIdx.TryGetValue(action.InterfaceIndex, out route))
                {
                    WinDivertNative.WinDivertSend(_hOut, p, len, out _, &addr);
                    Interlocked.Increment(ref _passed);
                    continue;
                }

                string exePath = _processes.TryGetProcess(pid, out var pInfo) ? pInfo.ExePath : string.Empty;
                SteerIpv4Packet(p, len, &addr, proto, sport, dport, route, exePath);
            }
        }
    }

    private void SteerIpv4Packet(
        byte* p,
        uint len,
        DivertAddress* addr,
        byte proto,
        ushort sport,
        ushort dport,
        CompiledRoute route,
        string exePath)
    {
        uint origSrc = *(uint*)(p + 12);
        uint origDst = *(uint*)(p + 16);
        bool isDns = dport == 53;
        uint wireDst = isDns && route.PrimaryDnsIp != 0 && !route.AdapterDnsIps.Contains(origDst)
            ? route.PrimaryDnsIp
            : origDst;

        RecordTraffic(exePath, route.AdapterName, route.AdapterKind, len, upload: true);

        if (origSrc == route.SourceIp && wireDst == origDst)
        {
            WinDivertNative.WinDivertSend(_hOut, p, len, out _, addr);
            Interlocked.Increment(ref _passed);
            return;
        }

        var natKey = new NatKey(proto, sport, wireDst, dport);
        if (_nat.TryGetValue(natKey, out NatEntry? existingNat) &&
            existingNat.OrigSrcIp == origSrc &&
            existingNat.OrigDstIp == origDst)
        {
            Volatile.Write(ref existingNat.LastSeenTicks, Environment.TickCount64);
        }
        else
        {
            _nat[natKey] = new NatEntry(origSrc, origDst, addr->IfIdx, addr->SubIfIdx, exePath, route.AdapterName, route.AdapterKind);
        }

        *(uint*)(p + 12) = route.SourceIp;
        *(uint*)(p + 16) = wireDst;
        addr->IfIdx = (uint)route.InterfaceIndex;
        addr->SubIfIdx = 0;
        WinDivertNative.WinDivertHelperCalcChecksums(p, len, addr, 0);
        WinDivertNative.WinDivertSend(_hOut, p, len, out _, addr);
        Interlocked.Increment(ref _routedOut);
        if (isDns)
        {
            Interlocked.Increment(ref _dnsSteered);
        }
    }

    private void InboundLoop()
    {
        byte[] buf = new byte[65535];
        DivertAddress addr;
        fixed (byte* p = buf)
        {
            while (_running && _hIn != -1)
            {
                if (!WinDivertNative.WinDivertRecv(_hIn, p, (uint)buf.Length, out uint len, &addr))
                {
                    if (!_running)
                    {
                        break;
                    }
                    continue;
                }

                int ihl = (p[0] & 0xF) * 4;
                byte proto = p[9];
                if (len < (uint)(ihl + 4))
                {
                    WinDivertNative.WinDivertSend(_hIn, p, len, out _, &addr);
                    continue;
                }

                uint dst = *(uint*)(p + 16);
                if (!_policy.TargetAdapterIps.Contains(dst))
                {
                    WinDivertNative.WinDivertSend(_hIn, p, len, out _, &addr);
                    continue;
                }

                uint src = *(uint*)(p + 12);
                ushort sport = (ushort)((p[ihl] << 8) | p[ihl + 1]);
                ushort dport = (ushort)((p[ihl + 2] << 8) | p[ihl + 3]);

                if (_nat.TryGetValue(new NatKey(proto, dport, src, sport), out NatEntry? entry))
                {
                    Volatile.Write(ref entry.LastSeenTicks, Environment.TickCount64);
                    *(uint*)(p + 12) = entry.OrigDstIp;
                    *(uint*)(p + 16) = entry.OrigSrcIp;
                    addr.IfIdx = entry.OrigIfIdx;
                    addr.SubIfIdx = entry.OrigSubIfIdx;
                    WinDivertNative.WinDivertHelperCalcChecksums(p, len, &addr, 0);
                    WinDivertNative.WinDivertSend(_hIn, p, len, out _, &addr);
                    RecordTraffic(entry.ExePath, entry.AdapterName, entry.AdapterKind, len, upload: false);
                    Interlocked.Increment(ref _routedIn);
                }
                else
                {
                    uint pid = ResolvePortPid(proto, dport, isV6: false);
                    EvaluatedRuleAction action = ResolveActionForPid(pid).Action;
                    if (action.Kind is RuleActionKind.RouteToAdapter or RuleActionKind.CombineAdapters &&
                        _processes.TryGetProcess(pid, out var pInfo))
                    {
                        (string adapterName, AdapterKind adapterKind) = _policy.RoutesByIfIdx.TryGetValue(action.InterfaceIndex, out CompiledRoute? route)
                            ? (route.AdapterName, route.AdapterKind)
                            : ($"if#{action.InterfaceIndex}", AdapterKind.Other);
                        RecordTraffic(pInfo.ExePath, adapterName, adapterKind, len, upload: false);
                    }
                    WinDivertNative.WinDivertSend(_hIn, p, len, out _, &addr);
                }
            }
        }
    }

    private void SendIpv6TcpRst(byte* p, DivertAddress* addr)
    {
        // Swap IPv6 src (8..23) and dst (24..39)
        for (int i = 0; i < 16; i++)
        {
            (p[8 + i], p[24 + i]) = (p[24 + i], p[8 + i]);
        }

        // Payload length = 20 (TCP header only, no options/data)
        p[4] = 0;
        p[5] = 20;
        p[6] = 6; // Next Header = TCP

        // Swap TCP sport (40..41) and dport (42..43)
        (p[40], p[42]) = (p[42], p[40]);
        (p[41], p[43]) = (p[43], p[41]);

        // Read client SeqNum (network order) at 44..47, set Ack = Seq + 1, Seq = 0
        uint seq = ((uint)p[44] << 24) | ((uint)p[45] << 16) | ((uint)p[46] << 8) | p[47];
        uint ack = seq + 1;
        p[44] = 0;
        p[45] = 0;
        p[46] = 0;
        p[47] = 0;
        p[48] = (byte)(ack >> 24);
        p[49] = (byte)(ack >> 16);
        p[50] = (byte)(ack >> 8);
        p[51] = (byte)ack;

        p[52] = 0x50; // Data offset = 5 (20 bytes)
        p[53] = 0x14; // RST + ACK
        p[54] = 0;
        p[55] = 0; // Window = 0
        p[56] = 0;
        p[57] = 0; // Checksum (recomputed below)
        p[58] = 0;
        p[59] = 0; // Urgent pointer

        // Flip Outbound bit (bit 17) to Inbound
        addr->Bits &= ~(1u << 17);
        WinDivertNative.WinDivertHelperCalcChecksums(p, 60, addr, 0);
        WinDivertNative.WinDivertSend(_hOut, p, 60, out _, addr);
    }

    private void SendIpv6IcmpDnsUnreachable(byte* p, uint origLen, DivertAddress* addr)
    {
        byte* pkt = stackalloc byte[160];
        uint invocLen = Math.Min(origLen, 88u);
        ushort payloadLen = (ushort)(8 + invocLen);

        // IPv6 header (40 bytes)
        pkt[0] = 0x60;
        pkt[1] = 0;
        pkt[2] = 0;
        pkt[3] = 0;
        pkt[4] = (byte)(payloadLen >> 8);
        pkt[5] = (byte)(payloadLen & 0xFF);
        pkt[6] = 58; // ICMPv6
        pkt[7] = 64; // Hop limit

        // Swap src (8..23) and dst (24..39)
        for (int i = 0; i < 16; i++)
        {
            pkt[8 + i] = p[24 + i];
            pkt[24 + i] = p[8 + i];
        }

        // ICMPv6 Destination Unreachable (Type 1), Port Unreachable (Code 4)
        pkt[40] = 1;
        pkt[41] = 4;
        pkt[42] = 0;
        pkt[43] = 0;
        pkt[44] = 0;
        pkt[45] = 0;
        pkt[46] = 0;
        pkt[47] = 0;

        for (uint i = 0; i < invocLen; i++)
        {
            pkt[48 + i] = p[i];
        }

        DivertAddress replyAddr = *addr;
        replyAddr.Bits &= ~(1u << 17);
        uint totalLen = 40u + payloadLen;
        WinDivertNative.WinDivertHelperCalcChecksums(pkt, totalLen, &replyAddr, 0);
        WinDivertNative.WinDivertSend(_hOut, pkt, totalLen, out _, &replyAddr);
    }

    public void Dispose()
    {
        lock (_lifecycleGate)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            StopLocked();
        }
    }
}
