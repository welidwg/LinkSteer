using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace LinkSteer.App.Services;

/// <summary>Discovered running or installed Windows application.</summary>
public sealed record DiscoveredApp(string DisplayName, string ExePath, bool IsRunning);

/// <summary>Finds running and installed applications for rule selection.</summary>
public static class AppDiscoveryService
{
    public static IReadOnlyList<DiscoveredApp> GetApps()
    {
        var byPath = new Dictionary<string, DiscoveredApp>(StringComparer.OrdinalIgnoreCase);

        foreach (Process proc in Process.GetProcesses())
        {
            try
            {
                string? path = proc.MainModule?.FileName;
                if (string.IsNullOrWhiteSpace(path) || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string name = Path.GetFileNameWithoutExtension(path);
                if (!byPath.ContainsKey(path))
                {
                    byPath[path] = new DiscoveredApp(name, path, IsRunning: true);
                }
            }
            catch
            {
                // System/protected processes deny MainModule access; skip cleanly.
            }
            finally
            {
                proc.Dispose();
            }
        }

        ScanUninstallKey(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", byPath);
        ScanUninstallKey(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall", byPath);
        ScanUninstallKey(Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", byPath);

        return byPath.Values
            .OrderByDescending(a => a.IsRunning)
            .ThenBy(a => a.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static void ScanUninstallKey(
        RegistryKey root,
        string subKeyPath,
        Dictionary<string, DiscoveredApp> byPath)
    {
        try
        {
            using RegistryKey? key = root.OpenSubKey(subKeyPath);
            if (key is null)
            {
                return;
            }

            foreach (string name in key.GetSubKeyNames())
            {
                try
                {
                    using RegistryKey? sub = key.OpenSubKey(name);
                    if (sub is null)
                    {
                        continue;
                    }

                    string? displayName = sub.GetValue("DisplayName") as string;
                    string? icon = sub.GetValue("DisplayIcon") as string;
                    if (string.IsNullOrWhiteSpace(displayName) || string.IsNullOrWhiteSpace(icon))
                    {
                        continue;
                    }

                    string exe = CleanExePath(icon);
                    if (!string.IsNullOrEmpty(exe) && File.Exists(exe) && !byPath.ContainsKey(exe))
                    {
                        byPath[exe] = new DiscoveredApp(displayName.Trim(), exe, IsRunning: false);
                    }
                }
                catch
                {
                    // Skip unreadable entries.
                }
            }
        }
        catch
        {
            // Skip inaccessible registry hives.
        }
    }

    private static string CleanExePath(string raw)
    {
        string trimmed = raw.Trim().Trim('"');
        int comma = trimmed.IndexOf(',', StringComparison.Ordinal);
        if (comma > 0)
        {
            trimmed = trimmed[..comma].Trim().Trim('"');
        }
        return trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? trimmed : string.Empty;
    }
}
