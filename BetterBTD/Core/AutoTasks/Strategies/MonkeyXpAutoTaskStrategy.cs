using BetterBTD.Core.ScriptExecution;
using BetterBTD.Core.AutoTasks.Runtime;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.GameElements;
using BetterBTD.Models.MyScripts;
using BetterBTD.Services.MyScripts;
using BetterBTD.Services.Shell.Localization;
using BetterBTD.Services.Tasks.AutoTasks;

namespace BetterBTD.Core.AutoTasks.Strategies;

public sealed class MonkeyXpAutoTaskStrategy : IAutoTaskStrategy
{
    private const string CurrentMonkey = "MonkeyXp.CurrentMonkey";
    private readonly LoopStageAutoTaskStrategy _stage = new();
    private readonly Func<AutoTaskRuntimeState, string?, CancellationToken, Task<string?>> _visit;
    private readonly Func<string, string> _resolve;

    public MonkeyXpAutoTaskStrategy() : this(MonkeyXpWarehouse.FindNextAsync, ManagedScriptLibraryService.Instance.ResolveMonkeyXpScript) { }

    internal MonkeyXpAutoTaskStrategy(Func<AutoTaskRuntimeState, string?, CancellationToken, Task<string?>> visit,
        Func<string, string> resolve)
    {
        _visit = visit;
        _resolve = resolve;
    }

    public AutoTaskKind Kind => AutoTaskKind.MonkeyXp;

    public async Task<AutoTaskDecision> DecideNextAsync(AutoTaskRuntimeState state, GameUiSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var home = snapshot.State == GameUiStateId.MainMenu;
        var finished = state.TryGetProperty<LoopStageScriptRunState>(LoopStageAutoTaskStateKeys.ScriptRunState,
            out var run) && run == LoopStageScriptRunState.FinishedCurrentStage;
        var configured = state.TryGetProperty<LoopStageAutoTaskScriptContext>(
            LoopStageAutoTaskStateKeys.ResolvedScriptContext, out _);

        if (configured && !(home && (finished || state.HasPendingScriptOutcome)))
            return await _stage.DecideNextAsync(state, snapshot, cancellationToken).ConfigureAwait(false);

        if (!configured && snapshot.State == GameUiStateId.Unknown && snapshot.SourceFrameSequence > 0)
            return AutoTaskDecision.Wait(Text("Home"), 250);
        if (!home || snapshot.Vision?.PopupId is not null)
            return AutoTaskDecision.Navigate(Text("Home"), AutoTaskPhase.PreparingStage);
        if (!GameUiActionExecutor.IsFrameAfterLastInput(state, snapshot))
            return AutoTaskDecision.Wait(Text("Home"), 250);

        state.ClearPendingScriptOutcome();
        state.ClearActiveScript();
        state.TryGetProperty<string>(CurrentMonkey, out var previous);
        var id = await _visit(state, previous, cancellationToken).ConfigureAwait(false);
        if (id is null)
            return AutoTaskDecision.Complete(Text("Done"));

        var path = state.Request.BoundScriptPaths is { } bindings
            ? bindings.GetValueOrDefault(ManagedScriptSlotIdFactory.CreateMonkeyXpSlotId(id)) ?? MonkeyXpCatalog.ScriptPath(id)
            : _resolve(id);
        if (!File.Exists(path))
            return AutoTaskDecision.Fail(Text("Invalid"));
        var document = ScriptDocumentService.Instance.LoadCompatible(path).Document;
        var metadata = document.Metadata;
        var map = Enum.Parse<GameMapType>(MonkeyXpCatalog.MapId(id));
        if (metadata.Map != map.ToString() || metadata.Difficulty != nameof(StageDifficulty.Easy) ||
            metadata.Mode != nameof(StageMode.Standard) || metadata.Hero != nameof(HeroType.Quincy))
            return AutoTaskDecision.Fail(Text("Invalid"));

        // Some locked towers have no default hotkey. Check only the selected script.
        var missing = ScriptKeyBindingPreflightValidator.Validate(
            ScriptTaskFlowService.Instance.Build(document, path), ConfigurationService.Instance.Current.KeyBindings);
        if (missing.Count > 0)
        {
            var keys = string.Join(", ", missing.Select(issue => LocalizationService.Instance.T(issue.LocalizationKey)));
            return AutoTaskDecision.Fail($"{LocalizationService.Instance.T("Tasks.Dialog.MissingKeyBindings.Title")} – {keys}");
        }

        state.SetProperty(CurrentMonkey, id);
        state.SetProperty(LoopStageAutoTaskStateKeys.ResolvedScriptContext, new LoopStageAutoTaskScriptContext
        {
            Category = BlackBorderMapCategory.Beginner,
            Target = new StageEntryTarget { Map = map, Difficulty = StageDifficulty.Easy, Mode = StageMode.Standard },
            Hero = HeroType.Quincy,
            FilePath = path,
            FreeplayBoundaryIndex = -1
        });
        state.SetProperty(LoopStageAutoTaskStateKeys.HeroSelected, false);
        state.SetProperty(LoopStageAutoTaskStateKeys.ScriptRunState, LoopStageScriptRunState.NotStarted);
        // The runner sees home on both sides of the warehouse visit. Mark navigation
        // now so its first fresh frame starts a new timeout before we click Play.
        var name = GameElementCatalog.GetMonkeyTowerDisplayName(Enum.Parse<MonkeyTowerType>(id));
        return AutoTaskDecision.Wait(string.Format(Text("Ready"), name), 300, AutoTaskPhase.NavigatingToStage);
    }

    private static string Text(string key) => LocalizationService.Instance.T("Tasks.MonkeyXp." + key);
}
