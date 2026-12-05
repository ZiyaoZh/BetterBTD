using System.Text.Json;
using BetterBTD.Services.Diagnostics;
using BetterBTD.Core.ScriptExecution.Runtime;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Services.Start.Capture;
using Btd6.AutoVision;
using OpenCvSharp;
using WpfPoint = System.Windows.Point;

namespace BetterBTD.Services.Tasks.CaptureAnalysis;

public sealed class GameStageStateService : IGameStageStateService
{
    private GameStageStateService() { }

    public static GameStageStateService Instance { get; } = new();

    public bool IsAvailable => true;

    internal static GameStageStateSnapshot FromVision(VisionSnapshot vision, DateTimeOffset capturedAt)
    {
        if (vision.PageId != "battle" || vision.PopupId is not null || vision.Status != "recognized")
        {
            return new GameStageStateSnapshot
            {
                CapturedAt = capturedAt,
                IsInLevel = vision.Status is "recognized" or "loading" ? false : null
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
        if (!GameCaptureService.Instance.TryCaptureFrame(out var frame, out var sequence, out var capturedAt))
        {
            ExecutionObservationScope.Current?.FrameUnavailable();
            return Task.FromResult<GameStageStateSnapshot?>(null);
        }

        using var captured = frame;
        var debug = ExecutionObservationScope.Current;
        debug?.Capture(frame, sequence, capturedAt);
        var vision = AutoVisionFrames.Read(frame, sequence);
        var snapshot = FromVision(vision, capturedAt);
        debug?.Describe($"{vision.Status} page={vision.PageId} popup={vision.PopupId} gold={snapshot.Gold} round={snapshot.Round} placing={snapshot.IsPlacingMonkey}");
        return Task.FromResult<GameStageStateSnapshot?>(snapshot);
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
        if (!GameCaptureService.Instance.TryCaptureFrame(out var frame, out var sequence, out var capturedAt))
        {
            ExecutionObservationScope.Current?.FrameUnavailable();
            return Task.FromResult(false);
        }

        using var captured = frame;
        var debug = ExecutionObservationScope.Current;
        debug?.Capture(frame, sequence, capturedAt);
        var x = Math.Clamp((int)Math.Round(scriptCoordinate.X / 1920 * frame.Width), 0, frame.Width - 1);
        var y = Math.Clamp((int)Math.Round(scriptCoordinate.Y / 1080 * frame.Height), 0, frame.Height - 1);
        var (r, g, b) = frame.Channels() switch
        {
            1 => (frame.At<byte>(y, x), frame.At<byte>(y, x), frame.At<byte>(y, x)),
            3 => ToRgb(frame.At<Vec3b>(y, x)),
            4 => ToRgb(frame.At<Vec4b>(y, x)),
            _ => throw new NotSupportedException($"Unsupported frame channel count: {frame.Channels()}.")
        };
        debug?.Describe($"Pixel ({x},{y}) expected RGB({expectedR},{expectedG},{expectedB}) ±{tolerance}, observed RGB({r},{g},{b})");
        return Task.FromResult(Math.Abs(r - expectedR) <= tolerance &&
            Math.Abs(g - expectedG) <= tolerance && Math.Abs(b - expectedB) <= tolerance);
    }

    private static (byte, byte, byte) ToRgb(Vec3b p) => (p.Item2, p.Item1, p.Item0);
    private static (byte, byte, byte) ToRgb(Vec4b p) => (p.Item2, p.Item1, p.Item0);
}
