using BetterBTD.Models;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Core.ScriptExecution.Runtime;

namespace BetterBTD.Core.AutoTasks.Runtime;

public interface IGameUiStateService
{
    Task<GameUiSnapshot> CaptureSnapshotAsync(CancellationToken cancellationToken = default);

    void ResetStabilizationState();
}

public interface INavigationObservationService
{
    NavigationObservation? LatestObservation { get; }

    NavigationObservationDiagnostics GetDiagnostics();

    void Start(CancellationToken cancellationToken = default);

    IAsyncEnumerable<NavigationObservation> SubscribeAsync(
        CancellationToken cancellationToken = default);

    Task StopAsync();
}

public interface IGameUiActionExecutor
{
    Task<GameUiActionExecutionResult> ExecuteAsync(
        AutoTaskRuntimeState state,
        GameUiSnapshot snapshot,
        CancellationToken cancellationToken = default);
}

public interface IAutoTaskFailureArtifactWriter
{
    Task WriteAsync(
        AutoTaskExecutionResult result,
        CancellationToken cancellationToken = default);
}

public interface IAutoTaskScriptResolver
{
    Task<AutoTaskScriptResolution> ResolveAsync(
        AutoTaskScriptQuery query,
        AutoTaskRuntimeState state,
        CancellationToken cancellationToken = default);
}

public interface IAutoTaskScriptExecutor
{
    event EventHandler<ScriptExecutionProgressSnapshot>? ProgressChanged;

    bool IsRunning { get; }

    bool RequestPause();

    bool Resume();

    Task<ScriptExecutionResult> ExecuteAsync(
        string filePath,
        ScriptExecutionOptions options,
        CancellationToken cancellationToken = default);
}

public interface IAutoTaskStrategy
{
    AutoTaskKind Kind { get; }

    Task<AutoTaskDecision> DecideNextAsync(
        AutoTaskRuntimeState state,
        GameUiSnapshot snapshot,
        CancellationToken cancellationToken = default);
}

public interface IAutoTaskStrategyRegistry
{
    IAutoTaskStrategy GetRequiredStrategy(AutoTaskKind kind);
}

public interface IAutoTaskPreScriptSettingsChecker
{
    Task<AutoTaskPreScriptCheckResult> EnsureRequiredSettingsAsync(
        AutoTaskExecutionSession session,
        CancellationToken cancellationToken = default);
}

public sealed class AutoTaskRuntimeServices
{
    public required IGameUiStateService GameUiState { get; init; }

    /// <summary>Shared navigation observation stream owned by the task runner and consumed by navigation clients.</summary>
    public INavigationObservationService? NavigationObservation { get; init; }

    public required IGameUiActionExecutor UiActionExecutor { get; init; }

    public IAutoTaskFailureArtifactWriter? FailureArtifactWriter { get; init; }

    public required IAutoTaskScriptResolver ScriptResolver { get; init; }

    public required IAutoTaskScriptExecutor ScriptExecutor { get; init; }

    public IScriptTaskFlowWorker? ScriptWorker { get; init; }

    public IAutoTaskPreScriptSettingsChecker? PreScriptSettingsChecker { get; init; }
}
