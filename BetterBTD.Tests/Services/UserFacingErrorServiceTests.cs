using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Services.Shared;
using BetterBTD.Services.Shell.Localization;

namespace BetterBTD.Tests.Services;

public sealed class UserFacingErrorServiceTests
{
    private static readonly Regex FormatPlaceholderRegex = new(@"\{(\d+)(?:[^}]*)\}", RegexOptions.Compiled);

    [Fact]
    public void ErrorAndDialogResources_HaveMatchingKeysAndPlaceholdersAcrossLanguages()
    {
        var localization = LocalizationService.Instance;
        var zh = localization.GetResourceMap("zh-CN");
        var en = localization.GetResourceMap("en-US");

        string[] prefixes = ["Dialog.", "Error.", "Start.Dialog.", "Runtime.Dialog.", "Editor.Dialog."];
        var zhKeys = zh.Keys.Where(k => prefixes.Any(p => k.StartsWith(p, StringComparison.OrdinalIgnoreCase))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var enKeys = en.Keys.Where(k => prefixes.Any(p => k.StartsWith(p, StringComparison.OrdinalIgnoreCase))).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var missingInEn = zhKeys.Except(enKeys, StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToArray();
        var missingInZh = enKeys.Except(zhKeys, StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToArray();

        Assert.Empty(missingInEn);
        Assert.Empty(missingInZh);

        foreach (var key in zhKeys)
        {
            Assert.False(string.IsNullOrWhiteSpace(zh[key]), $"zh-CN resource '{key}' should not be empty.");
            Assert.False(string.IsNullOrWhiteSpace(en[key]), $"en-US resource '{key}' should not be empty.");

            var zhPlaceholders = ExtractPlaceholderIndices(zh[key]);
            var enPlaceholders = ExtractPlaceholderIndices(en[key]);
            Assert.Equal(zhPlaceholders, enPlaceholders);
        }
    }

    [Theory]
    [InlineData("zh-CN", "Interception 硬件输入驱动", "选项设置", "打开设置")]
    [InlineData("en-US", "Interception hardware input driver", "Settings", "Open Settings")]
    public void TranslateException_InterceptionDriverUnavailable_ReturnsBilingualGuidanceAndSettingsAction(
        string language,
        string expectedMessageFragment,
        string expectedGuidanceFragment,
        string expectedActionText)
    {
        RunWithLanguage(language, localization =>
        {
            var service = new UserFacingErrorService(localization);
            var error = service.TranslateException(new InvalidOperationException("Interception driver is not available."));

            Assert.Contains(expectedMessageFragment, error.Message);
            Assert.NotNull(error.Guidance);
            Assert.Contains(expectedGuidanceFragment, error.Guidance);
            Assert.Contains("Interception driver is not available.", error.TechnicalDetails);
            Assert.Equal(ErrorDialogActionKind.OpenSettings, error.SuggestedAction);
            Assert.Equal(expectedActionText, error.SuggestedActionText);
        });
    }

    [Theory]
    [InlineData("zh-CN", "截图器未运行", "前往开始页")]
    [InlineData("en-US", "capturer is not running", "Go to Start")]
    public void TranslateException_CaptureNotRunning_ReturnsStartPageAction(
        string language,
        string expectedMessageFragment,
        string expectedActionText)
    {
        RunWithLanguage(language, localization =>
        {
            var service = new UserFacingErrorService(localization);
            var error = service.TranslateException(new InvalidOperationException("Game capture is not running or no frame is currently available."));

            Assert.Contains(expectedMessageFragment, error.Message);
            Assert.False(string.IsNullOrWhiteSpace(error.Guidance));
            Assert.Equal(ErrorDialogActionKind.OpenStartPage, error.SuggestedAction);
            Assert.Equal(expectedActionText, error.SuggestedActionText);
        });
    }

    [Theory]
    [InlineData("zh-CN", "局域网 HTTP 监听权限不足", "管理员身份运行")]
    [InlineData("en-US", "LAN HTTP listening", "Run as administrator")]
    public void TranslateException_RobotHttpListenerAccessDenied_ReturnsClearAdminGuidance(
        string language,
        string expectedMessageFragment,
        string expectedGuidanceFragment)
    {
        RunWithLanguage(language, localization =>
        {
            var service = new UserFacingErrorService(localization);
            var inner = new HttpListenerException(5, "拒绝访问。");
            var outer = new InvalidOperationException(
                "Access denied when binding 'http://192.168.5.3:18766/'. Run BetterBTD as administrator or reserve the URL with 'netsh http add urlacl url=http://192.168.5.3:18766/ user=Everyone'.",
                inner);

            var error = service.TranslateException(outer);

            Assert.Contains(expectedMessageFragment, error.Message);
            Assert.NotNull(error.Guidance);
            Assert.Contains(expectedGuidanceFragment, error.Guidance);
            Assert.Contains("netsh http add urlacl", error.TechnicalDetails);
            Assert.Contains("Win32ErrorCode: 5", error.TechnicalDetails);
        });
    }

    [Theory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    public void TranslateException_CommonSystemExceptions_HideRawEnglishInPrimaryMessageAndKeepTechnicalDetails(string language)
    {
        RunWithLanguage(language, localization =>
        {
            var service = new UserFacingErrorService(localization);
            Exception[] exceptions =
            [
                new FileNotFoundException("Raw missing file message."),
                new UnauthorizedAccessException("Raw access denied message."),
                new IOException("Raw io lock message."),
                new JsonException("Raw json parse message."),
                new HttpRequestException("Raw network timeout message.")
            ];

            foreach (var ex in exceptions)
            {
                var error = service.TranslateException(ex);
                Assert.DoesNotContain("Raw ", error.Message);
                Assert.False(string.IsNullOrWhiteSpace(error.Guidance));
                Assert.Contains(ex.Message, error.TechnicalDetails);
            }
        });
    }

    [Theory]
    [InlineData("zh-CN", "MonkeyMeadow", "打开脚本配置")]
    [InlineData("en-US", "MonkeyMeadow", "Configure Scripts")]
    public void TranslateAutoTaskFailure_StructuredMessageKey_FormatsLocalizedMessageAndAction(
        string language,
        string expectedMapName,
        string expectedActionText)
    {
        RunWithLanguage(language, localization =>
        {
            var service = new UserFacingErrorService(localization);
            var failure = new AutoTaskFailureDetails
            {
                Phase = AutoTaskPhase.PreparingStage,
                UiState = GameUiStateId.MapGrid,
                Checkpoint = "Decision",
                Message = "Gold balloon script binding for 'MonkeyMeadow' is not configured.",
                MessageKey = "Error.AutoTask.GoldBalloon.ScriptNotBound",
                MessageArguments = ["MonkeyMeadow"]
            };

            var error = service.TranslateAutoTaskFailure(failure, exception: null);

            Assert.Contains(expectedMapName, error.Message);
            Assert.DoesNotContain("Gold balloon script binding for 'MonkeyMeadow'", error.Message);
            Assert.False(string.IsNullOrWhiteSpace(error.Guidance));
            Assert.Contains(failure.Message, error.TechnicalDetails);
            Assert.Equal(ErrorDialogActionKind.OpenTaskScriptConfig, error.SuggestedAction);
            Assert.Equal(expectedActionText, error.SuggestedActionText);
        });
    }

    [Fact]
    public void BuildDialogRequest_WhenActionEnabled_UsesSuggestedActionAsPrimaryAndCloseAsSecondary()
    {
        RunWithLanguage("zh-CN", localization =>
        {
            var service = new UserFacingErrorService(localization);
            var error = service.TranslateException(new InvalidOperationException("Interception driver is not available."));

            var withAction = service.BuildDialogRequest("测试标题", error, allowSuggestedAction: true);
            Assert.Equal("打开设置", withAction.PrimaryButtonText);
            Assert.Equal("关闭", withAction.CloseButtonText);
            Assert.Equal(AppDialogSeverity.Error, withAction.Severity);

            var withoutAction = service.BuildDialogRequest("测试标题", error, allowSuggestedAction: false);
            Assert.Equal("确定", withoutAction.PrimaryButtonText);
            Assert.Null(withoutAction.CloseButtonText);
        });
    }

    private static int[] ExtractPlaceholderIndices(string template)
    {
        return FormatPlaceholderRegex.Matches(template)
            .Select(match => int.Parse(match.Groups[1].Value))
            .Distinct()
            .OrderBy(x => x)
            .ToArray();
    }

    private static void RunWithLanguage(string language, Action<LocalizationService> action)
    {
        var localization = LocalizationService.Instance;
        var previous = localization.LanguageCode;
        try
        {
            localization.SetLanguage(language);
            action(localization);
        }
        finally
        {
            localization.SetLanguage(previous);
        }
    }
}
