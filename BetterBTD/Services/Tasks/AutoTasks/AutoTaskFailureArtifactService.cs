using System.Globalization;
using System.IO;
using System.Text;
using BetterBTD.Core.AutoTasks.Runtime;
using BetterBTD.Helpers;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Services.ChildSession;
using BetterBTD.Services.Diagnostics;

namespace BetterBTD.Services.Tasks.AutoTasks;

public sealed class AutoTaskFailureArtifactService : IAutoTaskFailureArtifactWriter
{
    private static readonly Lazy<AutoTaskFailureArtifactService> InstanceHolder =
        new(() => new AutoTaskFailureArtifactService());
    private static readonly object DirectoryCreationSyncRoot = new();

    private readonly string? _userRootDirectory;
    private readonly TimeProvider _timeProvider;
    private readonly Func<string> _sessionDirectoryNameProvider;
    private readonly IErrorLogUploadService _errorLogUploadService;

    private AutoTaskFailureArtifactService()
        : this(
            null,
            TimeProvider.System,
            () => ChildSessionRuntimeState.LogSessionDirectoryName,
            TencentClsErrorLogUploadService.Instance)
    {
    }

    internal AutoTaskFailureArtifactService(
        string? userRootDirectory,
        TimeProvider timeProvider,
        Func<string>? sessionDirectoryNameProvider = null,
        IErrorLogUploadService? errorLogUploadService = null)
    {
        _userRootDirectory = userRootDirectory;
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _sessionDirectoryNameProvider = sessionDirectoryNameProvider ?? (() => "Test-Session");
        _errorLogUploadService = errorLogUploadService ?? NullErrorLogUploadService.Instance;
    }

    public static AutoTaskFailureArtifactService Instance => InstanceHolder.Value;

    public async Task WriteAsync(
        AutoTaskExecutionResult result,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.Status != AutoTaskExecutionStatus.Failed)
        {
            throw new ArgumentException("Failure artifacts can only be written for failed tasks.", nameof(result));
        }

        var occurredAt = _timeProvider.GetLocalNow();
        var progress = result.FinalProgress;
        var taskKey = string.IsNullOrWhiteSpace(progress.TaskKey)
            ? progress.TaskKind.ToKey()
            : progress.TaskKey;
        var scriptDirectory = result.Failure?.ScriptFailure?.Failure?.ArtifactDirectory;
        var artifactDirectory = scriptDirectory ?? CreateUniqueArtifactDirectory(
            ResolveDateDirectory(occurredAt),
            $"{occurredAt:yyyyMMdd_HHmmss_fff}_{SanitizeFileName(taskKey)}");
        var observation = scriptDirectory is null
            ? ExecutionObservationScope.Current?.WriteTo(artifactDirectory)
            : "Script observation details: script.log";
        var log = BuildLog(result, occurredAt, observation);

        await File.WriteAllTextAsync(
                Path.Combine(artifactDirectory, "task.log"),
                log,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                cancellationToken)
            .ConfigureAwait(false);
        result.FailureArtifactDirectory = artifactDirectory;

