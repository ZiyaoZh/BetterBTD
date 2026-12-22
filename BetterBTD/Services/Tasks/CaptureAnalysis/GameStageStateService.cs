using System.Text.Json;
using BetterBTD.Services.Diagnostics;
using BetterBTD.Core.AutoTasks;
using BetterBTD.Core.ScriptExecution.Runtime;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Services.Tasks.AutoTasks;
using Btd6.AutoVision;
using WpfPoint = System.Windows.Point;

namespace BetterBTD.Services.Tasks.CaptureAnalysis;

public sealed class GameStageStateService : IGameStageStateService
{
    private readonly Action? _dismissPause;
    private GameStageStateService() { }
    private readonly CaptureVisionSession _stageFrames = CaptureVisionSession.Shared;

    internal GameStageStateService(Action dismissPause, CaptureVisionSession? frames = null)
    {
        _dismissPause = dismissPause;
        _stageFrames = frames ?? CaptureVisionSession.Shared;
    }

    internal static bool IsUnexpectedPause(VisionSnapshot? vision) =>
        vision is { Status: "recognized", PageId: "pause", PopupId: null } &&
        vision.Controls.Any(c => c.Id == "resume" && c.CanClick);

    public static GameStageStateService Instance { get; } = new();

    internal event Action<GameUiSnapshot>? SnapshotObserved;

    public bool IsAvailable => true;

    internal static GameStageStateSnapshot FromVision(VisionSnapshot vision, DateTimeOffset capturedAt,
        long sequence = 0, DateTimeOffset? validUntil = null)
    {
        if (vision.PageId != "battle" || vision.PopupId is not null || vision.Status != "recognized")
        {
            return new GameStageStateSnapshot
            {
                CapturedAt = capturedAt,
                IsInLevel = GameUiStateService.IsBattleMapConfirmation(vision)
                    ? true
                    : vision.Status is "recognized" or "loading" ? false : null
            };
        }

        var controls = vision.Controls;
        var round = controls.FirstOrDefault(control => control.Id == "round")?.Value;
        var roundControl = controls.FirstOrDefault(control => control.Id == "roundControl")?.Value;
        int? currentRound = null;
        if (round is { ValueKind: JsonValueKind.Object } value &&
            (value.TryGetProperty("current", out var current) || value.TryGetProperty("Current", out current)))
        {
            currentRound = ReadNumber(current);
        }

        // A visible cancel button confirms placement. The ordinary pause control confirms its end.
        bool? placing = controls.Any(control => control.Id == "cancelPlacement") ? true :
            controls.Any(control => control.Id == "pause") ? false : null;
        return new GameStageStateSnapshot
        {
            CapturedAt = capturedAt,
            SourceFrameSequence = sequence,
            ValidUntil = validUntil,
            IsInLevel = true,
            Gold = ReadNumber(controls.FirstOrDefault(control => control.Id == "cash")?.Value),
            Round = currentRound,
            IsWaitingForRoundStart = roundControl is { ValueKind: JsonValueKind.String } action
                ? action.GetString() switch
                {
                    "startRound" => true,
                    "normalSpeed" or "fastSpeed" => false,
                    _ => null
                }
                : null,
            LeftUpgradePanel = ReadPanel(controls, left: true),
            RightUpgradePanel = ReadPanel(controls, left: false),
            IsPlacingMonkey = placing
        };
    }

