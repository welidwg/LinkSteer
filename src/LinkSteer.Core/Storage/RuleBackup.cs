using System.Text.Json;
using LinkSteer.Core.Ipc;
using LinkSteer.Core.Rules;

namespace LinkSteer.Core.Storage;

/// <summary>Exports and validates imported rule sets as JSON.</summary>
public static class RuleBackup
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static string ExportJson(IReadOnlyList<AppRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return JsonSerializer.Serialize(rules, JsonOpts);
    }

    public static bool TryImportJson(string json, out IReadOnlyList<AppRule> rules, out string error)
    {
        rules = [];
        if (string.IsNullOrWhiteSpace(json))
        {
            error = "Backup file is empty.";
            return false;
        }

        List<AppRule>? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<List<AppRule>>(json, JsonOpts);
        }
        catch (JsonException)
        {
            error = "Invalid JSON format.";
            return false;
        }

        if (parsed is null || parsed.Count == 0)
        {
            error = "No rules found in file.";
            return false;
        }

        // Normalize empty Guids before IPC validation.
        var normalized = parsed
            .Select(r => r.Id == Guid.Empty ? r with { Id = Guid.NewGuid() } : r)
            .ToList();

        if (!IpcValidator.TryValidate(new IpcRequest(IpcCommand.SetRules, Rules: normalized), out error))
        {
            return false;
        }

        rules = normalized;
        return true;
    }
}
