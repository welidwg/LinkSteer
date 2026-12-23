using LinkSteer.Core.Adapters;

namespace LinkSteer.Core.Rules;

/// <summary>Behavior when a rule's assigned adapter is disconnected or has no route.</summary>
public enum FallbackBehavior
{
    UseDefaultRoute = 0,
    BlockApp = 1
}

/// <summary>Action determined for a process at runtime.</summary>
public enum RuleActionKind
{
    PassThrough = 0,
    RouteToAdapter = 1,
    Block = 2
}

/// <summary>Per-application routing rule.</summary>
public sealed record AppRule(
    Guid Id,
    string ExePath,
    AdapterRef TargetAdapter,
    bool IncludeChildProcesses = false,
    FallbackBehavior Fallback = FallbackBehavior.UseDefaultRoute,
    bool Enabled = true);

/// <summary>Evaluated routing decision for a rule given current adapters.</summary>
public sealed record EvaluatedRuleAction(
    RuleActionKind Kind,
    int InterfaceIndex,
    string? SourceIPv4,
    string? TargetDnsIPv4 = null,
    IReadOnlyList<string>? AdapterDnsIPv4s = null)
{
    public static readonly EvaluatedRuleAction PassThrough = new(RuleActionKind.PassThrough, 0, null);
    public static readonly EvaluatedRuleAction Block = new(RuleActionKind.Block, 0, null);
}
