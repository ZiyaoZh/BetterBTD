using System.Text.Json;
using Btd6.AutoVision;
using BetterBTD.Services.Shell.Localization;
using BetterBTD.Core.AutoTasks.Runtime;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.GameElements;
using BetterBTD.Models.MyScripts;
using BetterBTD.Services.MyScripts;
using BetterBTD.Services.Tasks.AutoTasks;

namespace BetterBTD.Core.AutoTasks.Strategies;

public sealed class BlackBorderAutoTaskStrategy : IAutoTaskStrategy
{
    private const int DefaultWaitDelayMs = 500;

    private readonly ManagedScriptLibraryService _library;

    public BlackBorderAutoTaskStrategy() : this(ManagedScriptLibraryService.Instance) { }

    internal BlackBorderAutoTaskStrategy(ManagedScriptLibraryService library) => _library = library;

    public AutoTaskKind Kind => AutoTaskKind.BlackBorder;

    public Task<AutoTaskDecision> DecideNextAsync(AutoTaskRuntimeState state, GameUiSnapshot snapshot,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Decide(state, snapshot, cancellationToken));

    private AutoTaskDecision Decide(AutoTaskRuntimeState state, GameUiSnapshot snapshot, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!state.TryGetProperty<BlackBorderScan>(BlackBorderAutoTaskStateKeys.Scan, out var scan))
        {
            var (category, code) = ParseScope(state.Request);
            var maps = BlackBorderTaskCatalog.GetMapsByCategory(category)
                .Where(m => code == "__all__" || m.Type.ToString().Equals(code, StringComparison.OrdinalIgnoreCase))
                .Select(m => m.Type).ToHashSet();
            if (maps.Count == 0) return AutoTaskDecision.Fail(Text("Incomplete"), messageKey: "Error.AutoTask.BlackBorder.Incomplete");
            scan = new BlackBorderScan { Category = category, Remaining = maps };
            state.SetProperty(BlackBorderAutoTaskStateKeys.Scan, scan);
        }

        scan.Action = null;
        if (scan.Remaining.Count == 0 && snapshot.State == GameUiStateId.MainMenu)
            return AutoTaskDecision.Complete(Text("Summary", scan.Confirmed, scan.LockedMaps.Count,
                scan.LockedModes.Count, scan.MissingScripts.Count, scan.Unconfirmed.Count));

        if (state.HasPendingScriptOutcome)
            return DecideAfterScriptExecution(state, snapshot);

        var vision = snapshot.Vision;
        if (snapshot.State == GameUiStateId.MapGrid && vision is { Status: "recognized", PopupId: null } &&
            GameUiActionExecutor.IsFrameAfterLastInput(state, snapshot))
        {
            ClearTarget(state);
            return ScanPage(state, snapshot, vision, scan, token);
        }

        scan.Observation = null;
        if (snapshot.State == GameUiStateId.InLevel)
            return TryBuildStartScriptDecision(state);

