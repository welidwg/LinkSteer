using System.Text.Json;
using LinkSteer.Core.Rules;

namespace LinkSteer.Core.Storage;

/// <summary>Named rule preset profile.</summary>
public sealed record RuleProfile(
    Guid Id,
    string Name,
    IReadOnlyList<AppRule> Rules);

/// <summary>Per-adapter mobile/metered data cap settings (GB limit + baseline offset).</summary>
public sealed record AdapterDataCap(
    string InterfaceGuid,
    double LimitGb,
    long BaselineBytes);

/// <summary>UI user preferences stored in LocalAppData.</summary>
public sealed record UserSettings(bool CheckForUpdates = true);

/// <summary>Persists user profiles and per-adapter data caps in LocalAppData.</summary>
public sealed class ProfileStore
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly string _profilesPath;
    private readonly string _capsPath;
    private readonly string _settingsPath;

    public ProfileStore(string? directory = null)
    {
        string dir = directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LinkSteer");
        _profilesPath = Path.Combine(dir, "profiles.json");
        _capsPath = Path.Combine(dir, "datacaps.json");
        _settingsPath = Path.Combine(dir, "settings.json");
    }

    public List<RuleProfile> LoadProfiles() => LoadJson<List<RuleProfile>>(_profilesPath) ?? [];

    public void SaveProfiles(IReadOnlyList<RuleProfile> profiles) => SaveJson(_profilesPath, profiles);

    public List<AdapterDataCap> LoadCaps() => LoadJson<List<AdapterDataCap>>(_capsPath) ?? [];

    public void SaveCaps(IReadOnlyList<AdapterDataCap> caps) => SaveJson(_capsPath, caps);

    public UserSettings LoadSettings() => LoadJson<UserSettings>(_settingsPath) ?? new UserSettings();

    public void SaveSettings(UserSettings settings) => SaveJson(_settingsPath, settings);

    private static T? LoadJson<T>(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return default;
            }
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), JsonOpts);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return default;
        }
    }

    private static void SaveJson<T>(string path, T value)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value, JsonOpts));
        File.Move(tmp, path, overwrite: true);
    }
}
