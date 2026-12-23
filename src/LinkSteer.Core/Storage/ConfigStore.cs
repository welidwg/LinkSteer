using System.Text.Json;
using LinkSteer.Core.Rules;

namespace LinkSteer.Core.Storage;

/// <summary>Persisted service configuration.</summary>
public sealed record LinkSteerConfig(
    bool GlobalEnabled,
    IReadOnlyList<AppRule> Rules)
{
    public static readonly LinkSteerConfig Default = new(true, []);
}

/// <summary>Atomic JSON config reader/writer for %ProgramData%\LinkSteer\config.json with legacy migration.</summary>
public sealed class ConfigStore
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly string _filePath;
    private readonly IReadOnlyList<string> _legacyPaths;

    public ConfigStore(string? filePath = null, IReadOnlyList<string>? legacyFilePaths = null)
    {
        if (filePath is null)
        {
            string commonDir = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            _filePath = Path.Combine(commonDir, "LinkSteer", "config.json");
            _legacyPaths = legacyFilePaths ??
            [
                Path.Combine(commonDir, "AppLanes", "config.json"),
                Path.Combine(commonDir, "NetLanes", "config.json")
            ];
        }
        else
        {
            _filePath = filePath;
            _legacyPaths = legacyFilePaths ?? [];
        }
    }

    public LinkSteerConfig Load()
    {
        try
        {
            string? pathToRead = File.Exists(_filePath)
                ? _filePath
                : _legacyPaths.FirstOrDefault(File.Exists);

            if (pathToRead is null)
            {
                return LinkSteerConfig.Default;
            }

            string json = File.ReadAllText(pathToRead);
            LinkSteerConfig? cfg = JsonSerializer.Deserialize<LinkSteerConfig>(json, JsonOpts);
            if (cfg is null)
            {
                return LinkSteerConfig.Default;
            }

            LinkSteerConfig normalized = cfg with { Rules = cfg.Rules ?? [] };
            if (!string.Equals(pathToRead, _filePath, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    Save(normalized);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Best-effort migration write; return loaded rules regardless.
                }
            }

            return normalized;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return LinkSteerConfig.Default;
        }
    }

    public void Save(LinkSteerConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        string? dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string tmp = _filePath + ".tmp";
        string json = JsonSerializer.Serialize(config, JsonOpts);
        File.WriteAllText(tmp, json);
        File.Move(tmp, _filePath, overwrite: true);
    }
}
