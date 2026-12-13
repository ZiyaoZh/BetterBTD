using BetterBTD.Services.Updates;
using System.Net;

namespace BetterBTD.Tests.Services;

public sealed class ApplicationUpdateServiceTests
{
    [Theory]
    [InlineData("0.1.0", "0.1.1")]
    [InlineData("0.1.0", "v0.2.0")]
    [InlineData("1.2.3", "1.2.4+build.9")]
    [InlineData("1.2.3", "1.2.3.1")]
    public void IsNewerVersion_HigherRelease_ReturnsTrue(string currentVersion, string latestVersion)
    {
        var result = ApplicationUpdateService.IsNewerVersion(currentVersion, latestVersion);

        Assert.True(result);
    }

    [Theory]
    [InlineData("0.1.0", "0.1.0")]
    [InlineData("0.2.0", "v0.2.0")]
    [InlineData("1.2.3", "1.2.3-beta.1")]
    [InlineData("2.0.0", "1.9.9")]
    public void IsNewerVersion_SameOrOlderRelease_ReturnsFalse(string currentVersion, string latestVersion)
    {
        var result = ApplicationUpdateService.IsNewerVersion(currentVersion, latestVersion);

        Assert.False(result);
    }

    [Fact]
    public void BuildHttpFailureDetail_ReturnsStatusCodeAndReasonPhrase()
    {
        var result = ApplicationUpdateService.BuildHttpFailureDetail(HttpStatusCode.Forbidden);

        Assert.Equal("HTTP 403 Forbidden", result);
    }

    [Fact]
    public void BuildUpdateAvailableDialogRequest_Chinese_SeparatesSummaryAndMarkdownReleaseNotes()
    {
        var releaseInfo = new ApplicationUpdateService.ApplicationReleaseInfo
        {
            VersionTag = "v0.2.0",
            ReleaseName = "BetterBTD 0.2.0",
            PublishedAt = new DateTimeOffset(2026, 5, 1, 10, 30, 0, TimeSpan.Zero),
            ReleaseNotes = "## 新增功能\n- 支持 **Markdown** 渲染"
        };

        var request = ApplicationUpdateService.BuildUpdateAvailableDialogRequest(releaseInfo, "0.1.0", "zh-CN");

        Assert.Equal("发现新版本", request.Title);
        Assert.Contains("当前版本：0.1.0", request.Message);
        Assert.Contains("最新版本：v0.2.0", request.Message);
        Assert.Contains("发布标题：BetterBTD 0.2.0", request.Message);
        Assert.DoesNotContain("## 新增功能", request.Message);
        Assert.Equal("更新说明", request.MarkdownTitle);
        Assert.Equal(releaseInfo.ReleaseNotes, request.MarkdownContent);
        Assert.Equal("立即更新", request.PrimaryButtonText);
        Assert.Equal("取消", request.CloseButtonText);
    }

    [Fact]
    public void BuildUpdateAvailableDialogRequest_EnglishEmptyNotes_UsesLocalizedFallback()
    {
        var releaseInfo = new ApplicationUpdateService.ApplicationReleaseInfo
        {
            VersionTag = "v0.2.0",
            ReleaseName = "BetterBTD 0.2.0",
            PublishedAt = new DateTimeOffset(2026, 5, 1, 10, 30, 0, TimeSpan.Zero),
            ReleaseNotes = "   "
        };

        var request = ApplicationUpdateService.BuildUpdateAvailableDialogRequest(releaseInfo, "0.1.0", "en-US");

        Assert.Equal("Update Available", request.Title);
        Assert.Contains("Current version: 0.1.0", request.Message);
        Assert.Contains("Latest version: v0.2.0", request.Message);
        Assert.Equal("Release Notes", request.MarkdownTitle);
        Assert.Equal("This release does not include release notes.", request.MarkdownContent);
        Assert.Equal("Update Now", request.PrimaryButtonText);
        Assert.Equal("Cancel", request.CloseButtonText);
    }
}
