using System.Collections.ObjectModel;
using BetterBTD.Models.GameElements;
using BetterBTD.Models.MyScripts;

namespace BetterBTD.ViewModels;

public sealed record TaskScriptChoiceViewModel(string ScriptId, string DisplayText, bool HasIssue);

internal static class TaskScriptBindingHelper
{
    public static Dictionary<GameMapType, IReadOnlyList<ManagedScriptAssetEntry>> IndexScriptsByMap(
        IReadOnlyList<ManagedScriptAssetEntry> scripts)
    {
        return scripts
            .GroupBy(script => script.Map)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<ManagedScriptAssetEntry>)group.ToList());
    }

    public static ObservableCollection<TaskScriptChoiceViewModel> BuildMapScriptChoices(
        IReadOnlyDictionary<GameMapType, IReadOnlyList<ManagedScriptAssetEntry>> scriptsByMap,
        GameMapType? map,
        string preferredTag,
        string boundScriptId,
        bool isBrokenBinding,
        LocalizationService localizationService)
    {
        var candidates = map is not null && scriptsByMap.TryGetValue(map.Value, out var mapScripts)
            ? mapScripts
            : [];

        var choices = new ObservableCollection<TaskScriptChoiceViewModel>
        {
            new(string.Empty, localizationService.T("Tasks.CollectionBinding.Unconfigured"), false)
        };

        foreach (var script in candidates
                     .OrderByDescending(script => IsRecommendedForTag(script, preferredTag))
                     .ThenBy(script => script.HasMissingFile || script.HasMetadataIssue)
                     .ThenBy(script => script.DisplayName, StringComparer.CurrentCultureIgnoreCase))
        {
            var hasIssue = script.HasMissingFile || script.HasMetadataIssue;
            var metadata = string.Join(
                " / ",
                GameElementCatalog.GetMapDisplayName(script.Map),
                GameElementCatalog.GetHeroDisplayName(script.Hero));
            var issueSuffix = hasIssue
                ? $" - {localizationService.T("Tasks.CollectionBinding.NeedsAttention")}"
                : string.Empty;
            choices.Add(new TaskScriptChoiceViewModel(
                script.ScriptId,
                $"{script.DisplayName} ({metadata}){issueSuffix}",
                hasIssue));
        }

        AppendMissingBindingChoiceIfNeeded(choices, candidates, boundScriptId, isBrokenBinding, localizationService);
        return choices;
    }

    public static ObservableCollection<TaskScriptChoiceViewModel> BuildBlackBorderScriptChoices(
        IReadOnlyDictionary<GameMapType, IReadOnlyList<ManagedScriptAssetEntry>> scriptsByMap,
        GameMapType map,
        StageDifficulty difficulty,
        StageMode mode,
        string boundScriptId,
        bool isBrokenBinding,
        LocalizationService localizationService)
    {
        var candidates = scriptsByMap.TryGetValue(map, out var mapScripts)
            ? mapScripts
            : [];

        var choices = new ObservableCollection<TaskScriptChoiceViewModel>
        {
            new(string.Empty, localizationService.T("Tasks.CollectionBinding.Unconfigured"), false)
        };

        foreach (var script in candidates
                     .OrderByDescending(script => GetBlackBorderMatchRank(script, difficulty, mode))
                     .ThenBy(script => script.DisplayName, StringComparer.CurrentCultureIgnoreCase))
        {
            var hasIssue = script.HasMissingFile || script.HasMetadataIssue;
            var metadata = string.Join(
                " / ",
                GameElementCatalog.GetStageDifficultyDisplayName(script.Difficulty),
                GameElementCatalog.GetStageModeDisplayName(script.Mode),
                GameElementCatalog.GetHeroDisplayName(script.Hero));
            var issueSuffix = hasIssue
                ? $" - {localizationService.T("Tasks.CollectionBinding.NeedsAttention")}"
                : string.Empty;
            choices.Add(new TaskScriptChoiceViewModel(
                script.ScriptId,
                $"{script.DisplayName} ({metadata}){issueSuffix}",
                hasIssue));
        }

        AppendMissingBindingChoiceIfNeeded(choices, candidates, boundScriptId, isBrokenBinding, localizationService);
        return choices;
    }

    public static TaskScriptChoiceViewModel SelectChoice(
        ObservableCollection<TaskScriptChoiceViewModel> choices,
        string scriptId)
    {
        return choices.FirstOrDefault(choice => string.Equals(
                   choice.ScriptId,
                   scriptId,
                   StringComparison.OrdinalIgnoreCase))
               ?? choices[0];
    }

    private static bool IsRecommendedForTag(ManagedScriptAssetEntry script, string preferredTag)
    {
        return !script.HasMissingFile &&
               !script.HasMetadataIssue &&
               script.Tags.Contains(preferredTag, StringComparer.OrdinalIgnoreCase);
    }

    private static int GetBlackBorderMatchRank(
        ManagedScriptAssetEntry script,
        StageDifficulty difficulty,
        StageMode mode)
    {
        var isHealthy = !script.HasMissingFile && !script.HasMetadataIssue;
        var isStageMatch = script.Difficulty == difficulty && script.Mode == mode;
        var hasBlackBorderTag = script.Tags.Contains("black-border", StringComparer.OrdinalIgnoreCase);

        if (isHealthy && isStageMatch && hasBlackBorderTag)
        {
            return 4;
        }

        if (isHealthy && isStageMatch)
        {
            return 3;
        }

        if (isHealthy && hasBlackBorderTag)
        {
            return 2;
        }

        if (isHealthy)
        {
            return 1;
        }

        return 0;
    }

    private static void AppendMissingBindingChoiceIfNeeded(
        ObservableCollection<TaskScriptChoiceViewModel> choices,
        IReadOnlyList<ManagedScriptAssetEntry> candidates,
        string boundScriptId,
        bool isBrokenBinding,
        LocalizationService localizationService)
    {
        if (string.IsNullOrWhiteSpace(boundScriptId))
        {
            return;
        }

        var missingFromCandidates = candidates.All(script =>
            !string.Equals(script.ScriptId, boundScriptId, StringComparison.OrdinalIgnoreCase));
        if ((isBrokenBinding || missingFromCandidates) &&
            choices.All(choice => !string.Equals(choice.ScriptId, boundScriptId, StringComparison.OrdinalIgnoreCase)))
        {
            choices.Insert(1, new TaskScriptChoiceViewModel(
                boundScriptId,
                localizationService.T("Tasks.CollectionBinding.MissingScript"),
                true));
        }
    }
}
