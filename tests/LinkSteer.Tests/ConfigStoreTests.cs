using LinkSteer.Core.Adapters;
using LinkSteer.Core.Rules;
using LinkSteer.Core.Storage;

namespace LinkSteer.Tests;

public sealed class ConfigStoreTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "LinkSteerTests_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void LoadReturnsDefaultWhenMissingOrCorrupt()
    {
        string path = Path.Combine(_tempDir, "config.json");
        var store = new ConfigStore(path);

        LinkSteerConfig missing = store.Load();
        Assert.True(missing.GlobalEnabled);
        Assert.Empty(missing.Rules);

        Directory.CreateDirectory(_tempDir);
        File.WriteAllText(path, "{ not valid json");
        LinkSteerConfig corrupt = store.Load();
        Assert.True(corrupt.GlobalEnabled);
        Assert.Empty(corrupt.Rules);
    }

    [Fact]
    public void SaveAndLoadRoundTripsRulesAndGlobalFlag()
    {
        string path = Path.Combine(_tempDir, "config.json");
        var store = new ConfigStore(path);
        var rule = new AppRule(
            Guid.NewGuid(),
            @"C:\Games\FC27\FC27.exe",
            new AdapterRef("{G-USB}", "CE-90-8D-94-5F-8B", "Samsung RNDIS"),
            IncludeChildProcesses: true,
            FallbackBehavior.BlockApp,
            Enabled: true);

        store.Save(new LinkSteerConfig(false, [rule]));
        LinkSteerConfig loaded = store.Load();

        Assert.False(loaded.GlobalEnabled);
        AppRule roundTripped = Assert.Single(loaded.Rules);
        Assert.Equal(rule.Id, roundTripped.Id);
        Assert.Equal(rule.ExePath, roundTripped.ExePath);
        Assert.Equal(rule.TargetAdapter, roundTripped.TargetAdapter);
        Assert.True(roundTripped.IncludeChildProcesses);
        Assert.Equal(FallbackBehavior.BlockApp, roundTripped.Fallback);
    }

    [Fact]
    public void RuleBackupExportAndImportRoundTripsAndRejectsInvalid()
    {
        var rule = new AppRule(
            Guid.NewGuid(),
            @"C:\Games\FC27\FC27.exe",
            new AdapterRef("{G-USB}", "", "Samsung RNDIS"),
            IncludeChildProcesses: true,
            FallbackBehavior.BlockApp);

        string json = RuleBackup.ExportJson([rule]);
        Assert.True(RuleBackup.TryImportJson(json, out IReadOnlyList<AppRule> imported, out string err));
        Assert.Empty(err);
        AppRule item = Assert.Single(imported);
        Assert.Equal(rule.ExePath, item.ExePath);

        Assert.False(RuleBackup.TryImportJson("", out _, out _));
        Assert.False(RuleBackup.TryImportJson("{bad json", out _, out _));
        Assert.False(RuleBackup.TryImportJson("[]", out _, out _));
    }

    [Fact]
    public void ProfileStoreRoundTripsProfilesAndDataCaps()
    {
        var store = new ProfileStore(_tempDir);
        var profile = new RuleProfile(
            Guid.NewGuid(),
            "Gaming",
            [new AppRule(Guid.NewGuid(), @"C:\Games\FC27.exe", new AdapterRef("{G-USB}", "", "Samsung"))]);
        var cap = new AdapterDataCap("{G-USB}", 10.0, 123_456);

        store.SaveProfiles([profile]);
        store.SaveCaps([cap]);

        RuleProfile loadedProfile = Assert.Single(store.LoadProfiles());
        Assert.Equal("Gaming", loadedProfile.Name);
        Assert.Single(loadedProfile.Rules);

        AdapterDataCap loadedCap = Assert.Single(store.LoadCaps());
        Assert.Equal(10.0, loadedCap.LimitGb);
        Assert.Equal(123_456, loadedCap.BaselineBytes);
    }

    [Fact]
    public void ConfigStoreMigratesFromLegacyPathWhenPrimaryMissing()
    {
        string legacyPath = Path.Combine(_tempDir, "AppLanes", "config.json");
        string primaryPath = Path.Combine(_tempDir, "LinkSteer", "config.json");

        var rule = new AppRule(
            Guid.NewGuid(),
            @"C:\Games\VALORANT.exe",
            new AdapterRef("{G-USB}", "", "Mobile USB"),
            IncludeChildProcesses: true,
            FallbackBehavior.UseDefaultRoute,
            Enabled: true);

        new ConfigStore(legacyPath).Save(new LinkSteerConfig(false, [rule]));

        var primaryStore = new ConfigStore(primaryPath, [legacyPath]);
        LinkSteerConfig loaded = primaryStore.Load();

        Assert.False(loaded.GlobalEnabled);
        AppRule migrated = Assert.Single(loaded.Rules);
        Assert.Equal(rule.ExePath, migrated.ExePath);
        Assert.True(File.Exists(primaryPath));
    }

    [Fact]
    public void ProfileStorePersistsExtendedSettingsAndMigratesLegacyCaps()
    {
        string legacyDir = Path.Combine(_tempDir, "AppLanes");
        string primaryDir = Path.Combine(_tempDir, "LinkSteer");

        var cap = new AdapterDataCap("{G-USB}", 25.0, 500_000);
        new ProfileStore(legacyDir).SaveCaps([cap]);

        var store = new ProfileStore(primaryDir, [legacyDir]);
        AdapterDataCap migratedCap = Assert.Single(store.LoadCaps());
        Assert.Equal(25.0, migratedCap.LimitGb);
        Assert.Equal(500_000, migratedCap.BaselineBytes);
        Assert.True(File.Exists(Path.Combine(primaryDir, "datacaps.json")));

        var expected = new UserSettings(CheckForUpdates: false, Theme: "Light", Language: "fr", ShowAllAdapters: true);
        store.SaveSettings(expected);
        UserSettings loaded = store.LoadSettings();

        Assert.Equal(expected, loaded);
    }

    [Fact]
    public void ConfigStoreRoundTripsCombineModeAndDefaultsLegacyJsonToSingleAdapter()
    {
        string path = Path.Combine(_tempDir, "config.json");
        var store = new ConfigStore(path);
        var combineRule = new AppRule(
            Guid.NewGuid(),
            @"C:\Program Files (x86)\Steam\steam.exe",
            new AdapterRef("", "", ""),
            IncludeChildProcesses: true,
            FallbackBehavior.UseDefaultRoute,
            Enabled: true,
            Mode: RoutingMode.CombineLines);

        store.Save(new LinkSteerConfig(true, [combineRule]));
        AppRule roundTripped = Assert.Single(store.Load().Rules);
        Assert.Equal(RoutingMode.CombineLines, roundTripped.Mode);

        string legacyJson = """
            {
              "globalEnabled": true,
              "rules": [
                {
                  "id": "11111111-1111-1111-1111-111111111111",
                  "exePath": "brave.exe",
                  "targetAdapter": { "interfaceGuid": "{G-ETH}", "macAddress": "", "description": "Ethernet" },
                  "includeChildProcesses": false,
                  "fallback": 0,
                  "enabled": true
                }
              ]
            }
            """;
        File.WriteAllText(path, legacyJson);
        AppRule legacyRule = Assert.Single(store.Load().Rules);
        Assert.Equal(RoutingMode.SingleAdapter, legacyRule.Mode);
    }
}
