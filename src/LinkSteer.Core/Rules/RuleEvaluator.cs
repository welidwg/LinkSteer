using System.Net;
using System.Net.Sockets;
using LinkSteer.Core.Adapters;

namespace LinkSteer.Core.Rules;

/// <summary>Evaluates routing rules against live adapters and process trees.</summary>
public static class RuleEvaluator
{
    /// <summary>Public IPv4 DNS fallback used when a target adapter reports no usable IPv4 DNS server.</summary>
    public const string FallbackDnsIPv4 = "1.1.1.1";

    /// <summary>Returns true when <paramref name="candidate"/> is a unicast, non-loopback, non-APIPA IPv4 DNS server.</summary>
    public static bool IsUsableDnsIPv4(string? candidate)
    {
        if (!IPAddress.TryParse(candidate, out IPAddress? ip) ||
            ip.AddressFamily != AddressFamily.InterNetwork ||
            IPAddress.IsLoopback(ip))
        {
            return false;
        }

        byte[] b = ip.GetAddressBytes();
        if (b[0] == 0 || b[0] >= 224)
        {
            return false;
        }

        if (b[0] == 169 && b[1] == 254)
        {
            return false;
        }

        return true;
    }

    /// <summary>Returns distinct, usable IPv4 DNS servers configured on <paramref name="adapter"/>.</summary>
    public static IReadOnlyList<string> GetUsableDnsIPv4s(NetworkAdapterInfo adapter)
    {
        ArgumentNullException.ThrowIfNull(adapter);
        var result = new List<string>();
        foreach (string dns in adapter.DnsServers)
        {
            if (IsUsableDnsIPv4(dns) && !result.Contains(dns, StringComparer.Ordinal))
            {
                result.Add(dns);
            }
        }
        return result;
    }

    /// <summary>Selects the primary usable IPv4 DNS server for <paramref name="adapter"/>, or <see cref="FallbackDnsIPv4"/>.</summary>
    public static string SelectAdapterDnsIPv4(NetworkAdapterInfo adapter)
    {
        ArgumentNullException.ThrowIfNull(adapter);
        IReadOnlyList<string> usable = GetUsableDnsIPv4s(adapter);
        return usable.Count > 0 ? usable[0] : FallbackDnsIPv4;
    }
    /// <summary>Evaluates a single rule against the current adapter snapshot.</summary>
    public static EvaluatedRuleAction Evaluate(
        AppRule? rule,
        IReadOnlyList<NetworkAdapterInfo> adapters,
        bool globalEnabled)
    {
        ArgumentNullException.ThrowIfNull(adapters);

        if (!globalEnabled || rule is null || !rule.Enabled)
        {
            return EvaluatedRuleAction.PassThrough;
        }

        NetworkAdapterInfo? resolved = AdapterMatcher.Resolve(rule.TargetAdapter, adapters);
        if (resolved is not null && resolved.IsRoutable)
        {
            IReadOnlyList<string> usableDns = GetUsableDnsIPv4s(resolved);
            string primaryDns = usableDns.Count > 0 ? usableDns[0] : FallbackDnsIPv4;
            return new EvaluatedRuleAction(
                RuleActionKind.RouteToAdapter,
                resolved.InterfaceIndex,
                resolved.IPv4Addresses[0],
                primaryDns,
                usableDns);
        }

        return rule.Fallback == FallbackBehavior.BlockApp
            ? EvaluatedRuleAction.Block
            : EvaluatedRuleAction.PassThrough;
    }

    /// <summary>
    /// Finds the matching rule for a process, checking exact exe path, exe file name (if rule has no directory),
    /// and optionally ancestor processes when <see cref="AppRule.IncludeChildProcesses"/> is enabled.
    /// </summary>
    public static AppRule? MatchProcess(
        string exePath,
        uint pid,
        IReadOnlyDictionary<uint, (string ExePath, uint ParentPid)> processTable,
        IReadOnlyList<AppRule> rules)
    {
        ArgumentNullException.ThrowIfNull(exePath);
        ArgumentNullException.ThrowIfNull(processTable);
        ArgumentNullException.ThrowIfNull(rules);

        AppRule? direct = FindDirectMatch(exePath, rules);
        if (direct is not null)
        {
            return direct;
        }

        // Walk parent chain (bounded to prevent cycles from PID reuse).
        uint currentPid = pid;
        for (int depth = 0; depth < 16; depth++)
        {
            if (!processTable.TryGetValue(currentPid, out var info) || info.ParentPid == 0 || info.ParentPid == currentPid)
            {
                break;
            }

            currentPid = info.ParentPid;
            if (!processTable.TryGetValue(currentPid, out var parentInfo))
            {
                break;
            }

            AppRule? parentMatch = FindDirectMatch(parentInfo.ExePath, rules);
            if (parentMatch is not null && parentMatch.IncludeChildProcesses)
            {
                return parentMatch;
            }
        }

        return null;
    }

    private static AppRule? FindDirectMatch(string exePath, IReadOnlyList<AppRule> rules)
    {
        if (string.IsNullOrWhiteSpace(exePath))
        {
            return null;
        }

        string fileName = Path.GetFileName(exePath);
        foreach (AppRule rule in rules)
        {
            if (!rule.Enabled)
            {
                continue;
            }

            bool hasDir = rule.ExePath.Contains(Path.DirectorySeparatorChar) ||
                          rule.ExePath.Contains(Path.AltDirectorySeparatorChar);

            if (hasDir)
            {
                if (string.Equals(rule.ExePath, exePath, StringComparison.OrdinalIgnoreCase))
                {
                    return rule;
                }
            }
            else if (string.Equals(rule.ExePath, fileName, StringComparison.OrdinalIgnoreCase))
            {
                return rule;
            }
        }

        return null;
    }
}
