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
public sealed record UserSettings(
    bool CheckForUpdates = true,
    string Theme = "Dark",
    string Language = "en",
    bool ShowAllAdapters = false);

/// <summary>Persists user profiles, per-adapter data caps, and UI preferences in LocalAppData with legacy migration.</summary>
public sealed class ProfileStore
{
    private const string ProfilesFileName = "profiles.json";
    private const string CapsFileName = "datacaps.json";
    private const string SettingsFileName = "settings.json";

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly string _profilesPath;
    private readonly string _capsPath;
    private readonly string _settingsPath;
    private readonly IReadOnlyList<string> _legacyDirs;

    public ProfileStore(string? directory = null, IReadOnlyList<string>? legacyDirectories = null)
    {
        string dir;
        if (directory is null)
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            dir = Path.Combine(localAppData, "LinkSteer");
            _legacyDirs = legacyDirectories ??
            [
                Path.Combine(localAppData, "AppLanes"),
                Path.Combine(localAppData, "NetLanes")
            ];
        }
        else
        {
            dir = directory;
            _legacyDirs = legacyDirectories ?? [];
        }

        _profilesPath = Path.Combine(dir, ProfilesFileName);
        _capsPath = Path.Combine(dir, CapsFileName);
        _settingsPath = Path.Combine(dir, SettingsFileName);
    }

    public List<RuleProfile> LoadProfiles() => LoadJson<List<RuleProfile>>(_profilesPath, ProfilesFileName) ?? [];

    public void SaveProfiles(IReadOnlyList<RuleProfile> profiles) => SaveJson(_profilesPath, profiles);

    public List<AdapterDataCap> LoadCaps() => LoadJson<List<AdapterDataCap>>(_capsPath, CapsFileName) ?? [];

    public void SaveCaps(IReadOnlyList<AdapterDataCap> caps) => SaveJson(_capsPath, caps);

    public UserSettings LoadSettings() => LoadJson<UserSettings>(_settingsPath, SettingsFileName) ?? new UserSettings();

    public void SaveSettings(UserSettings settings) => SaveJson(_settingsPath, settings);

    private T? LoadJson<T>(string primaryPath, string fileName)
    {
        try
        {
            string? pathToRead = File.Exists(primaryPath)
                ? primaryPath
                : _legacyDirs
                    .Select(d => Path.Combine(d, fileName))
                    .FirstOrDefault(File.Exists);

            if (pathToRead is null)
            {
                return default;
            }

            T? val = JsonSerializer.Deserialize<T>(File.ReadAllText(pathToRead), JsonOpts);
            if (val is not null && !string.Equals(pathToRead, primaryPath, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    SaveJson(primaryPath, val);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Best-effort migration write.
                }
            }

            return val;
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