    private static GameStageUpgradePanelState ReadPanel(IReadOnlyList<VisionControl> controls, bool left)
    {
        var panel = controls.FirstOrDefault(control => control.Id is "sell" or "towerInfo" or "topPath" or "middlePath" or "bottomPath" or "heroLevel");
        if (panel is null)
        {
            return new GameStageUpgradePanelState
            {
                IsVisible = controls.Any(control => control.Id == "pause") ? false : null
            };
        }

        if ((panel.Bounds.X < 960) != left)
        {
            return new GameStageUpgradePanelState { IsVisible = false };
        }

        int? ReadLevel(string id) => ReadNumber(controls.FirstOrDefault(control =>
            control.Id == id && (control.Bounds.X < 960) == left)?.Value);

        return new GameStageUpgradePanelState
        {
            IsVisible = true,
            IsHeroPanel = controls.Any(control => control.Id == "heroLevel" && (control.Bounds.X < 960) == left),
            TopPathLevel = ReadLevel("topPath"),
            MiddlePathLevel = ReadLevel("middlePath"),
            BottomPathLevel = ReadLevel("bottomPath")
        };
    }

    private static int? ReadNumber(JsonElement? value) =>
        value is { ValueKind: JsonValueKind.Number } number && number.TryGetInt32(out var result) ? result : null;

