using BetterBTD.Core.Config;
using BetterBTD.Core.ScriptExecution.Runtime;
using BetterBTD.Models;
using BetterBTD.Models.ScriptExecution;
using OpenCvSharp;
using InputMouseButton = Fischless.WindowsInput.MouseButton;
using WpfPoint = System.Windows.Point;

namespace BetterBTD.Tests.TestDoubles;

internal sealed class NullScriptCaptureService : IScriptCaptureService
{
    public bool IsRunning => true;

    public bool TryGetCurrentWindowInfo(out GameWindowInfo windowInfo)
    {
        windowInfo = default!;
        return false;
    }

    public bool TryCaptureFrame(out GameWindowInfo windowInfo, out Mat frame)
    {
        windowInfo = default!;
        frame = new Mat();
        return false;
    }
}

internal sealed class RecordingScriptInputService : IScriptInputService
{
    public List<WpfPoint> MovedCoordinates { get; } = [];

    public List<RecordedClick> Clicks { get; } = [];

    public List<HotkeyBinding> PressedHotkeys { get; } = [];

    public List<KeyId> PressedKeys { get; } = [];

    public List<KeyId> KeyDownEvents { get; } = [];

    public List<KeyId> KeyUpEvents { get; } = [];

    public int ReleaseAllKeysCallCount { get; private set; }

    public Exception? ReleaseAllKeysException { get; set; }

    public bool HasTarget { get; init; }

    public bool TryGetTargetWindowInfo(out GameWindowInfo windowInfo)
    {
        windowInfo = default;
        return HasTarget;
    }

    public WpfPoint ConvertScriptToScreenCoordinate(WpfPoint scriptCoordinate)
    {
        return scriptCoordinate;
    }

    public void MoveMouseToScriptCoordinate(WpfPoint scriptCoordinate)
    {
        MovedCoordinates.Add(scriptCoordinate);
    }

    public async Task<bool> TryClickPlacementAsync(
        WpfPoint scriptCoordinate,
        Func<CancellationToken, Task<bool>> confirmPlacement,
        CancellationToken cancellationToken)
    {
        MoveMouseToScriptCoordinate(scriptCoordinate);
        if (!await confirmPlacement(cancellationToken)) return false;
        cancellationToken.ThrowIfCancellationRequested();
        ClickMouseAtScriptCoordinate(scriptCoordinate);
        return true;
    }

    public void ClickMouseAtScriptCoordinate(
        WpfPoint scriptCoordinate,
        InputMouseButton button = InputMouseButton.LeftButton,
        int clickCount = 1,
        int holdMilliseconds = 50)
    {
        Clicks.Add(new RecordedClick(scriptCoordinate, button, clickCount, holdMilliseconds));
    }

    public void PressHotkey(HotkeyBinding hotkey)
    {
        PressedHotkeys.Add(Clone(hotkey));
    }

    public void PressKey(KeyId key)
    {
        PressedKeys.Add(key);
    }

    public void KeyDown(KeyId key)
    {
        KeyDownEvents.Add(key);
    }

    public void KeyUp(KeyId key)
    {
        KeyUpEvents.Add(key);
    }

    public void ReleaseAllKeys()
    {
        ReleaseAllKeysCallCount++;
        if (ReleaseAllKeysException is not null)
        {
            throw ReleaseAllKeysException;
        }
    }

    private static HotkeyBinding Clone(HotkeyBinding hotkey)
    {
        return new HotkeyBinding
        {
            Modifiers = hotkey.Modifiers,
            Key = hotkey.Key
        };
    }
}

internal sealed record RecordedClick(WpfPoint Coordinate, InputMouseButton Button, int ClickCount, int HoldMilliseconds);

internal sealed class QueueGameStageStateService : IGameStageStateService
{
    private readonly Queue<GameStageStateSnapshot?> _snapshots;
    private readonly Queue<ScriptObstacleConfirmationSnapshot?> _obstacleConfirmations;
    private readonly Queue<ScriptPauseAutoStartSnapshot?> _pauseAutoStartSnapshots;
    private readonly Queue<ScriptFreeplayUiSnapshot?> _freeplayUiSnapshots;
    private GameStageStateSnapshot? _lastSnapshot;

    public QueueGameStageStateService(IEnumerable<GameStageStateSnapshot?> snapshots)
        : this(snapshots, [], [], [])
    {
    }

