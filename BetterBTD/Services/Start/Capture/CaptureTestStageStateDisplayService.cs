using BetterBTD.Models;
using Btd6.AutoVision;
using System.Text.Json;
using BetterBTD.Models.ScriptExecution;

namespace BetterBTD.Services.Start.Capture;

public sealed class CaptureTestStageStateDisplayService
{
    private static readonly Lazy<CaptureTestStageStateDisplayService> InstanceHolder = new(() => new CaptureTestStageStateDisplayService());

    private CaptureTestStageStateDisplayService()
    {
    }

    public static CaptureTestStageStateDisplayService Instance => InstanceHolder.Value;

    public CaptureTestStageStateDisplayModel Build(
        LocalizationService localizationService,
        bool failed,
        string? failureMessage,
        GameStageStateSnapshot? snapshot,
        double averageReadMilliseconds,
        VisionSnapshot? vision = null)
    {
        ArgumentNullException.ThrowIfNull(localizationService);

        var summaryText = BuildSummaryText(localizationService, failed, failureMessage, averageReadMilliseconds);
        var detailsText = BuildDetailsText(localizationService, snapshot, vision);

        return new CaptureTestStageStateDisplayModel
        {
            SummaryText = summaryText,
            DetailsText = detailsText
        };
    }

    private static string BuildSummaryText(
        LocalizationService localizationService,
        bool failed,
        string? failureMessage,
        double averageReadMilliseconds)
    {
        var stageStateLabel = localizationService.T("CaptureTest.StageState");
        var averageLabel = localizationService.T("CaptureTest.AvgStageState");
        if (failed)
        {
            return $"{stageStateLabel}: {failureMessage ?? localizationService.T("CaptureTest.RecognitionFailed")} | " +
                   $"{averageLabel}: {averageReadMilliseconds:F2} ms";
        }

        return $"{stageStateLabel}: {localizationService.T("CaptureTest.StatusOk")} | {averageLabel}: {averageReadMilliseconds:F2} ms";
    }

    private static string BuildDetailsText(
        LocalizationService localizationService,
        GameStageStateSnapshot? snapshot,
        VisionSnapshot? vision)
    {
        ArgumentNullException.ThrowIfNull(localizationService);
        var shouldDisplayInLevelValues = snapshot?.IsInLevel == true;
        var details = new List<string>
        {
            $"{localizationService.T("CaptureTest.GameUi")}: {vision?.PopupId ?? vision?.PageId ?? vision?.Status ?? localizationService.T("CaptureTest.UnknownValue")}",
            $"{localizationService.T("CaptureTest.InLevel")}: {FormatNullableBool(localizationService, snapshot?.IsInLevel)}"
        };

        if (shouldDisplayInLevelValues)
        {
            details.Add($"{localizationService.T("CaptureTest.Gold")}: {FormatNullableInt(localizationService, snapshot?.Gold)}");
            details.Add($"{localizationService.T("CaptureTest.Round")}: {FormatNullableInt(localizationService, snapshot?.Round)}");
            details.Add($"{localizationService.T("CaptureTest.RightUpgradeVisible")}: {FormatNullableBool(localizationService, snapshot?.RightUpgradePanel.IsVisible)}");
            details.Add($"{localizationService.T("CaptureTest.RightUpgradeLevels")}: {FormatPanelLevels(localizationService, snapshot?.RightUpgradePanel)}");
            details.Add($"{localizationService.T("CaptureTest.LeftUpgradeVisible")}: {FormatNullableBool(localizationService, snapshot?.LeftUpgradePanel.IsVisible)}");
            details.Add($"{localizationService.T("CaptureTest.LeftUpgradeLevels")}: {FormatPanelLevels(localizationService, snapshot?.LeftUpgradePanel)}");
            details.Add($"{localizationService.T("CaptureTest.IsPlacingMonkey")}: {FormatNullableBool(localizationService, snapshot?.IsPlacingMonkey)}");
        }

        return string.Join(" | ", details);
    }

    internal static string DescribeControl(VisionControl control)
    {
        var label = control.InstanceId is null ? control.Id : $"{control.Id} [{control.InstanceId}]";
        return control.Value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null
            ? label : $"{label} {control.Value}";
    }

    private static string FormatPanelLevels(LocalizationService localizationService, GameStageUpgradePanelState? panelState, bool shouldDisplayValue = true)
    {
        ArgumentNullException.ThrowIfNull(localizationService);

        return $"{localizationService.T("CaptureTest.PathTop")}={FormatNullableInt(localizationService, panelState?.TopPathLevel, shouldDisplayValue)}/" +
               $"{localizationService.T("CaptureTest.PathMiddle")}={FormatNullableInt(localizationService, panelState?.MiddlePathLevel, shouldDisplayValue)}/" +
               $"{localizationService.T("CaptureTest.PathBottom")}={FormatNullableInt(localizationService, panelState?.BottomPathLevel, shouldDisplayValue)}";
    }

    private static string FormatNullableBool(LocalizationService localizationService, bool? value, bool shouldDisplayValue = true)
    {
        ArgumentNullException.ThrowIfNull(localizationService);
        if (!shouldDisplayValue)
        {
            return localizationService.T("CaptureTest.UnknownValue");
        }

        if (!value.HasValue)
        {
            return localizationService.T("CaptureTest.UnknownValue");
        }

        return value.Value
            ? localizationService.T("CaptureTest.BoolTrue")
            : localizationService.T("CaptureTest.BoolFalse");
    }

    private static string FormatNullableInt(LocalizationService localizationService, int? value, bool shouldDisplayValue = true)
    {
        ArgumentNullException.ThrowIfNull(localizationService);
        if (!shouldDisplayValue)
        {
            return localizationService.T("CaptureTest.UnknownValue");
        }

        return value?.ToString() ?? localizationService.T("CaptureTest.UnknownValue");
    }
}
