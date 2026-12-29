using System.Text.Json;

namespace MysticLite.Models;

public sealed record UpdateRelease(
    Version Version,
    string Tag,
    string ZipFileName,
    string ZipUrl,
    string? ChecksumsUrl,
    string ReleaseUrl);

public static class AppVersion
{
    /// <summary>Parses tags/versions like "v1.2.3", "1.2.3+abc", "1.2.3.0" into a 3-part Version.</summary>
    public static bool TryParse(string? raw, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(raw)) return false;

        string s = raw.Trim();
        if (s.StartsWith('v') || s.StartsWith('V')) s = s[1..];
        int plus = s.IndexOf('+');
        if (plus >= 0) s = s[..plus];
        int dash = s.IndexOf('-');
        if (dash >= 0) return false; // ignore pre-release suffixes

        string[] parts = s.Split('.');
        if (parts.Length is < 2 or > 4) return false;
        if (!int.TryParse(parts[0], out int major) || major < 0) return false;
        if (!int.TryParse(parts[1], out int minor) || minor < 0) return false;
        int patch = 0;
        if (parts.Length >= 3 && (!int.TryParse(parts[2], out patch) || patch < 0)) return false;

        version = new Version(major, minor, patch);
        return true;
    }

    public static bool IsNewer(Version candidate, Version current) =>
        Normalize(candidate) > Normalize(current);

    public static Version Normalize(Version v) =>
        new(Math.Max(v.Major, 0), Math.Max(v.Minor, 0), Math.Max(v.Build, 0));

    public static string Format(Version v)
    {
        Version n = Normalize(v);
        return $"v{n.Major}.{n.Minor}.{n.Build}";
    }
}

public static class UpdatePolicy
{
    public static readonly TimeSpan AutoCheckInterval = TimeSpan.FromHours(24);

    public static bool ShouldAutoCheck(DateTime utcNow, DateTime? lastCheckUtc, bool enabled)
    {
        if (!enabled) return false;
        if (lastCheckUtc is null) return true;
        return utcNow - lastCheckUtc.Value >= AutoCheckInterval;
    }
}

public static class UpdateManifestParser
{
    /// <summary>
    /// Parses a GitHub Releases API JSON response and returns an <see cref="UpdateRelease"/> if it is a
    /// non-draft, non-prerelease version strictly newer than <paramref name="currentVersion"/> with a win-x64 zip.
    /// </summary>
    public static UpdateRelease? ParseGitHubRelease(string json, Version currentVersion)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;

        if (root.TryGetProperty("draft", out JsonElement draft) && draft.ValueKind == JsonValueKind.True) return null;
        if (root.TryGetProperty("prerelease", out JsonElement pre) && pre.ValueKind == JsonValueKind.True) return null;

        string? tag = root.TryGetProperty("tag_name", out JsonElement tagEl) ? tagEl.GetString() : null;
        if (!AppVersion.TryParse(tag, out Version version)) return null;
        if (!AppVersion.IsNewer(version, currentVersion)) return null;

        string releaseUrl = root.TryGetProperty("html_url", out JsonElement htmlEl) ? htmlEl.GetString() ?? "" : "";
        if (!root.TryGetProperty("assets", out JsonElement assets) || assets.ValueKind != JsonValueKind.Array) return null;

        string? zipName = null;
        string? zipUrl = null;
        string? checksumsUrl = null;

        foreach (JsonElement asset in assets.EnumerateArray())
        {
            string? name = asset.TryGetProperty("name", out JsonElement nEl) ? nEl.GetString() : null;
            string? url = asset.TryGetProperty("browser_download_url", out JsonElement uEl) ? uEl.GetString() : null;
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(url)) continue;
            if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) continue;

            if (name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
            {
                checksumsUrl = url;
            }
            else if (name.StartsWith("MysticLite-", StringComparison.OrdinalIgnoreCase)
                     && name.EndsWith("-win-x64.zip", StringComparison.OrdinalIgnoreCase))
            {
                zipName = name;
                zipUrl = url;
            }
        }

        if (zipName is null || zipUrl is null) return null;
        return new UpdateRelease(version, tag!, zipName, zipUrl, checksumsUrl, releaseUrl);
    }

    /// <summary>Extracts the 64-character hex SHA-256 digest for <paramref name="fileName"/> from a SHA256SUMS.txt file.</summary>
    public static string? ParseSha256(string checksumsText, string fileName)
    {
        if (string.IsNullOrWhiteSpace(checksumsText) || string.IsNullOrWhiteSpace(fileName)) return null;
        foreach (string rawLine in checksumsText.Split('\n'))
        {
            string line = rawLine.Trim();
            if (line.Length < 66) continue;
            int sep = line.IndexOfAny([' ', '\t']);
            if (sep != 64) continue;

            string hash = line[..64];
            if (!hash.All(Uri.IsHexDigit)) continue;

            string rest = line[64..].Trim();
            if (rest.StartsWith('*')) rest = rest[1..];
            if (rest.Equals(fileName, StringComparison.OrdinalIgnoreCase))
                return hash.ToLowerInvariant();
        }
        return null;
    }
}
