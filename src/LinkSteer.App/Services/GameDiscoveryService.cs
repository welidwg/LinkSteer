using System.IO;
using System.Text.RegularExpressions;

namespace LinkSteer.App.Services;

/// <summary>Discovers installed PC games across Steam, EA Games, Riot Games, and Epic Games.</summary>
public static partial class GameDiscoveryService
{
    private static readonly string[] SkipExeKeywords =
    [
        "unins", "crash", "report", "redist", "vcredist", "dxsetup", "dotnet",
        "easyanticheat", "battleye", "setup", "updater", "helper", "launcher",
        "overlay", "cefprocess", "webhelper", "vc_redist", "eac_"
    ];

    public static IReadOnlyList<DiscoveredApp> GetInstalledGames()
    {
        var results = new Dictionary<string, DiscoveredApp>(StringComparer.OrdinalIgnoreCase);

        foreach (string steamLib in GetSteamLibraries())
        {
            ScanGameRoot(Path.Combine(steamLib, "steamapps", "common"), results, maxDepth: 2);
        }

        string[] otherRoots =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "EA Games"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Origin Games"),
            @"C:\Riot Games",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Epic Games")
        ];

        foreach (string root in otherRoots)
        {
            ScanGameRoot(root, results, maxDepth: 3);
        }

        return results.Values
            .OrderBy(g => g.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static HashSet<string> GetSteamLibraries()
    {
        var libs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string defaultSteam = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
        if (Directory.Exists(defaultSteam))
        {
            libs.Add(defaultSteam);
        }

        string vdf = Path.Combine(defaultSteam, "steamapps", "libraryfolders.vdf");
        if (File.Exists(vdf))
        {
            try
            {
                string content = File.ReadAllText(vdf);
                foreach (Match m in SteamPathRegex().Matches(content))
                {
                    string path = m.Groups[1].Value.Replace(@"\\", @"\", StringComparison.Ordinal);
                    if (Directory.Exists(path))
                    {
                        libs.Add(path);
                    }
                }
            }
            catch (IOException)
            {
                // Ignore unreadable VDF.
            }
        }

        return libs;
    }

    private static void ScanGameRoot(string rootDir, Dictionary<string, DiscoveredApp> results, int maxDepth)
    {
        if (!Directory.Exists(rootDir))
        {
            return;
        }

        try
        {
            foreach (string gameDir in Directory.EnumerateDirectories(rootDir))
            {
                string gameName = Path.GetFileName(gameDir);
                string? bestExe = FindPrimaryExe(gameDir, maxDepth);
                if (bestExe is not null && !results.ContainsKey(bestExe))
                {
                    results[bestExe] = new DiscoveredApp(gameName, bestExe, IsRunning: false);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Skip inaccessible directories.
        }
    }

    private static string? FindPrimaryExe(string dir, int maxDepth)
    {
        string? bestPath = null;
        long bestSize = 0;

        foreach (string exe in EnumerateExesBounded(dir, maxDepth))
        {
            string name = Path.GetFileNameWithoutExtension(exe);
            if (IsSkippedExe(name))
            {
                continue;
            }

            try
            {
                long size = new FileInfo(exe).Length;
                // Prefer the largest non-utility executable (almost always the real game binary).
                if (size > bestSize)
                {
                    bestSize = size;
                    bestPath = exe;
                }
            }
            catch (IOException)
            {
                // Ignore transient file errors.
            }
        }

        return bestPath;
    }

    private static IEnumerable<string> EnumerateExesBounded(string dir, int depth)
    {
        if (depth < 0)
        {
            yield break;
        }

        string[] files;
        try { files = Directory.GetFiles(dir, "*.exe"); }
        catch { yield break; }

        foreach (string f in files)
        {
            yield return f;
        }

        if (depth == 0)
        {
            yield break;
        }

        string[] subDirs;
        try { subDirs = Directory.GetDirectories(dir); }
        catch { yield break; }

        foreach (string sub in subDirs)
        {
            foreach (string nested in EnumerateExesBounded(sub, depth - 1))
            {
                yield return nested;
            }
        }
    }

    private static bool IsSkippedExe(string fileName)
    {
        foreach (string skip in SkipExeKeywords)
        {
            if (fileName.Contains(skip, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    [GeneratedRegex(@"""path""\s+""([^""]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex SteamPathRegex();
}
