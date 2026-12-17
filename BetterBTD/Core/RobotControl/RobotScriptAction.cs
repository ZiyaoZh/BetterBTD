using System.IO;
using System.Text.Json;
using BetterBTD.Core.ScriptExecution;
using BetterBTD.Core.ScriptExecution.Handlers;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.RobotControl;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Services.MyScripts;

namespace BetterBTD.Core.RobotControl;

internal sealed class RobotScriptAction : IRobotGameAction
{
    internal sealed record ScriptInfo(string ScriptId, string Name, string Map, string Difficulty, string Mode, string Hero);

    public string Key => Metadata.Key;

    public RobotActionMetadata Metadata { get; } = new()
    {
        Key = "run_script",
        DisplayName = "Run managed script",
        Parameters = [new() { Key = "scriptId", DisplayName = "Script ID" }],
        AllowedUiStates = [GameUiStateId.InLevel],
        TimeoutMs = 6 * 60 * 60 * 1000
    };

    internal static ScriptInfo[] GetScripts() => GetScripts(ManagedScriptLibraryService.Instance);

    internal static ScriptInfo[] GetScripts(ManagedScriptLibraryService library) =>
        library.GetSnapshot().Scripts
            .Where(script => !script.HasMissingFile && !script.HasMetadataIssue && IsSafeId(script.ScriptId))
            .Select(script => new ScriptInfo(script.ScriptId, script.DisplayName, script.Map.ToString(),
                script.Difficulty.ToString(), script.Mode.ToString(), script.Hero.ToString()))
            .ToArray();

    private static bool IsSafeId(string id) =>
        !string.IsNullOrWhiteSpace(id) && id is not "." and not ".." &&
        id.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    internal static RobotActionPrecheckResult Resolve(
        GameUiSnapshot snapshot, RobotActionRequest request, ManagedScriptLibraryService library,
        out string id, out string filePath)
    {
        id = filePath = string.Empty;
        if (snapshot.State != GameUiStateId.InLevel || !string.IsNullOrEmpty(snapshot.Vision?.PopupId))
        {
            return RobotActionPrecheckResult.Reject(RobotActionErrorCodes.InvalidGameState,
                "An active battle without a popup is required.");
        }

        if (!request.Parameters.TryGetValue("scriptId", out var raw) ||
            raw is not (string or JsonElement { ValueKind: JsonValueKind.String }) ||
            !RobotActionParameterReader.TryGetString(request.Parameters, "scriptId", out id) ||
            !IsSafeId(id) || !library.TryGetManagedScriptFilePath(id, out filePath))
        {
            return RobotActionPrecheckResult.Reject(RobotActionErrorCodes.InvalidParameter,
                "Specify an available managed scriptId.");
        }

        return RobotActionPrecheckResult.Success();
    }

    public Task<RobotActionPrecheckResult> CheckAsync(
        RobotActionContext context, RobotActionRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Resolve(context.CurrentSnapshot, request, ManagedScriptLibraryService.Instance, out _, out _));
    }

    public async Task<RobotActionResult> ExecuteAsync(
        RobotActionContext context, RobotActionRequest request, IProgress<RobotActionProgress> progress,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var check = Resolve(context.CurrentSnapshot, request, ManagedScriptLibraryService.Instance, out var id, out var path);
        if (!check.CanExecute)
        {
            return RobotActionResult.Failed(check.Code, check.Message);
        }

        ScriptTaskFlow flow;
        try
        {
            flow = ScriptTaskFlowService.Instance.LoadFromFile(path);
            foreach (var step in flow.Steps)
            {
                cancellationToken.ThrowIfCancellationRequested();
                _ = ScriptInstructionHandlerRegistry.Instance.GetRequiredHandler(step.CommandType);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
            or JsonException or ArgumentException or KeyNotFoundException or InvalidOperationException)
        {
            return RobotActionResult.Failed(RobotActionErrorCodes.InvalidParameter, "Cannot load or validate the managed script.");
        }

        void ReportProgress(object? sender, ScriptExecutionProgressSnapshot state)
        {
            progress.Report(new RobotActionProgress
            {
                OperationId = context.OperationId,
                Action = Key,
                Data = new Dictionary<string, object?>
                {
                    ["scriptId"] = id,
                    ["runState"] = state.RunState,
                    ["completedStepCount"] = state.CompletedStepCount,
                    ["totalSteps"] = flow.Steps.Count,
                    ["command"] = state.CurrentCommandType,
                    ["checkpoint"] = state.CurrentCheckpoint
                },
                ProgressPercent = flow.Steps.Count == 0 ? null : 100d * state.CompletedStepCount / flow.Steps.Count,
                Message = $"{id} {state.RunState} {state.CompletedStepCount}/{flow.Steps.Count} {state.CurrentCommandType} {state.CurrentCheckpoint}".TrimEnd()
            });
        }

        var current = await context.GameUiState.CaptureSnapshotAsync(cancellationToken).ConfigureAwait(false);
        if (current.State != GameUiStateId.InLevel || !string.IsNullOrEmpty(current.Vision?.PopupId))
        {
            context.ObservedSnapshot = current;
            return RobotActionResult.Failed(RobotActionErrorCodes.InvalidGameState, "Battle state changed before script execution.");
        }

        var executor = ScriptTaskFlowExecutor.Instance;
        executor.ProgressChanged += ReportProgress;
        try
        {
            var result = await executor.ExecuteAsync(flow, cancellationToken: cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            context.ObservedSnapshot = await context.GameUiState.CaptureSnapshotAsync(cancellationToken).ConfigureAwait(false);
            return ToActionResult(id, result);
        }
        finally
        {
            executor.ProgressChanged -= ReportProgress;
        }
    }

    internal static RobotActionResult ToActionResult(string id, ScriptExecutionResult result)
    {
        var data = new Dictionary<string, object?>
        {
            ["scriptId"] = id,
            ["executedStepCount"] = result.ExecutedStepCount,
            ["lastCompletedStepIndex"] = result.LastCompletedStepIndex,
            ["failedStepIndex"] = result.Failure?.StepIndex,
            ["commandType"] = result.Failure?.CommandType,
            ["checkpoint"] = result.Failure?.Checkpoint
        };
        return result.Status switch
        {
            ScriptExecutionStatus.Completed => RobotActionResult.Completed("Script completed.", data),
            ScriptExecutionStatus.Cancelled => new RobotActionResult
            {
                Status = RobotActionExecutionStatus.Cancelled,
                Code = RobotActionErrorCodes.Cancelled,
                Message = "Script cancelled.",
                Data = data
            },
            _ => RobotActionResult.Failed(RobotActionErrorCodes.Failed, "Script execution failed.", data)
        };
    }
}
