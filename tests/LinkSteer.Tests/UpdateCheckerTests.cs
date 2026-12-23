using LinkSteer.Core.Updates;

namespace LinkSteer.Tests;

public sealed class UpdateCheckerTests
{
    [Theory]
    [InlineData("v0.2.0", 0, 2, 0)]
    [InlineData("1.4.2-beta", 1, 4, 2)]
    [InlineData("V2.0.1", 2, 0, 1)]
    public void TryParseTagVersionParsesSemverTags(string tag, int major, int minor, int build)
    {
        Assert.True(UpdateChecker.TryParseTagVersion(tag, out Version? v));
        Assert.Equal(new Version(major, minor, build), v);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-version")]
    public void TryParseTagVersionRejectsInvalidTags(string? tag)
    {
        Assert.False(UpdateChecker.TryParseTagVersion(tag, out _));
    }

    [Fact]
    public void ParseIfNewerReturnsExeAssetUrlWhenNewer()
    {
        const string json = """
        {
          "tag_name": "v0.2.0",
          "html_url": "https://github.com/welidwg/LinkSteer/releases/tag/v0.2.0",
          "assets": [
            {
              "name": "LinkSteer-Setup-0.2.0.exe",
              "browser_download_url": "https://github.com/welidwg/LinkSteer/releases/download/v0.2.0/LinkSteer-Setup-0.2.0.exe"
            }
          ]
        }
        """;

        UpdateInfo? newer = UpdateChecker.ParseIfNewer(json, new Version(0, 1, 0));
        Assert.NotNull(newer);
        Assert.Equal("v0.2.0", newer.TagName);
        Assert.Equal("https://github.com/welidwg/LinkSteer/releases/download/v0.2.0/LinkSteer-Setup-0.2.0.exe", newer.DownloadUrl);

        Assert.Null(UpdateChecker.ParseIfNewer(json, new Version(0, 2, 0)));
        Assert.Null(UpdateChecker.ParseIfNewer(json, new Version(0, 3, 0)));
    }

    [Fact]
    public void ParseIfNewerSkipsSha256AssetAndSelectsExeInstaller()
    {
        const string json = """
        {
          "tag_name": "v0.3.0",
          "html_url": "https://github.com/welidwg/LinkSteer/releases/tag/v0.3.0",
          "assets": [
            {
              "name": "LinkSteer-Setup-0.3.0.exe.sha256",
              "browser_download_url": "https://github.com/welidwg/LinkSteer/releases/download/v0.3.0/LinkSteer-Setup-0.3.0.exe.sha256"
            },
            {
              "name": "LinkSteer-Setup-0.3.0.exe",
              "browser_download_url": "https://github.com/welidwg/LinkSteer/releases/download/v0.3.0/LinkSteer-Setup-0.3.0.exe"
            }
          ]
        }
        """;

        UpdateInfo? newer = UpdateChecker.ParseIfNewer(json, new Version(0, 2, 0));
        Assert.NotNull(newer);
        Assert.Equal("v0.3.0", newer.TagName);
        Assert.Equal("https://github.com/welidwg/LinkSteer/releases/download/v0.3.0/LinkSteer-Setup-0.3.0.exe", newer.DownloadUrl);
    }
}
