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
    private sealed class NatEntry(uint origSrcIp, uint origIfIdx, uint origSubIfIdx, string exePath, string adapterName, AdapterKind adapterKind)
    {
        public uint OrigSrcIp { get; } = origSrcIp;
        public uint OrigIfIdx { get; } = origIfIdx;
        public uint OrigSubIfIdx { get; } = origSubIfIdx;
        public string ExePath { get; } = exePath;
        public string AdapterName { get; } = adapterName;
        public AdapterKind AdapterKind { get; } = adapterKind;
        public long LastSeenTicks = Environment.TickCount64;
    }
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
        public static readonly PolicySnapshot Empty = new([], [], [], [], false);

        public IReadOnlyList<(AppRule Rule, EvaluatedRuleAction Action)> EvaluatedRules { get; }
        public AppRule[] RulesOnly { get; }
        public HashSet<uint> TargetAdapterIps { get; }
        public Dictionary<int, (string Name, AdapterKind Kind)> AdapterMetaByIfIdx { get; }
        public ConcurrentDictionary<uint, EvaluatedRuleAction> PidActionCache { get; } = new();
        public bool HasActiveRules { get; }

        public PolicySnapshot(
            IReadOnlyList<(AppRule Rule, EvaluatedRuleAction Action)> evaluatedRules,
            AppRule[] rulesOnly,
            HashSet<uint> targetAdapterIps,
            Dictionary<int, (string Name, AdapterKind Kind)> adapterMetaByIfIdx,
            bool hasActiveRules)
        {
            EvaluatedRules = evaluatedRules;
            RulesOnly = rulesOnly;
            TargetAdapterIps = targetAdapterIps;
            AdapterMetaByIfIdx = adapterMetaByIfIdx;
            HasActiveRules = hasActiveRules;
        }
    }

    private readonly Lock _lifecycleGate = new();
    private readonly ProcessTracker _processes = new();
    private readonly ConcurrentDictionary<(byte Proto, ushort LocalPort), uint> _socketPorts = new();
    private readonly ConcurrentDictionary<(byte Proto, ushort LocalPort), PortOwnerCache> _ownerCache = new();
    private readonly ConcurrentDictionary<NatKey, NatEntry> _nat = new();
    private readonly ConcurrentDictionary<string, TrafficCounter> _traffic = new(StringComparer.OrdinalIgnoreCase);
    private long _lastTrafficSampleTicks = Environment.TickCount64;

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

    public bool IsRunning => _running;

    /// <summary>Updates the active routing policy and starts/stops the WinDivert loops as needed.</summary>
    public void ApplyPolicy(
        IReadOnlyList<AppRule> rules,
        IReadOnlyList<NetworkAdapterInfo> adapters,
        bool globalEnabled)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(adapters);

        var evaluated = new List<(AppRule Rule, EvaluatedRuleAction Action)>();
        var targetIps = new HashSet<uint>();
        var adapterMeta = new Dictionary<int, (string Name, AdapterKind Kind)>();
        foreach (NetworkAdapterInfo a in adapters)
        {
            if (a.InterfaceIndex > 0)
            {
                adapterMeta[a.InterfaceIndex] = (a.Name, a.Kind);
            }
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
                if (action.Kind == RuleActionKind.RouteToAdapter &&
                    IPAddress.TryParse(action.SourceIPv4, out IPAddress? ip))
                {
                    targetIps.Add(BitConverter.ToUInt32(ip.GetAddressBytes()));
                }
            }
        }

        var rulesOnly = new AppRule[evaluated.Count];
        for (int i = 0; i < evaluated.Count; i++)
        {
            rulesOnly[i] = evaluated[i].Rule;
        }

        _policy = new PolicySnapshot(evaluated, rulesOnly, targetIps, adapterMeta, anyActive);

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

    public EngineStatsDto GetStats() => new(
        Interlocked.Read(ref _routedOut),
        Interlocked.Read(ref _routedIn),
        Interlocked.Read(ref _blocked),
        Interlocked.Read(ref _droppedV6),
        Interlocked.Read(ref _passed),
        _nat.Count);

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

    private EvaluatedRuleAction ResolveActionForPid(uint pid)
    {
        PolicySnapshot policy = _policy;
        if (!policy.HasActiveRules || pid == 0)
        {
            return EvaluatedRuleAction.PassThrough;
        }

        if (policy.PidActionCache.TryGetValue(pid, out EvaluatedRuleAction? cached))
        {
            return cached;
        }

        if (!_processes.TryGetProcess(pid, out var procInfo))
        {
            return EvaluatedRuleAction.PassThrough;
        }

        AppRule? matched = RuleEvaluator.MatchProcess(procInfo.ExePath, pid, _processes.Snapshot, policy.RulesOnly);
        EvaluatedRuleAction resolved = EvaluatedRuleAction.PassThrough;
        if (matched is not null)
        {
            foreach (var (rule, action) in policy.EvaluatedRules)
            {
                if (rule.Id == matched.Id)
                {
                    resolved = action;
                    break;
                }
            }
        }

        policy.PidActionCache[pid] = resolved;
        return resolved;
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
                uint pid = ResolvePortPid(proto, sport, isV6);
                EvaluatedRuleAction action = ResolveActionForPid(pid);

                if (action.Kind == RuleActionKind.PassThrough)
                {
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
                    // IPv6 leak prevention: reject IPv6 TCP SYN with an instant RST so browsers
                    // fall back to IPv4 immediately instead of hanging on Happy Eyeballs timeouts.
                    if (proto == 6 && len >= 60 && (p[53] & 0x12) == 0x02)
                    {
                        SendIpv6TcpRst(p, &addr);
                    }
                    Interlocked.Increment(ref _droppedV6);
                    continue;
                }

                if (!IPAddress.TryParse(action.SourceIPv4, out IPAddress? targetIpObj))
                {
                    WinDivertNative.WinDivertSend(_hOut, p, len, out _, &addr);
                    Interlocked.Increment(ref _passed);
                    continue;
                }

                uint targetIp = BitConverter.ToUInt32(targetIpObj.GetAddressBytes());
                uint src = *(uint*)(p + 12);
                string exePath = _processes.TryGetProcess(pid, out var pInfo) ? pInfo.ExePath : string.Empty;
                (string adapterName, AdapterKind adapterKind) = _policy.AdapterMetaByIfIdx.TryGetValue(action.InterfaceIndex, out var meta)
                    ? meta
                    : ($"if#{action.InterfaceIndex}", AdapterKind.Other);
                RecordTraffic(exePath, adapterName, adapterKind, len, upload: true);

                if (src == targetIp)
                {
                    WinDivertNative.WinDivertSend(_hOut, p, len, out _, &addr);
                    Interlocked.Increment(ref _passed);
                    continue;
                }

                uint dst = *(uint*)(p + 16);
                ushort dport = (ushort)((p[ihl + 2] << 8) | p[ihl + 3]);
                var natKey = new NatKey(proto, sport, dst, dport);
                if (_nat.TryGetValue(natKey, out NatEntry? existingNat))
                {
                    Volatile.Write(ref existingNat.LastSeenTicks, Environment.TickCount64);
                }
                else
                {
                    _nat[natKey] = new NatEntry(src, addr.IfIdx, addr.SubIfIdx, exePath, adapterName, adapterKind);
                }

                *(uint*)(p + 12) = targetIp;
                addr.IfIdx = (uint)action.InterfaceIndex;
                addr.SubIfIdx = 0;
                WinDivertNative.WinDivertHelperCalcChecksums(p, len, &addr, 0);
                WinDivertNative.WinDivertSend(_hOut, p, len, out _, &addr);
                Interlocked.Increment(ref _routedOut);
            }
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
                    EvaluatedRuleAction action = ResolveActionForPid(pid);
                    if (action.Kind == RuleActionKind.RouteToAdapter &&
                        _processes.TryGetProcess(pid, out var pInfo))
                    {
                        (string adapterName, AdapterKind adapterKind) = _policy.AdapterMetaByIfIdx.TryGetValue(action.InterfaceIndex, out var meta)
                            ? meta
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
