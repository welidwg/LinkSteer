using System.Net.NetworkInformation;
using LinkSteer.Core.Adapters;

namespace LinkSteer.Service.Adapters;

/// <summary>Event arguments raised when the live set of network adapters or their IP state changes.</summary>
public sealed class AdaptersChangedEventArgs(
    IReadOnlyList<NetworkAdapterInfo> current,
    AdapterSnapshotDiff diff) : EventArgs
{
    public IReadOnlyList<NetworkAdapterInfo> Current { get; } = current;
    public AdapterSnapshotDiff Diff { get; } = diff;
}

/// <summary>Watches Windows network change notifications and emits debounced adapter snapshots.</summary>
public sealed class AdapterMonitor : IDisposable
{
    private readonly Lock _gate = new();
    private readonly Timer _debounceTimer;
    private readonly bool _includeLoopback;
    private IReadOnlyList<NetworkAdapterInfo> _current;
    private bool _disposed;

    public event EventHandler<AdaptersChangedEventArgs>? AdaptersChanged;

    public AdapterMonitor(bool includeLoopback = false)
    {
        _includeLoopback = includeLoopback;
        _current = NetworkAdapterReader.GetSnapshot(_includeLoopback);
        _debounceTimer = new Timer(_ => Refresh(), null, Timeout.Infinite, Timeout.Infinite);

        NetworkChange.NetworkAddressChanged += OnNetworkEvent;
        NetworkChange.NetworkAvailabilityChanged += OnNetworkEvent;
    }

    public IReadOnlyList<NetworkAdapterInfo> Current
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    private void OnNetworkEvent(object? sender, EventArgs e)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
            _debounceTimer.Change(200, Timeout.Infinite);
        }
    }

    private void Refresh()
    {
        IReadOnlyList<NetworkAdapterInfo> next = NetworkAdapterReader.GetSnapshot(_includeLoopback);
        AdapterSnapshotDiff diff;

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            diff = AdapterMatcher.Diff(_current, next);
            if (!diff.HasChanges)
            {
                return;
            }

            _current = next;
        }

        AdaptersChanged?.Invoke(this, new AdaptersChangedEventArgs(next, diff));
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
        }

        NetworkChange.NetworkAddressChanged -= OnNetworkEvent;
        NetworkChange.NetworkAvailabilityChanged -= OnNetworkEvent;
        _debounceTimer.Dispose();
    }
}
