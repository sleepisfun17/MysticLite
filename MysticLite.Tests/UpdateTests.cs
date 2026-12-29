using MysticLite.Models;
using Xunit;

namespace MysticLite.Tests;

public class UpdateTests
{
    [Theory]
    [InlineData("v1.2.3", 1, 2, 3)]
    [InlineData("1.2.3", 1, 2, 3)]
    [InlineData("V2.0.1+abc123", 2, 0, 1)]
    [InlineData("1.4", 1, 4, 0)]
    public void TryParse_ValidVersions(string input, int major, int minor, int patch)
    {
        Assert.True(AppVersion.TryParse(input, out Version v));
        Assert.Equal(new Version(major, minor, patch), v);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("v1.0.0-beta")]
    [InlineData("not-a-version")]
    public void TryParse_RejectsInvalidOrPrerelease(string? input)
    {
        Assert.False(AppVersion.TryParse(input, out _));
    }

    [Fact]
    public void UpdatePolicy_Respects24HourThrottle()
    {
        var now = new DateTime(2026, 12, 29, 12, 0, 0, DateTimeKind.Utc);
        Assert.True(UpdatePolicy.ShouldAutoCheck(now, null, enabled: true));
        Assert.False(UpdatePolicy.ShouldAutoCheck(now, null, enabled: false));
        Assert.False(UpdatePolicy.ShouldAutoCheck(now, now.AddHours(-12), enabled: true));
        Assert.True(UpdatePolicy.ShouldAutoCheck(now, now.AddHours(-25), enabled: true));
    }

    [Fact]
    public void ParseGitHubRelease_ReturnsReleaseWhenNewer()
    {
        const string json = """
            {
              "tag_name": "v1.1.0",
              "html_url": "https://github.com/sleepisfun17/MysticLite/releases/tag/v1.1.0",
              "draft": false,
              "prerelease": false,
              "assets": [
                { "name": "MysticLite-1.1.0-win-x64.zip", "browser_download_url": "https://github.com/sleepisfun17/MysticLite/releases/download/v1.1.0/MysticLite-1.1.0-win-x64.zip" },
                { "name": "SHA256SUMS.txt", "browser_download_url": "https://github.com/sleepisfun17/MysticLite/releases/download/v1.1.0/SHA256SUMS.txt" }
              ]
            }
            """;

        UpdateRelease? rel = UpdateManifestParser.ParseGitHubRelease(json, new Version(1, 0, 0));
        Assert.NotNull(rel);
        Assert.Equal(new Version(1, 1, 0), rel!.Version);
        Assert.Equal("MysticLite-1.1.0-win-x64.zip", rel.ZipFileName);
        Assert.NotNull(rel.ChecksumsUrl);

        // Same or newer current version -> null
        Assert.Null(UpdateManifestParser.ParseGitHubRelease(json, new Version(1, 1, 0)));
        Assert.Null(UpdateManifestParser.ParseGitHubRelease(json, new Version(2, 0, 0)));
    }

    [Fact]
    public void ParseGitHubRelease_SkipsDraftAndPrerelease()
    {
        const string draftJson = """
            { "tag_name": "v2.0.0", "draft": true, "prerelease": false, "assets": [{ "name": "MysticLite-2.0.0-win-x64.zip", "browser_download_url": "https://example.com/a.zip" }] }
            """;
        const string preJson = """
            { "tag_name": "v2.0.0", "draft": false, "prerelease": true, "assets": [{ "name": "MysticLite-2.0.0-win-x64.zip", "browser_download_url": "https://example.com/a.zip" }] }
            """;

        Assert.Null(UpdateManifestParser.ParseGitHubRelease(draftJson, new Version(1, 0, 0)));
        Assert.Null(UpdateManifestParser.ParseGitHubRelease(preJson, new Version(1, 0, 0)));
    }

    [Fact]
    public void ParseSha256_FindsMatchingEntry()
    {
        string hash = new string('a', 64);
        string text = $"{new string('b', 64)}  other.zip\n{hash.ToUpperInvariant()} *MysticLite-1.1.0-win-x64.zip\n";

        Assert.Equal(hash, UpdateManifestParser.ParseSha256(text, "MysticLite-1.1.0-win-x64.zip"));
        Assert.Null(UpdateManifestParser.ParseSha256(text, "missing.zip"));
    }
}
