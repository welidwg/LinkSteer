using LinkSteer.Core.Adapters;

namespace LinkSteer.Core.Rules;

/// <summary>Evaluates routing rules against live adapters and process trees.</summary>
public static class RuleEvaluator
{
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
            return new EvaluatedRuleAction(
                RuleActionKind.RouteToAdapter,
                resolved.InterfaceIndex,
                resolved.IPv4Addresses[0]);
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
