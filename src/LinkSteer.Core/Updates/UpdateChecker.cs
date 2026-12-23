using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;

namespace LinkSteer.Core.Updates;

/// <summary>Result of checking GitHub Releases for a newer version.</summary>
public sealed record UpdateInfo(
    string TagName,
    Version Version,
    string DownloadUrl,
    string ReleaseUrl);

/// <summary>Checks GitHub Releases for newer LinkSteer versions without blocking or failing loudly.</summary>
public static class UpdateChecker
{
    public const string DefaultRepo = "welidwg/LinkSteer";

    public static Version CurrentVersion
    {
        get
        {
            Version? v = Assembly.GetEntryAssembly()?.GetName().Version;
            return v is null ? new Version(0, 1, 0) : new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }
    }

    public static async Task<UpdateInfo?> CheckAsync(
        Version? currentVersion = null,
        string repo = DefaultRepo,
        CancellationToken ct = default)
    {
        Version current = currentVersion ?? CurrentVersion;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("LinkSteer", current.ToString()));
            http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

            string url = $"https://api.github.com/repos/{repo}/releases/latest";
            using HttpResponseMessage resp = await http.GetAsync(url, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return null;
            }

            string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return ParseIfNewer(json, current);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Parses a GitHub Release JSON payload and returns <see cref="UpdateInfo"/> if newer than <paramref name="current"/>.</summary>
    public static UpdateInfo? ParseIfNewer(string json, Version current)
    {
        ArgumentNullException.ThrowIfNull(current);
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;

            if (!root.TryGetProperty("tag_name", out JsonElement tagEl))
            {
                return null;
            }

            string? tag = tagEl.GetString();
            if (!TryParseTagVersion(tag, out Version? latest) || latest is null || latest <= current)
            {
                return null;
            }

            string releaseUrl = root.TryGetProperty("html_url", out JsonElement htmlEl)
                ? htmlEl.GetString() ?? string.Empty
                : string.Empty;

            string downloadUrl = releaseUrl;
            if (root.TryGetProperty("assets", out JsonElement assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement asset in assets.EnumerateArray())
                {
                    string? name = asset.TryGetProperty("name", out JsonElement nameEl) ? nameEl.GetString() : null;
                    string? assetUrl = asset.TryGetProperty("browser_download_url", out JsonElement urlEl) ? urlEl.GetString() : null;
                    if (!string.IsNullOrEmpty(name) &&
                        name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrEmpty(assetUrl))
                    {
                        downloadUrl = assetUrl;
                        break;
                    }
                }
            }

            return new UpdateInfo(tag!, latest, downloadUrl, releaseUrl);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static bool TryParseTagVersion(string? tag, out Version? version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(tag))
        {
            return false;
        }

        string cleaned = tag.Trim().TrimStart('v', 'V');
        int dash = cleaned.IndexOf('-', StringComparison.Ordinal);
        if (dash > 0)
        {
            cleaned = cleaned[..dash];
        }

        if (!Version.TryParse(cleaned, out Version? parsed))
        {
            return false;
        }

        version = new Version(parsed.Major, Math.Max(0, parsed.Minor), Math.Max(0, parsed.Build));
        return true;
    }
}