    public async Task<GameStageStateSnapshot?> CaptureSnapshotAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var vision = _stageFrames.ReadLatest(out var info);
        // Only ordinary stage reads recover. Intentional pause settings use their own vision reads.
        if (_dismissPause is not null && IsUnexpectedPause(vision) && info.ValidUntil > DateTimeOffset.UtcNow)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var session = info.Session;
            _dismissPause();
            var sent = DateTimeOffset.UtcNow;
            do
            {
                await Task.Delay(60, cancellationToken).ConfigureAwait(false);
                vision = _stageFrames.ReadLatest(out info);
                if (vision is not null && info.Session != session) return null;
                if (info.CapturedAt > sent && vision is { Status: "recognized", PageId: not "pause" })
                    break;
                if (DateTimeOffset.UtcNow - sent >= TimeSpan.FromSeconds(2)) return null;
            } while (true);
        }
        if (vision is null)
        {
            SnapshotObserved?.Invoke(new GameUiSnapshot());
            return null;
        }

        var debug = ExecutionObservationScope.Current;
        var snapshot = FromVision(vision, info.CapturedAt, info.Sequence, info.ValidUntil);
        SnapshotObserved?.Invoke(GameUiStateService.Observe(vision, info.Sequence, info.CapturedAt, snapshot, info.ValidUntil));
        debug?.Describe($"{vision.Status} page={vision.PageId} popup={vision.PopupId} gold={snapshot.Gold} round={snapshot.Round} placing={snapshot.IsPlacingMonkey}");
        return snapshot;
    }

    public Task<ScriptObstacleConfirmationSnapshot?> GetObstacleConfirmationAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var debug = ExecutionObservationScope.Current;
        var vision = CaptureVisionSession.Shared.ReadLatest(out var info);
        if (vision is null || vision.Status != "recognized" ||
            vision.PageId != "battle" || vision.PopupId != "battle_map_confirm")
        {
            debug?.Describe(vision is null
                ? "obstacleConfirm=none vision=null"
                : $"obstacleConfirm=none {vision.Status} page={vision.PageId} popup={vision.PopupId}");
            return Task.FromResult<ScriptObstacleConfirmationSnapshot?>(null);
        }

        var snapshot = FromObstacleConfirmationVision(vision, info.Sequence, info.CapturedAt);
        if (snapshot is null)
        {
            debug?.Describe($"obstacleConfirm=missingControl {vision.Status} page={vision.PageId} popup={vision.PopupId}");
            return Task.FromResult<ScriptObstacleConfirmationSnapshot?>(null);
        }

        debug?.Describe($"obstacleConfirm=({snapshot.ConfirmCoordinate.X:0.##},{snapshot.ConfirmCoordinate.Y:0.##}) canClick={snapshot.CanClick} seq={info.Sequence}");
        return Task.FromResult<ScriptObstacleConfirmationSnapshot?>(snapshot);
    }

    internal static ScriptObstacleConfirmationSnapshot? FromObstacleConfirmationVision(
        VisionSnapshot? vision,
        long sequence,
        DateTimeOffset capturedAt)
    {
        if (vision is null || vision.Status != "recognized" ||
            vision.PageId != "battle" || vision.PopupId != "battle_map_confirm")
        {
            return null;
        }

        // Preserve dialog visibility separately from button clickability so callers can
        // distinguish an open-but-disabled confirmation dialog from a dismissed dialog.
        var confirm = vision.Controls.FirstOrDefault(control =>
            control.Id == "confirm" && control.Bounds.Width > 0 && control.Bounds.Height > 0);
        if (confirm is null)
        {
            return null;
        }

        var bounds = confirm.Bounds;
        var center = new WpfPoint(bounds.X + bounds.Width / 2d, bounds.Y + bounds.Height / 2d);
        return new ScriptObstacleConfirmationSnapshot
        {
            ConfirmCoordinate = center,
            CanClick = confirm.CanClick,
            SourceFrameSequence = sequence,
            CapturedAt = capturedAt
        };
    }

    public Task<ScriptPauseAutoStartSnapshot?> GetPauseAutoStartAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var debug = ExecutionObservationScope.Current;
        var vision = CaptureVisionSession.Shared.ReadLatest(out var info);
        if (vision is null || vision.Status != "recognized" ||
            vision.PageId != "pause" || vision.PopupId is not null)
        {
            debug?.Describe(vision is null
                ? "pauseAutoStart=none vision=null"
                : $"pauseAutoStart=none {vision.Status} page={vision.PageId} popup={vision.PopupId}");
            return Task.FromResult<ScriptPauseAutoStartSnapshot?>(null);
        }

        var autoStart = vision.Controls.FirstOrDefault(control =>
            control.Id == "autoStart" && control.Bounds.Width > 0 && control.Bounds.Height > 0);
        var resume = vision.Controls.FirstOrDefault(control =>
            control.Id == "resume" && control.Bounds.Width > 0 && control.Bounds.Height > 0);

        bool? enabled = autoStart?.Value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null
        };

        WpfPoint? autoStartCenter = autoStart is null
            ? null
            : new WpfPoint(autoStart.Bounds.X + autoStart.Bounds.Width / 2d, autoStart.Bounds.Y + autoStart.Bounds.Height / 2d);
        WpfPoint? resumeCenter = resume is null
            ? null
            : new WpfPoint(resume.Bounds.X + resume.Bounds.Width / 2d, resume.Bounds.Y + resume.Bounds.Height / 2d);

        debug?.Describe($"pauseAutoStart enabled={enabled} coord={autoStartCenter} seq={info.Sequence}");
        return Task.FromResult<ScriptPauseAutoStartSnapshot?>(
            new ScriptPauseAutoStartSnapshot
            {
                AutoStartEnabled = enabled,
                AutoStartCoordinate = autoStartCenter,
                ResumeCoordinate = resumeCenter,
                SourceFrameSequence = info.Sequence,
                CapturedAt = info.CapturedAt
            });
    }

    public Task<AutoTaskPauseSettingsSnapshot?> GetPauseSettingsAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var debug = ExecutionObservationScope.Current;
        var vision = CaptureVisionSession.Shared.ReadLatest(out var info);
        var snapshot = FromPauseVision(vision, info.Sequence, info.CapturedAt);
        if (snapshot is null)
        {
            debug?.Describe(vision is null
                ? "pauseSettings=none vision=null"
                : $"pauseSettings=none {vision.Status} page={vision.PageId} popup={vision.PopupId}");
            return Task.FromResult<AutoTaskPauseSettingsSnapshot?>(null);
        }

        debug?.Describe(
            $"pauseSettings dragAndDrop={snapshot.DragAndDropSelected} autoStart={snapshot.AutoStartEnabled} " +
            $"disableFineTuning={snapshot.DisableFineTuningEnabled} gameHints={snapshot.GameHintsEnabled} seq={info.Sequence}");
        return Task.FromResult<AutoTaskPauseSettingsSnapshot?>(snapshot);
    }

    internal static AutoTaskPauseSettingsSnapshot? FromPauseVision(
        VisionSnapshot? vision,
        long sequence,
        DateTimeOffset capturedAt)
    {
        if (vision is null || vision.Status != "recognized" ||
            vision.PageId != "pause" || vision.PopupId is not null)
        {
            return null;
        }

        VisionControl? FindControl(string id) => vision.Controls.FirstOrDefault(control =>
            control.Id == id && control.Bounds.Width > 0 && control.Bounds.Height > 0);

        static bool? ReadBool(VisionControl? control) => control?.Value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null
        };

        static WpfPoint? ReadCenter(VisionControl? control) => control is null
            ? null
            : new WpfPoint(control.Bounds.X + control.Bounds.Width / 2d, control.Bounds.Y + control.Bounds.Height / 2d);

        var dragAndDrop = FindControl("dragAndDrop");
        var autoStart = FindControl("autoStart");
        var disableFineTuning = FindControl("disableFineTuning");
        var gameHints = FindControl("gameHints");
        var resume = FindControl("resume");

        return new AutoTaskPauseSettingsSnapshot
        {
            DragAndDropSelected = ReadBool(dragAndDrop),
            DragAndDropCoordinate = ReadCenter(dragAndDrop),
            AutoStartEnabled = ReadBool(autoStart),
            AutoStartCoordinate = ReadCenter(autoStart),
            DisableFineTuningEnabled = ReadBool(disableFineTuning),
            DisableFineTuningCoordinate = ReadCenter(disableFineTuning),
            GameHintsEnabled = ReadBool(gameHints),
            GameHintsCoordinate = ReadCenter(gameHints),
            ResumeCoordinate = ReadCenter(resume),
            SourceFrameSequence = sequence,
            CapturedAt = capturedAt
        };
    }

    public Task<ScriptFreeplayUiSnapshot?> GetFreeplayUiAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var debug = ExecutionObservationScope.Current;
        var vision = CaptureVisionSession.Shared.ReadLatest(out var info);
        if (vision is null || vision.Status != "recognized")
        {
            debug?.Describe(vision is null
                ? "freeplayUi=none vision=null"
                : $"freeplayUi=none {vision.Status} page={vision.PageId} popup={vision.PopupId}");
            return Task.FromResult<ScriptFreeplayUiSnapshot?>(null);
        }

        WpfPoint? FindControlCenter(string controlId)
        {
            var control = vision.Controls.FirstOrDefault(item =>
                item.Id == controlId && item.Bounds.Width > 0 && item.Bounds.Height > 0);
            return control is null
                ? null
                : new WpfPoint(control.Bounds.X + control.Bounds.Width / 2d, control.Bounds.Y + control.Bounds.Height / 2d);
        }

        ScriptFreeplayUiStage stage;
        WpfPoint? actionCoordinate = null;
        if (vision.PopupId == "freeplay_intro")
        {
            stage = ScriptFreeplayUiStage.FreeplayIntro;
            actionCoordinate = FindControlCenter("dismiss");
        }
        else if (vision.PopupId is null && vision.PageId == "victory_stats")
        {
            stage = ScriptFreeplayUiStage.VictoryStats;
            actionCoordinate = FindControlCenter("next");
        }
        else if (vision.PopupId is null && vision.PageId == "victory")
        {
            stage = ScriptFreeplayUiStage.VictoryRewards;
            actionCoordinate = FindControlCenter("freeplay");
        }
        else if (vision.PopupId is null && vision.PageId == "battle")
        {
            stage = ScriptFreeplayUiStage.InLevel;
        }
        else
        {
            debug?.Describe($"freeplayUi=other page={vision.PageId} popup={vision.PopupId}");
            return Task.FromResult<ScriptFreeplayUiSnapshot?>(null);
        }

        debug?.Describe($"freeplayUi={stage} action={actionCoordinate} seq={info.Sequence}");
        return Task.FromResult<ScriptFreeplayUiSnapshot?>(
            new ScriptFreeplayUiSnapshot
            {
                Stage = stage,
                ActionCoordinate = actionCoordinate,
                SourceFrameSequence = info.Sequence,
                CapturedAt = info.CapturedAt
            });
    }

    private async Task<T?> ReadAsync<T>(Func<GameStageStateSnapshot, T?> selector, CancellationToken cancellationToken)
        where T : struct
    {
        var snapshot = await CaptureSnapshotAsync(cancellationToken).ConfigureAwait(false);
        return snapshot is null ? null : selector(snapshot);
    }

    public Task<bool?> GetIsInLevelAsync(CancellationToken cancellationToken = default) =>
        // ToggleAutoStart owns the pause menu and verifies its own Escape.
        Instance.ReadAsync(s => s.IsInLevel, cancellationToken);

    public Task<int?> GetGoldAsync(CancellationToken cancellationToken = default) =>
        ReadAsync(s => s.Gold, cancellationToken);

    public Task<int?> GetRoundAsync(CancellationToken cancellationToken = default) =>
        ReadAsync(s => s.Round, cancellationToken);

    public Task<bool?> GetRightUpgradeVisibleAsync(CancellationToken cancellationToken = default) =>
        ReadAsync(s => s.RightUpgradePanel.IsVisible, cancellationToken);

    public Task<int?> GetRightTopUpgradeLevelAsync(CancellationToken cancellationToken = default) =>
        ReadAsync(s => s.RightUpgradePanel.TopPathLevel, cancellationToken);

    public Task<int?> GetRightMiddleUpgradeLevelAsync(CancellationToken cancellationToken = default) =>
        ReadAsync(s => s.RightUpgradePanel.MiddlePathLevel, cancellationToken);

    public Task<int?> GetRightBottomUpgradeLevelAsync(CancellationToken cancellationToken = default) =>
        ReadAsync(s => s.RightUpgradePanel.BottomPathLevel, cancellationToken);

    public Task<bool?> GetLeftUpgradeVisibleAsync(CancellationToken cancellationToken = default) =>
        ReadAsync(s => s.LeftUpgradePanel.IsVisible, cancellationToken);

    public Task<int?> GetLeftTopUpgradeLevelAsync(CancellationToken cancellationToken = default) =>
        ReadAsync(s => s.LeftUpgradePanel.TopPathLevel, cancellationToken);

    public Task<int?> GetLeftMiddleUpgradeLevelAsync(CancellationToken cancellationToken = default) =>
        ReadAsync(s => s.LeftUpgradePanel.MiddlePathLevel, cancellationToken);

    public Task<int?> GetLeftBottomUpgradeLevelAsync(CancellationToken cancellationToken = default) =>
        ReadAsync(s => s.LeftUpgradePanel.BottomPathLevel, cancellationToken);

    public Task<bool?> GetIsPlacingMonkeyAsync(CancellationToken cancellationToken = default) =>
        ReadAsync(s => s.IsPlacingMonkey, cancellationToken);

    public Task<bool> IsCoordinateColorMatchAsync(
        WpfPoint scriptCoordinate, int expectedR, int expectedG, int expectedB, int tolerance,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var debug = ExecutionObservationScope.Current;
        if (CaptureVisionSession.Shared.ReadLatestPixel(scriptCoordinate) is not { } sample)
        {
            return Task.FromResult(false);
        }

        var color = sample.Color;
        debug?.Describe($"Pixel ({sample.Position.X},{sample.Position.Y}) expected RGB({expectedR},{expectedG},{expectedB}) ±{tolerance}, observed RGB({color.R},{color.G},{color.B})");
        return Task.FromResult(Math.Abs(color.R - expectedR) <= tolerance &&
            Math.Abs(color.G - expectedG) <= tolerance && Math.Abs(color.B - expectedB) <= tolerance);
    }
}
