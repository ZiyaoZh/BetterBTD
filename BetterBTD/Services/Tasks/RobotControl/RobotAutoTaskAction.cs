using System.IO;
using System.Text.Json;
using BetterBTD.Core.AutoTasks;
using BetterBTD.Core.RobotControl;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.RobotControl;
using BetterBTD.Services.Settings;

namespace BetterBTD.Services.Tasks.RobotControl;

internal sealed class RobotAutoTaskAction : IRobotGameAction
{
    internal static IReadOnlyList<string> GetTasks() =>
    [
        AutoTaskKind.GoldBalloon.ToKey(),
        AutoTaskKind.BlackBorder.ToKey(),
        AutoTaskKind.LoopStage.ToKey(),
        AutoTaskKind.MonkeyXp.ToKey(),
        AutoTaskKind.Race.ToKey()
    ];

    public string Key => Metadata.Key;

    public RobotActionMetadata Metadata { get; } = new()
    {
        Key = "run_auto_task",
        DisplayName = "Run configured automatic task",
        Parameters = [new()
        {
            Key = "taskKey",
            DisplayName = "Task key",
            Type = RobotActionParameterType.Enum,
            AllowedValues = GetTasks()
        }, new() { Key = "options", Type = RobotActionParameterType.Object, IsRequired = false }],
        TimeoutMs = 24 * 60 * 60 * 1000
    };

    internal static string? ResolveTaskKey(RobotActionRequest request) =>
        RobotActionParameterReader.TryGetString(request.Parameters, "taskKey", out var key)
            ? GetTasks().FirstOrDefault(candidate => string.Equals(candidate, key, StringComparison.OrdinalIgnoreCase))
            : null;

    public async Task<RobotActionPrecheckResult> CheckAsync(
        RobotActionContext context, RobotActionRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (ResolveTaskKey(request) is not { } key || request.Parameters.Keys.Any(k => k is not ("taskKey" or "options")))
            return RobotActionPrecheckResult.Reject(RobotActionErrorCodes.InvalidParameter, "Expected taskKey and optional options.");
        if (context.Configuration is null)
            return RobotActionPrecheckResult.Reject(RobotActionErrorCodes.InvalidGameState, "Task configuration unavailable.");
        try
        {
            var options = request.Parameters.TryGetValue("options", out var supplied)
                ? JsonSerializer.SerializeToElement(supplied) : JsonSerializer.SerializeToElement(new { });
            context.PreparedTask = await context.Configuration.PrepareAsync(key, options, cancellationToken).ConfigureAwait(false);
            return RobotActionPrecheckResult.Success($"Preparing {key}.");
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return RobotActionPrecheckResult.Reject(RobotActionErrorCodes.InvalidParameter, "Cannot read script or task data.");
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return RobotActionPrecheckResult.Reject(RobotActionErrorCodes.InvalidParameter, ex.Message);
        }
    }

    public async Task<RobotActionResult> ExecuteAsync(
        RobotActionContext context, RobotActionRequest request, IProgress<RobotActionProgress> progress,
        CancellationToken cancellationToken = default)
    {
        if (ResolveTaskKey(request) is not { } key || context.PreparedTask is not { } task)
        {
            return RobotActionResult.Failed(RobotActionErrorCodes.InvalidParameter, "Automatic task unavailable.");
        }

        var coordinator = AutoTaskCoordinator.Instance;
        void Report(object? sender, AutoTaskProgressSnapshot snapshot) =>
            progress.Report(new RobotActionProgress
            {
                OperationId = context.OperationId,
                Action = Key,
                Data = new Dictionary<string, object?>
                {
                    ["taskKey"] = key,
                    ["runState"] = snapshot.RunState,
                    ["phase"] = snapshot.Phase,
                    ["activity"] = snapshot.CurrentActivity,
                    ["uiState"] = snapshot.CurrentUiState,
                    ["scriptName"] = task.ScriptName ?? snapshot.ActiveScriptDisplayName,
                    ["scriptId"] = task.ScriptName is null ? null : task.VariantKey,
                    ["map"] = task.ScriptMap,
                    ["maxRuns"] = task.MaxRuns,
                    ["currentRound"] = snapshot.LastUiSnapshot?.StageState?.Round,
                    ["elapsedSeconds"] = (int)(DateTimeOffset.UtcNow - snapshot.StartedAt).TotalSeconds,
                    ["completedStageCount"] = snapshot.CompletedStageCount
                },
                Message = $"{key} / {snapshot.RunState} / {snapshot.Phase} / {snapshot.CurrentActivity} / " +
                          $"{snapshot.CurrentUiState} / {snapshot.CompletedStageCount} completed"
            });

        coordinator.ProgressChanged += Report;
        try
        {
            var options = ConfigurationService.Instance.GetAutoTaskExecutionOptions();
            var result = await coordinator.ExecuteRobotTaskAsync(task, options, cancellationToken).ConfigureAwait(false);
            context.ObservedSnapshot = result.FinalProgress.LastUiSnapshot;
            return ToActionResult(key, result);
        }
        finally
        {
            coordinator.ProgressChanged -= Report;
        }
    }

    internal static RobotActionResult ToActionResult(string key, AutoTaskExecutionResult result)
    {
        var data = new Dictionary<string, object?>
        {
            ["taskKey"] = key,
            ["phase"] = result.FinalProgress.Phase.ToString(),
            ["completedStageCount"] = result.FinalProgress.CompletedStageCount
        };
        return result.Status switch
        {
            AutoTaskExecutionStatus.Completed => RobotActionResult.Completed($"{key} completed.", data),
            AutoTaskExecutionStatus.Cancelled => new RobotActionResult
            {
                Status = RobotActionExecutionStatus.Cancelled,
                Code = RobotActionErrorCodes.Cancelled,
                Message = $"{key} cancelled.",
                Data = data
            },
            _ => RobotActionResult.Failed(RobotActionErrorCodes.Failed,
                result.Failure?.MessageKey ?? $"{key} failed.", data)
        };
    }
}