    public QueueGameStageStateService(
        IEnumerable<GameStageStateSnapshot?> snapshots,
        IEnumerable<ScriptObstacleConfirmationSnapshot?> obstacleConfirmations)
        : this(snapshots, obstacleConfirmations, [], [])
    {
    }

    public QueueGameStageStateService(
        IEnumerable<GameStageStateSnapshot?> snapshots,
        IEnumerable<ScriptObstacleConfirmationSnapshot?> obstacleConfirmations,
        IEnumerable<ScriptPauseAutoStartSnapshot?> pauseAutoStartSnapshots,
        IEnumerable<ScriptFreeplayUiSnapshot?> freeplayUiSnapshots)
    {
        _snapshots = new Queue<GameStageStateSnapshot?>(snapshots);
        _obstacleConfirmations = new Queue<ScriptObstacleConfirmationSnapshot?>(obstacleConfirmations);
        _pauseAutoStartSnapshots = new Queue<ScriptPauseAutoStartSnapshot?>(pauseAutoStartSnapshots);
        _freeplayUiSnapshots = new Queue<ScriptFreeplayUiSnapshot?>(freeplayUiSnapshots);
        _lastSnapshot = _snapshots.Count > 0 ? _snapshots.Peek() : new GameStageStateSnapshot();
    }

    public bool IsAvailable => true;

    public Func<GameStageStateSnapshot?>? SnapshotFactory { get; init; }

    public int CaptureSnapshotCallCount { get; private set; }

    public Task<bool?> GetIsInLevelAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult(_lastSnapshot?.IsInLevel);
    }

    public Task<int?> GetGoldAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult(_lastSnapshot?.Gold);
    }

    public Task<int?> GetRoundAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult(_lastSnapshot?.Round);
    }

    public Task<bool?> GetRightUpgradeVisibleAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult(_lastSnapshot?.RightUpgradePanel.IsVisible);
    }

    public Task<int?> GetRightTopUpgradeLevelAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult(_lastSnapshot?.RightUpgradePanel.TopPathLevel);
    }

    public Task<int?> GetRightMiddleUpgradeLevelAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult(_lastSnapshot?.RightUpgradePanel.MiddlePathLevel);
    }

    public Task<int?> GetRightBottomUpgradeLevelAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult(_lastSnapshot?.RightUpgradePanel.BottomPathLevel);
    }

    public Task<bool?> GetLeftUpgradeVisibleAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult(_lastSnapshot?.LeftUpgradePanel.IsVisible);
    }

    public Task<int?> GetLeftTopUpgradeLevelAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult(_lastSnapshot?.LeftUpgradePanel.TopPathLevel);
    }

    public Task<int?> GetLeftMiddleUpgradeLevelAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult(_lastSnapshot?.LeftUpgradePanel.MiddlePathLevel);
    }

    public Task<int?> GetLeftBottomUpgradeLevelAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult(_lastSnapshot?.LeftUpgradePanel.BottomPathLevel);
    }

    public Task<bool?> GetIsPlacingMonkeyAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult(_lastSnapshot?.IsPlacingMonkey);
    }

    public Task<bool> IsCoordinateColorMatchAsync(
        WpfPoint scriptCoordinate,
        int expectedR,
        int expectedG,
        int expectedB,
        int tolerance,
        CancellationToken cancellationToken = default)
    {
        return Task.FromResult(false);
    }

    public Task<GameStageStateSnapshot?> CaptureSnapshotAsync(CancellationToken cancellationToken = default)
    {
        CaptureSnapshotCallCount++;

        if (SnapshotFactory != null) return Task.FromResult(SnapshotFactory());
        if (_snapshots.Count > 0)
        {
            _lastSnapshot = _snapshots.Dequeue();
        }

        return Task.FromResult(_lastSnapshot);
    }

    public Task<ScriptObstacleConfirmationSnapshot?> GetObstacleConfirmationAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_obstacleConfirmations.Count > 0
            ? _obstacleConfirmations.Dequeue()
            : null);
    }

    public Task<ScriptPauseAutoStartSnapshot?> GetPauseAutoStartAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_pauseAutoStartSnapshots.Count > 0
            ? _pauseAutoStartSnapshots.Dequeue()
            : null);
    }

    public Task<ScriptFreeplayUiSnapshot?> GetFreeplayUiAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_freeplayUiSnapshots.Count > 0
            ? _freeplayUiSnapshots.Dequeue()
            : null);
    }
}