        if (state.TryGetProperty<BlackBorderAutoTaskScriptContext>(
                BlackBorderAutoTaskStateKeys.ResolvedScriptContext, out var context))
        {
            var target = context.Target;
            if (vision is { Status: "recognized", PageId: "maps", PopupId: "map_locked_notice" } &&
                GameUiActionExecutor.IsFrameAfterLastInput(state, snapshot))
            {
                scan.LockedMaps.Add(target.Map);
                ClearTarget(state);
            }
            else if (snapshot.State == GameUiStateId.MainMenu)
                ClearTarget(state);
            else if (vision is { Status: "recognized", PopupId: null } &&
                     vision.PageId == target.Difficulty.ToString().ToLowerInvariant() &&
                     vision.Controls.Any(c => c.Id == VisionGameElements.ModeId(target.Mode) && c.Availability == "locked"))
            {
                scan.LockedModes.Add(Slot(target));
                ClearTarget(state);
            }
        }
        return AutoTaskDecision.Navigate(Text("Scan", scan.Remaining.Count));
    }

    private static void ClearTarget(AutoTaskRuntimeState state)
    {
        state.ClearActiveScript();
        state.RemoveProperty(BlackBorderAutoTaskStateKeys.ResolvedScriptContext);
        state.SetProperty(BlackBorderAutoTaskStateKeys.HeroSelected, false);
        SetScriptRunState(state, BlackBorderAutoTaskScriptRunState.NotStarted);
    }

    private static string Text(string key, params object[] args) =>
        string.Format(LocalizationService.Instance.T("Tasks.BlackBorderScan." + key), args);

    private static string Slot(StageEntryTarget target) =>
        ManagedScriptSlotIdFactory.CreateBlackBorderSlotId(target.Map, target.Difficulty, target.Mode);

    private AutoTaskDecision ScanPage(AutoTaskRuntimeState state, GameUiSnapshot snapshot, VisionSnapshot vision,
        BlackBorderScan scan, CancellationToken token)
    {
        AutoTaskDecision Wait() => AutoTaskDecision.Wait(Text("Stable"), 200);
        var cards = vision.Controls.Where(c => c.Id == "map").OrderBy(c => c.Bounds.Y).ThenBy(c => c.Bounds.X).ToArray();
        var maps = new Dictionary<GameMapType, VisionControl>();
        foreach (var card in cards)
        {
            if (!VisionGameElements.TryGetMap(card.InstanceId, out var map) || !maps.TryAdd(map, card) ||
                (card.Availability != "locked" && (!card.CanClick || card.Value.ValueKind != JsonValueKind.Object ||
                 !card.Value.TryGetProperty("medals", out var medals) || medals.ValueKind != JsonValueKind.Array)))
            {
                scan.Observation = null;
                return Wait();
            }
        }
        if (snapshot.SourceFrameSequence <= scan.Sequence) return Wait();
        scan.Sequence = snapshot.SourceFrameSequence;
        if (maps.Count == 0)
        {
            scan.Observation = null;
            return Wait();
        }
        var page = string.Join("|", maps.Keys);
        var observation = string.Join("|", cards.Select(c => $"{c.InstanceId}:{c.Availability}:{c.Value}"));
        if (scan.Observation != observation)
        {
            scan.Observation = observation;
            return Wait();
        }

        var tiers = maps.Keys.Select(InferCategoryFromMap).Distinct().ToArray();
        if (tiers.Length != 1) return Wait();
        if (tiers[0] != scan.Category)
        {
            scan.Action = scan.Category.ToString().ToLowerInvariant();
            return AutoTaskDecision.Navigate(Text("Scan", scan.Remaining.Count));
        }

        if (page != scan.LastPage)
        {
            if (!scan.Pages.Add(page)) return AutoTaskDecision.Fail(Text("Incomplete"), messageKey: "Error.AutoTask.BlackBorder.Incomplete");
            scan.LastPage = page;
            scan.Progress++;
        }

        if (scan.Verify is { } previous && maps.TryGetValue(previous.Map, out var played))
        {
            if (played.Availability == "locked") return Wait();
            if (VisionGameElements.HasMedal(played, previous.Difficulty, previous.Mode))
                scan.Confirmed++;
            else if (scan.Attempts[Slot(previous)] >= 2)
                scan.Unconfirmed.Add(Slot(previous));
            scan.Verify = null;
            // Pages crossed while relocating the played map still need their own scan.
            scan.Pages.Clear();
            scan.Pages.Add(page);
            scan.Progress++;
        }

        if (scan.Verify is null)
        {
            foreach (var (map, card) in maps)
            {
                token.ThrowIfCancellationRequested();
                if (!scan.Remaining.Contains(map)) continue;
                if (card.Availability == "locked" || scan.LockedMaps.Contains(map))
                    scan.LockedMaps.Add(map);
                else if (SelectStage(state, scan, map, card, token) is { } decision)
                    return decision;

                scan.Remaining.Remove(map);
                scan.Progress++;
            }
        }

        scan.Action = scan.Remaining.Count == 0 ? "back" : "nextPage";
        return AutoTaskDecision.Navigate(Text("Scan", scan.Remaining.Count));
    }

    private AutoTaskDecision? SelectStage(AutoTaskRuntimeState state, BlackBorderScan scan, GameMapType map,
        VisionControl card, CancellationToken token)
    {
        foreach (var difficulty in BlackBorderTaskCatalog.Difficulties)
        foreach (var mode in BlackBorderTaskCatalog.GetModesForDifficulty(difficulty))
        {
            if (VisionGameElements.HasMedal(card, difficulty, mode)) continue;
            token.ThrowIfCancellationRequested();
            var target = new StageEntryTarget { Map = map, Difficulty = difficulty, Mode = mode };
            var slot = Slot(target);
            if (scan.LockedModes.Contains(slot) || scan.Unconfirmed.Contains(slot)) continue;
            scan.Bindings ??= state.Request.BoundScriptPaths ?? _library.GetTaskBindingSnapshot(Kind).Slots
                .Where(s => s.BoundScript is { HasMissingFile: false })
                .ToDictionary(s => s.Definition.SlotId, s => s.BoundScript?.StoredFilePath ?? string.Empty,
                    StringComparer.OrdinalIgnoreCase);
            if (!scan.Bindings.TryGetValue(slot, out var path) || !File.Exists(path))
            {
                scan.MissingScripts.Add(slot);
                continue;
            }

            var document = ScriptDocumentService.Instance.LoadCompatible(path).Document;
            state.SetProperty(BlackBorderAutoTaskStateKeys.ResolvedScriptContext, new BlackBorderAutoTaskScriptContext
            {
                Category = scan.Category,
                Target = target,
                Hero = ParseEnum(document.Metadata.Hero, HeroType.Quincy),
                FilePath = path
            });
            return AutoTaskDecision.Navigate(Text("Select", map, difficulty, mode));
        }
        return null;
    }

    private static AutoTaskDecision TryBuildStartScriptDecision(AutoTaskRuntimeState state)
    {
        if (!state.TryGetProperty<BlackBorderAutoTaskScriptContext>(
                BlackBorderAutoTaskStateKeys.ResolvedScriptContext,
                out var context))
        {
            return AutoTaskDecision.Navigate(
                "No black border script is loaded for the current stage. Exit the stage.",
                AutoTaskPhase.AdvancingObjective);
        }

        var runState = GetScriptRunState(state);
        if (runState == BlackBorderAutoTaskScriptRunState.Running)
        {
            return AutoTaskDecision.Wait(
                "Black border script is already running for the current stage.",
                DefaultWaitDelayMs,
                AutoTaskPhase.ExecutingScript);
        }

        if (runState == BlackBorderAutoTaskScriptRunState.FinishedCurrentStage)
        {
            return AutoTaskDecision.Wait(
                "Black border script already finished for the current stage. Waiting for the result flow.",
                DefaultWaitDelayMs,
                AutoTaskPhase.SettlingResult);
        }

        if (state.TryGetProperty<BlackBorderScan>(BlackBorderAutoTaskStateKeys.Scan, out var scan))
        {
            var slot = Slot(context.Target);
            scan.Attempts[slot] = scan.Attempts.GetValueOrDefault(slot) + 1;
            scan.Verify = context.Target;
            scan.Pages.Clear();
            scan.LastPage = null;
        }
        SetScriptRunState(state, BlackBorderAutoTaskScriptRunState.Running);
        return AutoTaskDecision.StartScript(
            new AutoTaskScriptQuery
            {
                Kind = AutoTaskKind.BlackBorder,
                StageTarget = context.Target,
                PreferredFilePath = context.FilePath,
                SlotId = ManagedScriptSlotIdFactory.CreateBlackBorderSlotId(
                    context.Target.Map,
                    context.Target.Difficulty,
                    context.Target.Mode),
                RequiredTags = ["black-border"],
                Description = "Resolve the preloaded black border script for execution."
            },
            "Black border stage entry completed. Start the resolved script.",
            AutoTaskPhase.ExecutingScript);
    }

    private static AutoTaskDecision DecideAfterScriptExecution(
        AutoTaskRuntimeState state,
        GameUiSnapshot snapshot)
    {
        state.ClearPendingScriptOutcome();
        state.ClearActiveScript();
        SetScriptRunState(state, BlackBorderAutoTaskScriptRunState.FinishedCurrentStage);

        return snapshot.State switch
        {
            GameUiStateId.InLevel or GameUiStateId.Loading => AutoTaskDecision.Wait(
                "Black border script already finished for the current stage. Waiting for the result UI.",
                DefaultWaitDelayMs,
                AutoTaskPhase.SettlingResult),
            _ => AutoTaskDecision.Navigate(
                "Black border script completed. Continue the result flow.",
                AutoTaskPhase.AdvancingObjective)
        };
    }

    private static (BlackBorderMapCategory Category, string SelectedMapCode) ParseScope(AutoTaskRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var category = ParseEnum(GetScopeValue(request.VariantKey, "category"), InferCategoryFromMap(request.StageTarget.Map));
        var mapCode = GetScopeValue(request.VariantKey, "map");
        return (category, string.IsNullOrWhiteSpace(mapCode) ? "__all__" : mapCode);
    }

    private static string GetScopeValue(string variantKey, string key)
    {
        if (string.IsNullOrWhiteSpace(variantKey) || string.IsNullOrWhiteSpace(key))
        {
            return string.Empty;
        }

        foreach (var segment in variantKey.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var pair = segment.Split('=', 2, StringSplitOptions.TrimEntries);
            if (pair.Length == 2 && string.Equals(pair[0], key, StringComparison.OrdinalIgnoreCase))
            {
                return pair[1];
            }
        }

        return string.Empty;
    }

    private static BlackBorderMapCategory InferCategoryFromMap(GameMapType map)
    {
        var definition = GameElementCatalog.Maps.FirstOrDefault(item => item.Type == map);
        return definition?.Tier switch
        {
            MapDifficultyTier.Beginner => BlackBorderMapCategory.Beginner,
            MapDifficultyTier.Intermediate => BlackBorderMapCategory.Intermediate,
            MapDifficultyTier.Advanced => BlackBorderMapCategory.Advanced,
            MapDifficultyTier.Expert => BlackBorderMapCategory.Expert,
            _ => BlackBorderMapCategory.Beginner
        };
    }

    private static TEnum ParseEnum<TEnum>(string? value, TEnum fallback)
        where TEnum : struct, Enum
    {
        return Enum.TryParse<TEnum>(value, ignoreCase: true, out var parsed)
            ? parsed
            : fallback;
    }

    private static BlackBorderAutoTaskScriptRunState GetScriptRunState(AutoTaskRuntimeState state)
    {
        return state.TryGetProperty<BlackBorderAutoTaskScriptRunState>(
            BlackBorderAutoTaskStateKeys.ScriptRunState,
            out var runState)
            ? runState
            : BlackBorderAutoTaskScriptRunState.NotStarted;
    }

    private static void SetScriptRunState(
        AutoTaskRuntimeState state,
        BlackBorderAutoTaskScriptRunState runState)
    {
        state.SetProperty(BlackBorderAutoTaskStateKeys.ScriptRunState, runState);
    }
}
