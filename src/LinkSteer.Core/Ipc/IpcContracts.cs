using LinkSteer.Core.Adapters;
using LinkSteer.Core.Rules;
using LinkSteer.Core.Storage;

namespace LinkSteer.Core.Ipc;

/// <summary>Supported commands from LinkSteer.App to LinkSteer.Service.</summary>
public enum IpcCommand
{
    GetStatus = 1,
    GetAdapters = 2,
    SetRules = 3,
    SetGlobalEnabled = 4,
    PanicReset = 5,
    GetRules = 6,
    GetTraffic = 7,
    SetDataCaps = 8
}

/// <summary>Request envelope sent over the named pipe.</summary>
public sealed record IpcRequest(
    IpcCommand Command,
    bool? GlobalEnabled = null,
    IReadOnlyList<AppRule>? Rules = null,
    IReadOnlyList<AdapterDataCap>? DataCaps = null);

/// <summary>Runtime counters exposed by the service (no IPs or payloads).</summary>
public sealed record EngineStatsDto(
    long RoutedOutPackets,
    long RoutedInPackets,
    long BlockedPackets,
    long DroppedV6Packets,
    long PassedPackets,
    int ActiveNatEntries,
    long DnsSteeredPackets = 0);

/// <summary>Service status payload.</summary>
public sealed record ServiceStatusDto(
    bool GlobalEnabled,
    bool EngineRunning,
    int ActiveRuleCount,
    EngineStatsDto Stats);

/// <summary>Live per-application upload/download traffic snapshot.</summary>
public sealed record AppTrafficDto(
    string AppName,
    string ExePath,
    string AdapterName,
    AdapterKind AdapterKind,
    long UploadBytesPerSec,
    long DownloadBytesPerSec,
    long TotalUploadBytes,
    long TotalDownloadBytes);

/// <summary>Live per-adapter throughput, total bytes, health, and latency sample.</summary>
public sealed record AdapterTelemetryDto(
    string InterfaceGuid,
    long BytesPerSec,
    int LatencyMs,
    long TotalBytes = 0,
    bool HasInternet = true,
    bool CapExceeded = false);

/// <summary>Response envelope returned over the named pipe.</summary>
public sealed record IpcResponse(
    bool Ok,
    string? Error = null,
    ServiceStatusDto? Status = null,
    IReadOnlyList<NetworkAdapterInfo>? Adapters = null,
    IReadOnlyList<AppRule>? Rules = null,
    IReadOnlyList<AppTrafficDto>? Traffic = null,
    IReadOnlyList<AdapterTelemetryDto>? AdapterTelemetry = null);
