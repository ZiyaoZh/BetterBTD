using BetterBTD.Core.Config;
using BetterBTD.Models;
using BetterBTD.Models.ScriptExecution;
using OpenCvSharp;
using InputMouseButton = Fischless.WindowsInput.MouseButton;
using WpfPoint = System.Windows.Point;

namespace BetterBTD.Core.ScriptExecution.Runtime;

public interface IScriptCaptureService
{
    bool IsRunning { get; }

    bool TryGetCurrentWindowInfo(out GameWindowInfo windowInfo);

    bool TryCaptureFrame(out GameWindowInfo windowInfo, out Mat frame);
}

public interface IScriptInputService
{
    bool TryGetTargetWindowInfo(out GameWindowInfo windowInfo);

    WpfPoint ConvertScriptToScreenCoordinate(WpfPoint scriptCoordinate);

    void MoveMouseToScriptCoordinate(WpfPoint scriptCoordinate);

    Task<bool> TryClickPlacementAsync(
        WpfPoint scriptCoordinate,
        Func<CancellationToken, Task<bool>> confirmPlacement,
        CancellationToken cancellationToken);

    void ClickMouseAtScriptCoordinate(
        WpfPoint scriptCoordinate,
        InputMouseButton button = InputMouseButton.LeftButton,
        int clickCount = 1,
        int holdMilliseconds = 50);

    void PressHotkey(HotkeyBinding hotkey);

    void PressKey(KeyId key);

    void KeyDown(KeyId key);

    void KeyUp(KeyId key);

    void ReleaseAllKeys();
}

public interface IGameStageStateService
{
    bool IsAvailable { get; }

    Task<bool?> GetIsInLevelAsync(CancellationToken cancellationToken = default);

    Task<int?> GetGoldAsync(CancellationToken cancellationToken = default);

    Task<int?> GetRoundAsync(CancellationToken cancellationToken = default);

    Task<bool?> GetRightUpgradeVisibleAsync(CancellationToken cancellationToken = default);

    Task<int?> GetRightTopUpgradeLevelAsync(CancellationToken cancellationToken = default);

    Task<int?> GetRightMiddleUpgradeLevelAsync(CancellationToken cancellationToken = default);

    Task<int?> GetRightBottomUpgradeLevelAsync(CancellationToken cancellationToken = default);

    Task<bool?> GetLeftUpgradeVisibleAsync(CancellationToken cancellationToken = default);

    Task<int?> GetLeftTopUpgradeLevelAsync(CancellationToken cancellationToken = default);

    Task<int?> GetLeftMiddleUpgradeLevelAsync(CancellationToken cancellationToken = default);

    Task<int?> GetLeftBottomUpgradeLevelAsync(CancellationToken cancellationToken = default);

    Task<bool?> GetIsPlacingMonkeyAsync(CancellationToken cancellationToken = default);

    Task<bool> IsCoordinateColorMatchAsync(
        WpfPoint scriptCoordinate,
        int expectedR,
        int expectedG,
        int expectedB,
        int tolerance,
        CancellationToken cancellationToken = default);

    Task<GameStageStateSnapshot?> CaptureSnapshotAsync(CancellationToken cancellationToken = default);

    Task<ScriptObstacleConfirmationSnapshot?> GetObstacleConfirmationAsync(
        CancellationToken cancellationToken = default);

    Task<ScriptPauseAutoStartSnapshot?> GetPauseAutoStartAsync(
        CancellationToken cancellationToken = default) =>
        Task.FromResult<ScriptPauseAutoStartSnapshot?>(null);

    Task<ScriptFreeplayUiSnapshot?> GetFreeplayUiAsync(
        CancellationToken cancellationToken = default) =>
        Task.FromResult<ScriptFreeplayUiSnapshot?>(null);
}

public interface IScriptObservationService : IGameStageStateService
{
    ScriptObservationDiagnostics GetDiagnostics();

    void ResetDiagnostics();
}

public interface IScriptTaskFlowExecutionEngine
{
    bool IsRunning { get; }

    event EventHandler<ScriptExecutionProgressSnapshot>? ProgressChanged;

    bool RequestPause();

    bool Resume();

    bool RequestStop();

    Task<ScriptExecutionResult> ExecuteAsync(
        string filePath,
        ScriptExecutionOptions? options = null,
        CancellationToken cancellationToken = default);
}

public interface IScriptTaskFlowWorker
{
    ScriptWorkerState State { get; }

    Guid? CurrentRunId { get; }

    ScriptExecutionResult? LastResult { get; }

    bool TryPostCommand(ScriptWorkerCommand command);

    IAsyncEnumerable<ScriptWorkerEvent> SubscribeAsync(
        CancellationToken cancellationToken = default);

    Task StopAsync();
}

public sealed class ScriptExecutionRuntimeServices
{
    public required IScriptCaptureService Capture { get; init; }

    public required IScriptInputService Input { get; init; }

    public required IGameStageStateService GameStageState { get; init; }
}
