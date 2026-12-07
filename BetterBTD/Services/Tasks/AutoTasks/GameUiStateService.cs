using Btd6.AutoVision;
using BetterBTD.Services.Diagnostics;
using BetterBTD.Core.AutoTasks.Runtime;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Services.Start.Capture;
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
            AutoVisionFrames.ResetObservation();
        }
    }

    public Task<GameUiSnapshot> CaptureSnapshotAsync(CancellationToken cancellationToken = default)
    {
        lock (_syncRoot)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!GameCaptureService.Instance.TryReadFrame(_latest?.SourceFrameSequence, out var frame, out var sequence, out var capturedAt))
            {
                ExecutionObservationScope.Current?.FrameUnavailable();
                AutoVisionFrames.ResetObservation();
                _latest = null;
                return Task.FromResult(new GameUiSnapshot { Summary = "No fresh game frame." });
            }

            using (frame)
            {
                var debug = ExecutionObservationScope.Current;
                if (frame is null)
                {
                    ArgumentNullException.ThrowIfNull(_latest);
                    debug?.Describe(_latest.Summary);
                    return Task.FromResult(_latest);
                }

                debug?.Capture(frame, sequence, capturedAt);
                var vision = AutoVisionFrames.Observe(frame, sequence);
                _latest = Observe(vision, sequence, capturedAt);
                debug?.Describe(_latest.Summary);
                return Task.FromResult(_latest);
            }
        }
    }

    internal static GameUiSnapshot Observe(VisionSnapshot vision, long sequence, DateTimeOffset capturedAt)
    {
        var state = Classify(vision);
        return new GameUiSnapshot
        {
            Vision = vision,
            SourceFrameSequence = sequence,
            CapturedAt = capturedAt,
            State = state,
            Confidence = state == GameUiStateId.Unknown ? 0 : 1,
            StageState = GameStageStateService.FromVision(vision, capturedAt),
            Summary = $"{vision.Status} {vision.PageId} {vision.PopupId}".Trim()
        };
    }

    private static GameUiStateId Classify(VisionSnapshot vision)
    {
        if (vision.PopupId is not null)
        {
            return vision.PopupId switch
            {
                "golden_bloon_intro" or "chimps_intro" or "deflation_intro" or "impoppable_intro" or
                "half_cash_intro" or "sandbox_intro" or "apopalypse_intro" => GameUiStateId.StageHint,
                "player_level_up" => GameUiStateId.LevelUp,
                "monkey_unlock" => GameUiStateId.InstaMonkeyReward,
                "freeplay_intro" => GameUiStateId.FreeplayPrompt,
                _ => GameUiStateId.ConfirmDialog
            };
        }

        return vision.PageId switch
        {
            "home" => GameUiStateId.MainMenu,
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
            "welcome" or "review" or "mail" or "bloons_tube" => GameUiStateId.Returnable,
            "loading" => GameUiStateId.Loading,
            _ => GameUiStateId.Unknown
        };
    }
}
