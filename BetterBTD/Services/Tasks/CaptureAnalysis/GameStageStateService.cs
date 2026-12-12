using System.Text.Json;
using BetterBTD.Services.Diagnostics;
using BetterBTD.Core.ScriptExecution.Runtime;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Services.Tasks.AutoTasks;
using Btd6.AutoVision;
using WpfPoint = System.Windows.Point;

namespace BetterBTD.Services.Tasks.CaptureAnalysis;

public sealed class GameStageStateService : IGameStageStateService
{
    private GameStageStateService() { }

    public static GameStageStateService Instance { get; } = new();

    internal event Action<GameUiSnapshot>? SnapshotObserved;

    public bool IsAvailable => true;

    internal static GameStageStateSnapshot FromVision(VisionSnapshot vision, DateTimeOffset capturedAt)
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
            IsInLevel = true,
            Gold = ReadNumber(controls.FirstOrDefault(control => control.Id == "cash")?.Value),
            Round = currentRound,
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
            TopPathLevel = ReadLevel("topPath"),
            MiddlePathLevel = ReadLevel("middlePath"),
            BottomPathLevel = ReadLevel("bottomPath")
        };
    }

    private static int? ReadNumber(JsonElement? value) =>
        value is { ValueKind: JsonValueKind.Number } number && number.TryGetInt32(out var result) ? result : null;

    public Task<GameStageStateSnapshot?> CaptureSnapshotAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var vision = CaptureVisionSession.Shared.ReadLatest(out var info);
        if (vision is null)
        {
            SnapshotObserved?.Invoke(new GameUiSnapshot());
            return Task.FromResult<GameStageStateSnapshot?>(null);
        }

        var debug = ExecutionObservationScope.Current;
        var snapshot = FromVision(vision, info.CapturedAt);
        SnapshotObserved?.Invoke(GameUiStateService.Observe(vision, info.Sequence, info.CapturedAt, snapshot));
        debug?.Describe($"{vision.Status} page={vision.PageId} popup={vision.PopupId} gold={snapshot.Gold} round={snapshot.Round} placing={snapshot.IsPlacingMonkey}");
        return Task.FromResult<GameStageStateSnapshot?>(snapshot);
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

        // The confirmation button's visual state can be reported as unknown while
        // the dialog is animating or when the capture color profile differs. The
        // script command needs the dynamically detected check-button bounds; the
        // game remains responsible for ignoring a genuinely disabled click.
        var confirm = vision.Controls.FirstOrDefault(control =>
            control.Id == "confirm" && control.Bounds.Width > 0 && control.Bounds.Height > 0);
        if (confirm is null)
        {
            debug?.Describe($"obstacleConfirm=missingControl {vision.Status} page={vision.PageId} popup={vision.PopupId}");
            return Task.FromResult<ScriptObstacleConfirmationSnapshot?>(null);
        }

        var bounds = confirm.Bounds;
        var center = new WpfPoint(bounds.X + bounds.Width / 2d, bounds.Y + bounds.Height / 2d);
        debug?.Describe($"obstacleConfirm=({center.X:0.##},{center.Y:0.##}) canClick={confirm.CanClick} seq={info.Sequence}");
        return Task.FromResult<ScriptObstacleConfirmationSnapshot?>(
            new ScriptObstacleConfirmationSnapshot
            {
                ConfirmCoordinate = center,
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
        ReadAsync(s => s.IsInLevel, cancellationToken);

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
