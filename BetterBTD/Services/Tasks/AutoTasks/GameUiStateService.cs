using Btd6.AutoVision;
using BetterBTD.Services.Diagnostics;
using BetterBTD.Core.AutoTasks.Runtime;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Services.Tasks.CaptureAnalysis;

namespace BetterBTD.Services.Tasks.AutoTasks;

public sealed class GameUiStateService : IGameUiStateService
{
    private readonly object _syncRoot = new();
    private GameUiSnapshot? _latest;

    public static GameUiStateService Instance { get; } = new();

    public void ResetStabilizationState()
    {
        lock (_syncRoot)
        {
            _latest = null;
            CaptureVisionSession.Shared.ResetObservation();
        }
    }

    public Task<GameUiSnapshot> CaptureSnapshotAsync(CancellationToken cancellationToken = default)
    {
        lock (_syncRoot)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var vision = CaptureVisionSession.Shared.ObserveLatest(out var info);
            if (vision is null)
            {
                _latest = null;
                return Task.FromResult(new GameUiSnapshot { Summary = "No fresh game frame." });
            }

            if (_latest?.SourceFrameSequence != info.Sequence || !ReferenceEquals(_latest.Vision, vision))
                _latest = Observe(vision, info.Sequence, info.CapturedAt, validUntil: info.ValidUntil);
            ExecutionObservationScope.Current?.Describe(_latest.Summary);
            return Task.FromResult(_latest);
        }
    }

    internal static GameUiSnapshot Observe(VisionSnapshot vision, long sequence, DateTimeOffset capturedAt,
        GameStageStateSnapshot? stageState = null, DateTimeOffset? validUntil = null)
    {
        var state = Classify(vision);
        return new GameUiSnapshot
        {
            Vision = vision,
            ValidUntil = validUntil,
            SourceFrameSequence = sequence,
            CapturedAt = capturedAt,
            State = state,
            StageState = stageState ?? GameStageStateService.FromVision(vision, capturedAt),
            Summary = $"{vision.Status} {vision.PageId} {vision.PopupId}".Trim()
        };
    }

    internal static bool IsBattleMapConfirmation(VisionSnapshot vision) =>
        vision is { Status: "recognized", PageId: "battle", PopupId: "battle_map_confirm" };

    private static GameUiStateId Classify(VisionSnapshot vision)
    {
        if (vision.PopupId is not null)
        {
            return vision.PopupId switch
            {
                "network_error" => GameUiStateId.NetworkUnavailableDialog,
                "coop_intro" or "battle_tutorial" or "golden_bloon_intro" or "monkey_teams_intro" or "chimps_intro" or "deflation_intro" or "impoppable_intro" or
                "half_cash_intro" or "sandbox_intro" or "apopalypse_intro" or "race_intro" => GameUiStateId.StageHint,
                "player_level_up" or "hero_unlock" => GameUiStateId.LevelUp,
                "monkey_unlock" => GameUiStateId.InstaMonkeyReward,
                "freeplay_intro" => GameUiStateId.FreeplayPrompt,
                _ => GameUiStateId.ConfirmDialog
            };
        }

        return vision.PageId switch
        {
            "home" => GameUiStateId.MainMenu,
            "event_race" => GameUiStateId.EventDetails,
            "collection_event" => vision.Controls.Any(c => c.Id == "collect" && c.CanClick)
                ? GameUiStateId.CollectionEventClaimable : GameUiStateId.CollectionEvent,
            "collection_cards" when vision.Controls.Any(c => c.Id == "continue" && c.CanClick) => GameUiStateId.ChestOpened,
            "collection_cards" => vision.Controls.FirstOrDefault(c => c.Id == "cardCount")?.Value.GetInt32() switch
            {
                2 => GameUiStateId.TwoChests,
                3 => GameUiStateId.ThreeChests,
                _ => GameUiStateId.Unknown
            },
            "maps" => vision.Controls.Any(c => c.Id is "closeSearch" or "searchQuery")
                ? GameUiStateId.MapSearch : GameUiStateId.MapGrid,
            "difficulty" => GameUiStateId.DifficultySelect,
            "easy" => GameUiStateId.EasyModeSelect,
            "medium" => GameUiStateId.MediumModeSelect,
            "hard" => GameUiStateId.HardModeSelect,
            "heroes" => GameUiStateId.HeroSelect,
            "battle" => GameUiStateId.InLevel,
            "pause" => GameUiStateId.StageSettings,
            "victory_stats" => GameUiStateId.StageSettlement,
            "victory" => GameUiStateId.Victory,
            "freeplay_stats" or "defeat" => GameUiStateId.Defeat,
            "reward" => GameUiStateId.Reward,
            "monkey_inventory" or "monkey_upgrades" or "welcome" or "review" or "mail" or "bloons_tube" => GameUiStateId.Returnable,
            "loading" => GameUiStateId.Loading,
            _ => GameUiStateId.Unknown
        };
    }
}
