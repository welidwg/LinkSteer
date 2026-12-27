using LinkSteer.Core.Rules;
using LinkSteer.Core.Storage;

namespace LinkSteer.Core.Ipc;

/// <summary>Validates every IPC message before the privileged service acts on it.</summary>
public static class IpcValidator
{
    public const int MaxMessageBytes = 65_536;
    public const int MaxRulesPerRequest = 256;
    private static readonly char[] InvalidPathChars = Path.GetInvalidPathChars();

    /// <summary>Validates an incoming <see cref="IpcRequest"/> and returns an error message if invalid.</summary>
    public static bool TryValidate(IpcRequest? request, out string error)
    {
        if (request is null)
        {
            error = "Request is null.";
            return false;
        }

        if (!Enum.IsDefined(request.Command))
        {
            error = "Unknown IPC command.";
            return false;
        }

        switch (request.Command)
        {
            case IpcCommand.SetGlobalEnabled:
                if (request.GlobalEnabled is null)
                {
                    error = "GlobalEnabled flag is required.";
                    return false;
                }
                break;

            case IpcCommand.SetRules:
                if (request.Rules is null)
                {
                    error = "Rules list is required.";
                    return false;
                }
                if (request.Rules.Count > MaxRulesPerRequest)
                {
                    error = $"Too many rules (max {MaxRulesPerRequest}).";
                    return false;
                }
                foreach (AppRule rule in request.Rules)
                {
                    if (!TryValidateRule(rule, out error))
                    {
                        return false;
                    }
                }
                break;

            case IpcCommand.SetDataCaps:
                if (request.DataCaps is null || request.DataCaps.Count > 64)
                {
                    error = "Invalid DataCaps list.";
                    return false;
                }
                foreach (AdapterDataCap cap in request.DataCaps)
                {
                    if (cap is null || string.IsNullOrWhiteSpace(cap.InterfaceGuid) || cap.LimitGb < 0 || cap.LimitGb > 10_000)
                    {
                        error = "Invalid data cap entry.";
                        return false;
                    }
                }
                break;
        }

        error = string.Empty;
        return true;
    }

    private static bool TryValidateRule(AppRule? rule, out string error)
    {
        if (rule is null)
        {
            error = "Rule entry cannot be null.";
            return false;
        }

        if (rule.Id == Guid.Empty)
        {
            error = "Rule Id cannot be empty.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(rule.ExePath) || rule.ExePath.Length > 512)
        {
            error = "Rule ExePath is missing or too long.";
            return false;
        }

        if (rule.ExePath.IndexOfAny(InvalidPathChars) >= 0)
        {
            error = "Rule ExePath contains invalid characters.";
            return false;
        }

        if (!Enum.IsDefined(rule.Mode))
        {
            error = "Rule RoutingMode is invalid.";
            return false;
        }

        if (rule.TargetAdapter is null ||
            (rule.Mode != RoutingMode.CombineLines &&
             string.IsNullOrWhiteSpace(rule.TargetAdapter.InterfaceGuid) &&
             string.IsNullOrWhiteSpace(rule.TargetAdapter.MacAddress) &&
             string.IsNullOrWhiteSpace(rule.TargetAdapter.Description)))
        {
            error = "Rule TargetAdapter must specify at least one stable identifier.";
            return false;
        }

        if (!Enum.IsDefined(rule.Fallback))
        {
            error = "Rule FallbackBehavior is invalid.";
            return false;
        }

        error = string.Empty;
        return true;
    }
}
