using System.IO;
using System.Text.Json;
using Btd6.AutoVision;
using BetterBTD.Core.AutoTasks.Runtime;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.GameElements;
using BetterBTD.Models.MyScripts;
using BetterBTD.Services.MyScripts;
using BetterBTD.Services.Tasks.AutoTasks;

namespace BetterBTD.Core.AutoTasks.Strategies;

internal sealed class CollectionAutoTaskStrategy : IAutoTaskStrategy
{
    internal const string HeroSelected = "Collection.HeroSelected";
    internal const string StageKey = "Collection.Stage";
    internal sealed record Stage(StageEntryTarget Target, HeroType Hero, AutoTaskScriptQuery Query)
    {
        public bool Started { get; set; }
    }

    public AutoTaskKind Kind => AutoTaskKind.Collection;

    // The event's Play button can open an already filtered list. The gift on the
    // actual expert card is required even when the search query is populated.
    internal static VisionControl? FindBonusMap(GameUiSnapshot snapshot, out GameMapType map)
    {
        map = default;
        if (snapshot.State != GameUiStateId.MapSearch ||
            snapshot.Vision is not { Status: "recognized", PageId: "maps", PopupId: null } vision)
            return null;

        VisionControl? result = null;
        foreach (var card in vision.Controls.Where(c => c.Id == "map" && c.CanClick))
        {
            if (card.Value.ValueKind != JsonValueKind.Object ||
                !card.Value.TryGetProperty("collectionBonus", out var bonus) || bonus.ValueKind != JsonValueKind.True)
                continue;
            if (!VisionGameElements.TryGetMap(card.InstanceId, out var candidate))
                return null;
            if (!GameElementCatalog.Maps.Any(m => m.Type == candidate && m.Tier == MapDifficultyTier.Expert))
                continue;
            if (result is not null || !card.Value.TryGetProperty("tier", out var tier) ||
                tier.ValueKind != JsonValueKind.String || !tier.ValueEquals("Expert"))
                return null;
            result = card;
            map = candidate;
        }
        return result;
    }

    public async Task<AutoTaskDecision> DecideNextAsync(AutoTaskRuntimeState state, GameUiSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!GameUiActionExecutor.IsFrameAfterLastInput(state, snapshot) ||
            snapshot.State is GameUiStateId.Unknown or GameUiStateId.Loading)
            return AutoTaskDecision.Wait("Waiting for a fresh collection frame.", 200);

        if (state.HasPendingScriptOutcome)
        {
            state.ClearPendingScriptOutcome();
            state.ClearActiveScript();
        }

        if (snapshot.State == GameUiStateId.MainMenu && state.Request.MaxRuns > 0 &&
            state.CompletedStageCount >= state.Request.MaxRuns)
            return AutoTaskDecision.Complete("Collection target reached.");

        state.TryGetProperty<Stage>(StageKey, out var stage);
        if (snapshot.State == GameUiStateId.InLevel)
        {
            if (stage is null)
                return AutoTaskDecision.Fail("No collection stage selected.", messageKey: "Error.AutoTask.Collection.InvalidScript");
            if (stage.Started)
                return AutoTaskDecision.Wait("Waiting for the collection result.", 500, AutoTaskPhase.SettlingResult);
            stage.Started = true;
            return AutoTaskDecision.StartScript(stage.Query, "Run the selected collection script.", AutoTaskPhase.ExecutingScript);
        }

        if (snapshot.State is GameUiStateId.MainMenu or GameUiStateId.MapGrid or
            GameUiStateId.CollectionEvent or GameUiStateId.CollectionEventClaimable or
            GameUiStateId.TwoChests or GameUiStateId.ThreeChests or GameUiStateId.ChestOpened ||
            snapshot.State == GameUiStateId.MapSearch && stage?.Started == true)
        {
            state.RemoveProperty(StageKey);
            state.RemoveProperty(HeroSelected);
            stage = null;
        }

        if (FindBonusMap(snapshot, out var map) is not null && stage?.Target.Map != map)
        {
            if (!ManagedScriptCollectionModeCatalog.TryNormalizeKey(state.Request.VariantKey, out var variant))
                return AutoTaskDecision.Fail("Invalid collection variant.", messageKey: "Error.AutoTask.Collection.InvalidScript");

            var slot = ManagedScriptSlotIdFactory.CreateCollectionSlotId(variant, map);
            var resolution = await ManagedAutoTaskScriptResolver.Instance.ResolveAsync(new AutoTaskScriptQuery
            {
                Kind = Kind, VariantKey = variant, SlotId = slot, RequiredTags = ["collection"]
            }, state, cancellationToken).ConfigureAwait(false);
            if (!resolution.IsResolved || !File.Exists(resolution.FilePath))
                return AutoTaskDecision.Fail($"Missing collection script for {slot}.",
                    messageKey: "Error.AutoTask.Collection.ScriptNotBound",
                    messageArguments: [GameElementCatalog.GetMapDisplayName(map), variant]);

            var metadata = ScriptDocumentService.Instance.LoadCompatible(resolution.FilePath).Document.Metadata;
            if (!Enum.TryParse<GameMapType>(metadata.Map, true, out var scriptMap) || scriptMap != map ||
                !Enum.TryParse<StageDifficulty>(metadata.Difficulty, true, out var difficulty) || !Enum.IsDefined(difficulty) ||
                !Enum.TryParse<StageMode>(metadata.Mode, true, out var mode) || !Enum.IsDefined(mode) ||
                !Enum.TryParse<HeroType>(metadata.Hero, true, out var hero) || !Enum.IsDefined(hero))
                return AutoTaskDecision.Fail($"Invalid collection script metadata for {slot}.",
                    messageKey: "Error.AutoTask.Collection.InvalidScript");

            var target = new StageEntryTarget { Map = map, Difficulty = difficulty, Mode = mode };
            state.SetProperty(StageKey, new Stage(target, hero, new AutoTaskScriptQuery
            {
                Kind = Kind, VariantKey = variant, SlotId = slot, RequiredTags = ["collection"],
                StageTarget = target, PreferredFilePath = resolution.FilePath
            }));
            state.RemoveProperty(HeroSelected);
        }

        return AutoTaskDecision.Navigate("Advance collection navigation.", stage?.Started == true
            ? AutoTaskPhase.AdvancingObjective : AutoTaskPhase.NavigatingToStage);
    }
}