        QueueErrorLogUpload(result, occurredAt, artifactDirectory, scriptDirectory, log);
    }

    private void QueueErrorLogUpload(
        AutoTaskExecutionResult result,
        DateTimeOffset occurredAt,
        string artifactDirectory,
        string? scriptDirectory,
        string taskLog)
    {
        var progress = result.FinalProgress;
        var failure = result.Failure;
        var phase = failure?.Phase.ToString() ?? progress.Phase.ToString();
        var checkpoint = failure?.Checkpoint ?? progress.CurrentCheckpoint ?? string.Empty;
        var uiState = (failure?.UiState ?? progress.CurrentUiState).ToString();
        var scriptCommand = failure?.ScriptFailure?.Failure?.CommandType
            ?? progress.ActiveScriptProgress?.CurrentCommandType
            ?? string.Empty;
        var scriptCheckpoint = failure?.ScriptFailure?.Failure?.Checkpoint
            ?? progress.ActiveScriptProgress?.CurrentCheckpoint
            ?? string.Empty;

        var combinedLog = BuildUploadLogText(taskLog, scriptDirectory);
        var observationImagePath = Path.Combine(artifactDirectory, "observation.png");
        if (!File.Exists(observationImagePath))
        {
            observationImagePath = null;
        }

        var metadata = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["task_kind"] = progress.TaskKind.ToString(),
            ["task_key"] = string.IsNullOrWhiteSpace(progress.TaskKey) ? progress.TaskKind.ToKey() : progress.TaskKey,
            ["phase"] = phase,
            ["checkpoint"] = checkpoint,
            ["ui_state"] = uiState,
            ["has_nested_script_failure"] = scriptDirectory is not null ? "true" : "false"
        };
        if (!string.IsNullOrWhiteSpace(scriptCommand))
        {
            metadata["script_command"] = scriptCommand;
        }
        if (!string.IsNullOrWhiteSpace(scriptCheckpoint))
        {
            metadata["script_checkpoint"] = scriptCheckpoint;
        }
        if (result.Exception is not null)
        {
            metadata["exception_type"] = result.Exception.GetBaseException().GetType().Name;
        }

        var fingerprint = $"autotask|{progress.TaskKind}|{phase}|{checkpoint}|{uiState}|{scriptCommand}|{scriptCheckpoint}";
        _errorLogUploadService.QueueUpload(new ErrorLogUploadRequest
        {
            Source = ErrorLogUploadSource.AutoTaskFailure,
            OccurredAt = occurredAt,
            FingerprintKey = fingerprint,
            Message = failure?.Message ?? progress.Message ?? string.Empty,
            LogText = combinedLog,
            ObservationImagePath = observationImagePath,
            Metadata = metadata
        });
    }

    private static string BuildUploadLogText(string taskLog, string? scriptDirectory)
    {
        if (string.IsNullOrWhiteSpace(scriptDirectory))
        {
            return taskLog;
        }

        var scriptLogPath = Path.Combine(scriptDirectory, "script.log");
        if (!File.Exists(scriptLogPath))
        {
            return taskLog;
        }

        try
        {
            var scriptLog = File.ReadAllText(scriptLogPath, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(scriptLog))
            {
                return taskLog;
            }

            return $"=== task.log ==={Environment.NewLine}{taskLog}{Environment.NewLine}=== script.log ==={Environment.NewLine}{scriptLog}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return taskLog;
        }
    }

    private string ResolveDateDirectory(DateTimeOffset occurredAt)
    {
        var segments = new[]
        {
            "Logs",
            "AutoTasks",
            "Errors",
            _sessionDirectoryNameProvider(),
            occurredAt.ToString("yyyyMMdd", CultureInfo.InvariantCulture)
        };

        return _userRootDirectory is null
            ? UserDataPathHelper.ResolveUserDataDirectory(segments)
            : UserDataPathHelper.ResolveDirectory(_userRootDirectory, segments);
    }

    private static string CreateUniqueArtifactDirectory(string parentDirectory, string baseName)
    {
        lock (DirectoryCreationSyncRoot)
        {
            for (var suffix = 0; ; suffix++)
            {
                var directoryName = suffix == 0 ? baseName : $"{baseName}_{suffix}";
                var directoryPath = Path.Combine(parentDirectory, directoryName);
                if (Directory.Exists(directoryPath))
                {
                    continue;
                }

                Directory.CreateDirectory(directoryPath);
                return directoryPath;
            }
        }
    }

    private static string BuildLog(
        AutoTaskExecutionResult result,
        DateTimeOffset occurredAt,
        string? observation)
    {
        var progress = result.FinalProgress;
        var failure = result.Failure;
        var builder = new StringBuilder();
        Append(builder, "OccurredAtLocal", occurredAt.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture));
        Append(builder, "OccurredAtUtc", occurredAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss.fff 'UTC'", CultureInfo.InvariantCulture));
        Append(builder, "TaskKey", progress.TaskKey);
        Append(builder, "TaskKind", progress.TaskKind.ToString());
        Append(builder, "Status", result.Status.ToString());
        Append(builder, "StartedAt", progress.StartedAt.ToString("O", CultureInfo.InvariantCulture));
        Append(builder, "FailedAt", progress.LastUpdatedAt.ToString("O", CultureInfo.InvariantCulture));
        Append(builder, "Phase", failure?.Phase.ToString() ?? progress.Phase.ToString());
        Append(builder, "Activity", progress.CurrentActivity.ToString());
        Append(builder, "Checkpoint", failure?.Checkpoint ?? progress.CurrentCheckpoint);
        Append(builder, "Attempt", (failure?.Attempt ?? progress.CurrentAttempt).ToString(CultureInfo.InvariantCulture));
        Append(builder, "UiState", (failure?.UiState ?? progress.CurrentUiState).ToString());
        Append(builder, "LoopIteration", progress.LoopIteration.ToString(CultureInfo.InvariantCulture));
        Append(builder, "CompletedStageCount", progress.CompletedStageCount.ToString(CultureInfo.InvariantCulture));
        Append(builder, "ConsecutiveNavigationFailures", progress.ConsecutiveNavigationFailures.ToString(CultureInfo.InvariantCulture));
        Append(builder, "ActiveScript", progress.ActiveScriptPath);
        Append(builder, "ActiveScriptDisplayName", progress.ActiveScriptDisplayName);
        Append(builder, "ScriptRuntimeLog", progress.ActiveScriptProgress?.RuntimeLogFilePath ?? string.Empty);
        Append(builder, "ScriptStepIndex", progress.ActiveScriptProgress?.CurrentStepIndex.ToString(CultureInfo.InvariantCulture) ?? string.Empty);
        Append(builder, "ScriptCommand", progress.ActiveScriptProgress?.CurrentCommandType ?? string.Empty);
        Append(builder, "ScriptCheckpoint", progress.ActiveScriptProgress?.CurrentCheckpoint ?? string.Empty);
        Append(builder, "Message", failure?.Message ?? progress.Message);
        Append(builder, "LastUiSummary", progress.LastUiSnapshot?.Summary ?? string.Empty);
        if (observation is not null)
            builder.AppendLine(observation);

        if (result.Exception is not null)
        {
            builder.AppendLine();
            builder.AppendLine("Exception:");
            builder.AppendLine(result.Exception.ToString());
        }

        return builder.ToString();
    }

    private static void Append(StringBuilder builder, string name, string? value)
    {
        builder.Append(name).Append(": ").AppendLine(value ?? string.Empty);
    }

    private static string SanitizeFileName(string value)
    {
        var invalidCharacters = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder(value.Length);
        foreach (var character in value)
        {
            builder.Append(invalidCharacters.Contains(character) ? '_' : character);
        }

        return string.IsNullOrWhiteSpace(builder.ToString()) ? "task" : builder.ToString();
    }
}
