using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using LinkSteer.Core.Adapters;
using LinkSteer.Core.Ipc;
using LinkSteer.Core.Rules;
using LinkSteer.Core.Storage;
using LinkSteer.Engine;
using LinkSteer.Service.Adapters;
using LinkSteer.Service.Ipc;

namespace LinkSteer.Service;

/// <summary>Coordinates adapter monitoring, WinDivert routing engine, and named-pipe IPC.</summary>
public sealed partial class LinkSteerWorker : BackgroundService
{
    private readonly ILogger<LinkSteerWorker> _logger;
    private readonly Lock _stateGate = new();
    private readonly AdapterMonitor _adapters = new();
    private readonly RoutingEngine _engine = new();
    private readonly ConfigStore _store = new();
    private readonly ConcurrentDictionary<string, (long LastNicBytes, long LastTicks, long Rate, long AccumulatedBytes)> _adapterRates = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, int> _adapterLatencies = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, int> _probeFailures = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, AdapterDataCap> _dataCaps = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, bool> _capExceeded = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<AppRule> _rules = [];
    private bool _globalEnabled = true;

    public LinkSteerWorker(ILogger<LinkSteerWorker> logger)
    {
        _logger = logger;
        LinkSteerConfig loaded = _store.Load();
        _rules = loaded.Rules;
        _globalEnabled = loaded.GlobalEnabled;
        _adapters.AdaptersChanged += (_, _) => ReapplyPolicy();
    }

    public void SetInitialRules(IReadOnlyList<AppRule> rules)
    {
        lock (_stateGate)
        {
            _rules = rules;
        }
        ReapplyPolicy();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        ReapplyPolicy();
        var ipc = new PipeIpcServer(HandleIpc);
        LogServiceStarted(_logger, PipeIpcServer.PipeName);

        try
        {
            using var latencyCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            Task latencyTask = PollAdapterLatenciesAsync(latencyCts.Token);
            await ipc.RunAsync(stoppingToken).ConfigureAwait(false);
            await latencyCts.CancelAsync().ConfigureAwait(false);
            await latencyTask.ConfigureAwait(false);
        }
        finally
        {
            _engine.PanicReset();
            LogServiceStopped(_logger);
        }
    }

    private IpcResponse HandleIpc(IpcRequest req)
    {
        switch (req.Command)
        {
            case IpcCommand.GetStatus:
                return new IpcResponse(true, Status: GetStatus());

            case IpcCommand.GetAdapters:
                return new IpcResponse(true, Adapters: _adapters.Current, AdapterTelemetry: SampleAdapterTelemetry());

            case IpcCommand.GetRules:
                lock (_stateGate)
                {
                    return new IpcResponse(true, Status: GetStatus(), Rules: _rules);
                }

            case IpcCommand.GetTraffic:
                return new IpcResponse(true, Traffic: _engine.SampleTraffic());

            case IpcCommand.SetDataCaps:
                _dataCaps.Clear();
                foreach (AdapterDataCap cap in req.DataCaps!)
                {
                    _dataCaps[cap.InterfaceGuid] = cap;
                }
                _capExceeded.Clear();
                _ = SampleAdapterTelemetry();
                ReapplyPolicy();
                return new IpcResponse(true, Status: GetStatus());

            case IpcCommand.SetRules:
                lock (_stateGate)
                {
                    _rules = req.Rules!;
                    SaveConfigLocked();
                }
                ReapplyPolicy();
                return new IpcResponse(true, Status: GetStatus());

            case IpcCommand.SetGlobalEnabled:
                lock (_stateGate)
                {
                    _globalEnabled = req.GlobalEnabled!.Value;
                    SaveConfigLocked();
                }
                ReapplyPolicy();
                return new IpcResponse(true, Status: GetStatus());

            case IpcCommand.PanicReset:
                lock (_stateGate)
                {
                    _globalEnabled = false;
                    SaveConfigLocked();
                }
                _engine.PanicReset();
                return new IpcResponse(true, Status: GetStatus());

            default:
                return new IpcResponse(false, "Unsupported command.");
        }
    }

    private void SaveConfigLocked()
    {
        try
        {
            _store.Save(new LinkSteerConfig(_globalEnabled, _rules));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogPolicyApplyFailed(_logger, ex);
        }
    }

