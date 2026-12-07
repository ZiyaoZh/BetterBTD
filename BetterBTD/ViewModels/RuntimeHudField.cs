using System.Globalization;
using System.Text.Json;
using BetterBTD.Models.AutoTasks;

namespace BetterBTD.ViewModels;

public sealed record RuntimeHudField(string Label, string Value)
{
    private const string MissingValue = "—";

    internal static IReadOnlyList<RuntimeHudField> FromSnapshot(
        LocalizationService localization,
        GameUiSnapshot? snapshot,
        out string pageLabel)
    {
        var vision = snapshot?.Vision;
        var root = vision?.Status switch
        {
            "transitioning" => localization.T("Tasks.Runtime.Transitioning"),
            "loading" => LocalizeVisionId(localization, "Page", "loading"),
            "recognized" when vision.PageId is { } page => LocalizeVisionId(localization, "Page", page),
            _ => LocalizeUiState(localization, snapshot?.State ?? GameUiStateId.Unknown)
        };
        if (vision is { Status: "recognized", PopupId: { } popup })
        {
            root += " › " + LocalizeVisionId(localization, "Page", popup);
        }

        pageLabel = root;
        var isBattle = snapshot?.State == GameUiStateId.InLevel &&
            (vision is null || vision is { Status: "recognized", PageId: "battle", PopupId: null });
        var battle = isBattle ? snapshot : null;
        var controls = battle?.Vision?.Controls;
        var stage = battle?.StageState;
        var lives = ReadNumber(controls?.FirstOrDefault(c => c.Id == "lives")?.Value);
        var roundValue = controls?.FirstOrDefault(c => c.Id == "round")?.Value;
        var roundText = FormatValue(stage?.Round);
        if (stage?.Round is not null && roundValue is { ValueKind: JsonValueKind.Object } round &&
            round.TryGetProperty("total", out var total) && ReadNumber(total) is { } roundLimit)
        {
            roundText += " / " + FormatValue(roundLimit);
        }

        var left = stage?.LeftUpgradePanel;
        var right = stage?.RightUpgradePanel;
        var panel = left?.IsVisible == true ? left : right?.IsVisible == true ? right : null;
        var side = left?.IsVisible == true ? "Left" : right?.IsVisible == true ? "Right" :
            left?.IsVisible == false && right?.IsVisible == false ? "Closed" : null;
        var paths = panel is null ? MissingValue :
            $"{FormatValue(panel.TopPathLevel)} / {FormatValue(panel.MiddlePathLevel)} / {FormatValue(panel.BottomPathLevel)}";
        var hero = controls?.FirstOrDefault(c => c.Id == "heroLevel");
        return
        [
            new(localization.T("Tasks.Runtime.Status.UiState"), pageLabel),
            new(localization.T("Tasks.Runtime.Lives"), FormatValue(lives)),
            new(localization.T("Tasks.Runtime.Status.Gold"), FormatValue(stage?.Gold)),
            new(localization.T("Tasks.Runtime.Status.Round"), roundText),
            new(localization.T("Tasks.Runtime.Panel"), side is null ? MissingValue : localization.T($"Tasks.Runtime.{side}")),
            hero is null ? new(localization.T("Tasks.Runtime.Paths"), paths) :
                new(localization.T("Tasks.Runtime.HeroLevel"), FormatValue(ReadNumber(hero.Value)))
        ];
    }

    private static string LocalizeUiState(LocalizationService localization, GameUiStateId state)
    {
        var key = $"CaptureTest.GameUiState.{state}";
        var value = localization.T(key);
        return value == key ? state.ToString() : value;
    }

    internal static string LocalizeVisionId(LocalizationService localization, string kind, string id)
    {
        var key = $"Tasks.Runtime.{kind}.{id}";
        var label = localization.T(key);
        return label == key ? id : label;
    }

    private static long? ReadNumber(JsonElement? value) =>
        value is { ValueKind: JsonValueKind.Number } number && number.TryGetInt64(out var result) ? result : null;

    private static string FormatValue(long? value) => value?.ToString(CultureInfo.InvariantCulture) ?? MissingValue;
}
