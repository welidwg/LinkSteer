namespace LinkSteer.Core.Adapters;

/// <summary>Delta between two adapter snapshots.</summary>
public sealed record AdapterSnapshotDiff(
    IReadOnlyList<NetworkAdapterInfo> Added,
    IReadOnlyList<NetworkAdapterInfo> Removed,
    IReadOnlyList<NetworkAdapterInfo> Updated)
{
    public bool HasChanges => Added.Count > 0 || Removed.Count > 0 || Updated.Count > 0;
}

/// <summary>Resolves persisted adapter references and diffs adapter snapshots.</summary>
public static class AdapterMatcher
{
    /// <summary>
    /// Matches a persisted <see cref="AdapterRef"/> against live adapters.
    /// Priority: InterfaceGuid -> unique MacAddress -> unique Description. Never matches by display name.
    /// </summary>
    public static NetworkAdapterInfo? Resolve(AdapterRef target, IReadOnlyList<NetworkAdapterInfo> candidates)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(candidates);

        if (!string.IsNullOrWhiteSpace(target.InterfaceGuid))
        {
            var byGuid = candidates.FirstOrDefault(a =>
                string.Equals(a.InterfaceGuid, target.InterfaceGuid, StringComparison.OrdinalIgnoreCase));
            if (byGuid is not null)
            {
                return byGuid;
            }
        }

        if (!string.IsNullOrWhiteSpace(target.MacAddress))
        {
            var macMatches = candidates.Where(a =>
                !string.IsNullOrWhiteSpace(a.MacAddress) &&
                string.Equals(a.MacAddress, target.MacAddress, StringComparison.OrdinalIgnoreCase)).ToList();
            if (macMatches.Count == 1)
            {
                return macMatches[0];
            }
        }

        if (!string.IsNullOrWhiteSpace(target.Description))
        {
            var descMatches = candidates.Where(a =>
                a.Kind != AdapterKind.Loopback &&
                !string.IsNullOrWhiteSpace(a.Description) &&
                string.Equals(a.Description, target.Description, StringComparison.OrdinalIgnoreCase)).ToList();
            if (descMatches.Count == 1)
            {
                return descMatches[0];
            }
        }

        return null;
    }

    /// <summary>Computes added, removed, and updated adapters between two snapshots keyed by InterfaceGuid.</summary>
    public static AdapterSnapshotDiff Diff(
        IReadOnlyList<NetworkAdapterInfo> previous,
        IReadOnlyList<NetworkAdapterInfo> current)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(current);

        var prevByGuid = previous.ToDictionary(a => a.InterfaceGuid, StringComparer.OrdinalIgnoreCase);
        var currByGuid = current.ToDictionary(a => a.InterfaceGuid, StringComparer.OrdinalIgnoreCase);

        var added = new List<NetworkAdapterInfo>();
        var updated = new List<NetworkAdapterInfo>();
        var removed = new List<NetworkAdapterInfo>();

        foreach (var curr in current)
        {
            if (!prevByGuid.TryGetValue(curr.InterfaceGuid, out var prev))
            {
                added.Add(curr);
            }
            else if (!AreEquivalent(prev, curr))
            {
                updated.Add(curr);
            }
        }

        foreach (var prev in previous)
        {
            if (!currByGuid.ContainsKey(prev.InterfaceGuid))
            {
                removed.Add(prev);
            }
        }

        return new AdapterSnapshotDiff(added, removed, updated);
    }

    private static bool AreEquivalent(NetworkAdapterInfo a, NetworkAdapterInfo b) =>
        a.Status == b.Status &&
        a.Kind == b.Kind &&
        a.InterfaceIndex == b.InterfaceIndex &&
        a.LinkSpeedBps == b.LinkSpeedBps &&
        string.Equals(a.Name, b.Name, StringComparison.Ordinal) &&
        string.Equals(a.MacAddress, b.MacAddress, StringComparison.OrdinalIgnoreCase) &&
        a.IPv4Addresses.SequenceEqual(b.IPv4Addresses, StringComparer.Ordinal) &&
        a.IPv6Addresses.SequenceEqual(b.IPv6Addresses, StringComparer.Ordinal) &&
        a.IPv4Gateways.SequenceEqual(b.IPv4Gateways, StringComparer.Ordinal);
}