    private List<AdapterTelemetryDto> SampleAdapterTelemetry()
    {
        var list = new List<AdapterTelemetryDto>();
        long now = Environment.TickCount64;
        Dictionary<string, long> totals = new(StringComparer.OrdinalIgnoreCase);

        foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up)
            {
                continue;
            }
            try
            {
                IPInterfaceStatistics stats = nic.GetIPStatistics();
                totals[nic.Id] = stats.BytesReceived + stats.BytesSent;
            }
            catch (NetworkInformationException)
            {
                // Ignore transient adapters.
            }
        }

        foreach (NetworkAdapterInfo a in _adapters.Current)
        {
            long rate = 0;
            long acc = 0;
            if (totals.TryGetValue(a.InterfaceGuid, out long total))
            {
                if (_adapterRates.TryGetValue(a.InterfaceGuid, out var prev))
                {
                    double secs = Math.Max((now - prev.LastTicks) / 1000.0, 0.25);
                    long delta = Math.Max(0, total - prev.LastNicBytes);
                    rate = (long)(delta / secs);
                    acc = prev.AccumulatedBytes + delta;
                }
                _adapterRates[a.InterfaceGuid] = (total, now, rate, acc);
            }

            int rtt = _adapterLatencies.TryGetValue(a.InterfaceGuid, out int ms) ? ms : -1;
            bool hasNet = !(_probeFailures.TryGetValue(a.InterfaceGuid, out int fails) && fails >= 2);
            bool capHit = false;
            if (_dataCaps.TryGetValue(a.InterfaceGuid, out AdapterDataCap? cap) && cap.LimitGb > 0)
            {
                long used = Math.Max(0, acc - cap.BaselineBytes);
                capHit = used >= (long)(cap.LimitGb * 1_073_741_824.0);
            }
            bool prevHit = _capExceeded.TryGetValue(a.InterfaceGuid, out bool wasHit) && wasHit;
            _capExceeded[a.InterfaceGuid] = capHit;
            if (capHit != prevHit)
            {
                ReapplyPolicy();
            }

            list.Add(new AdapterTelemetryDto(a.InterfaceGuid, rate, rtt, acc, hasNet, capHit));
        }

        return list;
    }

    private async Task PollAdapterLatenciesAsync(CancellationToken ct)
    {
        var target = new IPEndPoint(IPAddress.Parse("1.1.1.1"), 80);
        while (!ct.IsCancellationRequested)
        {
            bool healthFlipped = false;
            foreach (NetworkAdapterInfo a in _adapters.Current)
            {
                if (!a.IsRoutable || ct.IsCancellationRequested)
                {
                    _adapterLatencies.TryRemove(a.InterfaceGuid, out _);
                    _probeFailures.TryRemove(a.InterfaceGuid, out _);
                    continue;
                }

                if (IPAddress.TryParse(a.IPv4Addresses[0], out IPAddress? localIp))
                {
                    int ms = await MeasureConnectMsAsync(localIp, target, ct).ConfigureAwait(false);
                    if (ms >= 0)
                    {
                        _adapterLatencies[a.InterfaceGuid] = ms;
                        int prevFails = _probeFailures.AddOrUpdate(a.InterfaceGuid, 0, (_, _) => 0);
                        if (prevFails >= 2)
                        {
                            healthFlipped = true;
                        }
                    }
                    else
                    {
                        _adapterLatencies.TryRemove(a.InterfaceGuid, out _);
                        int fails = _probeFailures.AddOrUpdate(a.InterfaceGuid, 1, (_, c) => c + 1);
                        if (fails == 2)
                        {
                            healthFlipped = true;
                        }
                    }
                }
            }

            if (healthFlipped)
            {
                ReapplyPolicy();
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private static async Task<int> MeasureConnectMsAsync(IPAddress localIp, IPEndPoint target, CancellationToken ct)
    {
        try
        {
            using var sock = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            sock.Bind(new IPEndPoint(localIp, 0));
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(2000);
            var sw = Stopwatch.StartNew();
            await sock.ConnectAsync(target, timeout.Token).ConfigureAwait(false);
            return (int)sw.ElapsedMilliseconds;
        }
        catch
        {
            return -1;
        }
    }

    private ServiceStatusDto GetStatus()
    {
        bool enabled;
        int count;
        lock (_stateGate)
        {
            enabled = _globalEnabled;
            count = _rules.Count(r => r.Enabled);
        }
        return new ServiceStatusDto(enabled, _engine.IsRunning, count, _engine.GetStats());
    }

    private void ReapplyPolicy()
    {
        IReadOnlyList<AppRule> rules;
        bool enabled;
        lock (_stateGate)
        {
            rules = _rules;
            enabled = _globalEnabled;
        }

        try
        {
            // Treat adapters with failed internet health check or exceeded data cap as non-routable so RuleEvaluator triggers fallback.
            var deadAdapterIps = new List<string>();
            IReadOnlyList<NetworkAdapterInfo> effective = _adapters.Current
                .Select(a =>
                {
                    bool noNet = _probeFailures.TryGetValue(a.InterfaceGuid, out int fails) && fails >= 2;
                    bool capHit = _capExceeded.TryGetValue(a.InterfaceGuid, out bool hit) && hit;
                    if (noNet && a.IsRoutable)
                    {
                        deadAdapterIps.AddRange(a.IPv4Addresses);
                    }
                    return (noNet || capHit) && a.Status == AdapterStatus.Up
                        ? a with { Status = AdapterStatus.Other }
                        : a;
                })
                .ToList();

            _engine.ApplyPolicy(rules, effective, enabled, deadAdapterIps);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogPolicyApplyFailed(_logger, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "LinkSteer service started (pipe: {Pipe}).")]
    private static partial void LogServiceStarted(ILogger logger, string pipe);

    [LoggerMessage(Level = LogLevel.Information, Message = "LinkSteer service stopped; routing reset.")]
    private static partial void LogServiceStopped(ILogger logger);

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to apply routing policy.")]
    private static partial void LogPolicyApplyFailed(ILogger logger, Exception ex);

    public override void Dispose()
    {
        _adapters.Dispose();
        _engine.Dispose();
        base.Dispose();
    }
}
