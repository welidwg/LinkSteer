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

/// <summary>Atomic JSON config reader/writer for %ProgramData%\LinkSteer\config.json.</summary>
public sealed class ConfigStore
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly string _filePath;

    public ConfigStore(string? filePath = null)
    {
        _filePath = filePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "LinkSteer",
            "config.json");
    }

    public LinkSteerConfig Load()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return LinkSteerConfig.Default;
            }

            string json = File.ReadAllText(_filePath);
            LinkSteerConfig? cfg = JsonSerializer.Deserialize<LinkSteerConfig>(json, JsonOpts);
            return cfg is null
                ? LinkSteerConfig.Default
                : cfg with { Rules = cfg.Rules ?? [] };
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
