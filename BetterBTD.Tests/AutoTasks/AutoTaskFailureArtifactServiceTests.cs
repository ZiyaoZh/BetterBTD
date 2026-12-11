using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.GameElements;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Services.Diagnostics;
using BetterBTD.Services.Tasks.AutoTasks;
using OpenCvSharp;

namespace BetterBTD.Tests.AutoTasks;

public sealed class AutoTaskFailureArtifactServiceTests
{
    [Fact]
    public async Task WriteAsync_CreatesOnlyTimestampedLogWithoutObservationScope()
    {
        var userRoot = CreateTemporaryDirectory();
        var occurredAt = new DateTimeOffset(2026, 9, 2, 14, 35, 12, 345, TimeSpan.FromHours(8));
        var service = new AutoTaskFailureArtifactService(
            userRoot,
            new FixedTimeProvider(occurredAt),
            () => "Primary-Session-42");

        try
        {
            await service.WriteAsync(CreateFailedResult());

            var artifactDirectory = Assert.Single(Directory.GetDirectories(
                Path.Combine(userRoot, "Logs", "AutoTasks", "Errors", "Primary-Session-42", "20260902")));
            Assert.Equal("20260902_143512_345_collection", Path.GetFileName(artifactDirectory));

            var logPath = Assert.Single(Directory.GetFiles(artifactDirectory));
            Assert.Equal("task.log", Path.GetFileName(logPath));
            var log = await File.ReadAllTextAsync(logPath);
            Assert.Contains("OccurredAtLocal: 2026-09-02 14:35:12.345 +08:00", log);
            Assert.Contains("TaskKind: Collection", log);
            Assert.Contains("Checkpoint: StuckUiRecovery", log);
            Assert.Contains("UiState: Loading", log);
            Assert.Contains("Message: Game UI did not change.", log);
            Assert.Contains("System.InvalidOperationException: recovery failed", log);
        }
        finally
        {
            Directory.Delete(userRoot, recursive: true);
        }
    }

    [Fact]
    public async Task WriteAsync_SavesRecognitionPixelsEvenWhenCaptureHasAdvanced()
    {
        var userRoot = CreateTemporaryDirectory();
        var service = new AutoTaskFailureArtifactService(userRoot, TimeProvider.System);
        using var observation = ExecutionObservationScope.Begin(true);
        Assert.NotNull(observation);
        using var recognized = new Mat(4, 5, MatType.CV_8UC3, new Scalar(31, 42, 53));
        observation.Capture(recognized, 41, DateTimeOffset.UtcNow);
        using var expected = recognized.Clone();
        recognized.SetTo(Scalar.Black);
        var result = CreateFailedResult();
        try
        {
            await service.WriteAsync(result);

            var directory = Assert.IsType<string>(result.FailureArtifactDirectory);
            using var saved = Cv2.ImRead(Path.Combine(directory, "observation.png"));
            Assert.Equal(recognized.Size(), saved.Size());
            Assert.Equal(0d, Cv2.Norm(expected, saved, NormTypes.INF));
            Assert.Equal("observation.png", Path.GetFileName(Assert.Single(Directory.GetFiles(directory, "*.png"))));
            Assert.Contains("SourceFrameSequence=41", await File.ReadAllTextAsync(Path.Combine(directory, "task.log")));
        }
        finally
        {
            Directory.Delete(userRoot, recursive: true);
        }
    }

    [Fact]
    public async Task WriteAsync_UsesNestedScriptArchiveAndPreservesItsObservation()
    {
        var userRoot = CreateTemporaryDirectory();
        var directory = Directory.CreateDirectory(Path.Combine(userRoot, "script")).FullName;
        var service = new AutoTaskFailureArtifactService(userRoot, TimeProvider.System);
        var result = CreateFailedResult(new ScriptExecutionResult
        {
            Status = ScriptExecutionStatus.Failed,
            ExecutedStepCount = 0,
            LastCompletedStepIndex = -1,
            Failure = new ScriptExecutionFailureDetails { ArtifactDirectory = directory }
        });
        try
        {
            var imagePath = Path.Combine(directory, "observation.png");
            using var scriptFrame = CreateTestFrame();
            Assert.True(Cv2.ImWrite(imagePath, scriptFrame));
            var original = await File.ReadAllBytesAsync(imagePath);
            await service.WriteAsync(result);

            Assert.Equal(directory, result.FailureArtifactDirectory);
            Assert.Equal(original, await File.ReadAllBytesAsync(imagePath));
            Assert.Equal(Path.Combine(directory, "task.log"),
                Assert.Single(Directory.GetFiles(userRoot, "task.log", SearchOption.AllDirectories)));
        }
        finally
        {
            Directory.Delete(userRoot, recursive: true);
        }
    }

    [Fact]
    public async Task WriteAsync_WhenFrameIsUnavailable_StillWritesFailureLog()
    {
        var userRoot = CreateTemporaryDirectory();
        var service = new AutoTaskFailureArtifactService(
            userRoot,
            TimeProvider.System);
        using var observation = ExecutionObservationScope.Begin(true);
        Assert.NotNull(observation);
        observation.FrameUnavailable();

        try
        {
            await service.WriteAsync(CreateFailedResult());

            var logPath = Assert.Single(Directory.GetFiles(userRoot, "task.log", SearchOption.AllDirectories));
            var log = await File.ReadAllTextAsync(logPath);
            Assert.Contains("ObservationResult=Frame acquisition failed", log);
            Assert.Empty(Directory.GetFiles(userRoot, "*.png", SearchOption.AllDirectories));
        }
        finally
        {
            Directory.Delete(userRoot, recursive: true);
        }
    }

    [Fact]
    public async Task WriteAsync_NestedScriptFailure_QueuesSingleMergedErrorUploadWithObservation()
    {
        var userRoot = CreateTemporaryDirectory();
        var directory = Directory.CreateDirectory(Path.Combine(userRoot, "script")).FullName;
        var uploader = new RecordingErrorLogUploadService();
        var service = new AutoTaskFailureArtifactService(
            userRoot,
            TimeProvider.System,
            errorLogUploadService: uploader);
        var result = CreateFailedResult(new ScriptExecutionResult
        {
            Status = ScriptExecutionStatus.Failed,
            ExecutedStepCount = 2,
            LastCompletedStepIndex = 1,
            Failure = new ScriptExecutionFailureDetails
            {
                ArtifactDirectory = directory,
                CommandType = "PlaceMonkey",
                Checkpoint = "WaitPlacement"
            }
        });

        try
        {
            var scriptLogPath = Path.Combine(directory, "script.log");
            var imagePath = Path.Combine(directory, "observation.png");
            await File.WriteAllTextAsync(scriptLogPath, "Script: C:\\Users\\Alice\\demo.json\nStepIndex: 2");
            using var frame = CreateTestFrame();
            Assert.True(Cv2.ImWrite(imagePath, frame));

            await service.WriteAsync(result);

            var request = Assert.Single(uploader.Requests);
            Assert.Equal(ErrorLogUploadSource.AutoTaskFailure, request.Source);
            Assert.Equal(imagePath, request.ObservationImagePath);
            Assert.Contains("=== task.log ===", request.LogText);
            Assert.Contains("=== script.log ===", request.LogText);
            Assert.Contains("StepIndex: 2", request.LogText);
            Assert.NotNull(request.Metadata);
            Assert.Equal("true", request.Metadata["has_nested_script_failure"]);
            Assert.Equal("PlaceMonkey", request.Metadata["script_command"]);
        }
        finally
        {
            Directory.Delete(userRoot, recursive: true);
        }
    }

    private sealed class RecordingErrorLogUploadService : IErrorLogUploadService
    {
        public List<ErrorLogUploadRequest> Requests { get; } = [];

        public void QueueUpload(ErrorLogUploadRequest request) => Requests.Add(request);

        public Task<bool> UploadAsync(ErrorLogUploadRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            return Task.FromResult(true);
        }

        public Task FlushAsync(TimeSpan timeout) => Task.CompletedTask;

        public void SetTestApiMode(bool enabled)
        {
        }
    }

    private static AutoTaskExecutionResult CreateFailedResult(ScriptExecutionResult? scriptFailure = null)
    {
        return new AutoTaskExecutionResult
        {
            Status = AutoTaskExecutionStatus.Failed,
            FinalProgress = new AutoTaskProgressSnapshot
            {
                TaskKey = "collection",
                TaskKind = AutoTaskKind.Collection,
                RunState = AutoTaskRunState.Failed,
                Phase = AutoTaskPhase.PreparingStage,
                CurrentUiState = GameUiStateId.Loading,
                LoopIteration = 7,
                Message = "Game UI did not change."
            },
            Failure = new AutoTaskFailureDetails
            {
                ScriptFailure = scriptFailure,
                Phase = AutoTaskPhase.PreparingStage,
                UiState = GameUiStateId.Loading,
                Checkpoint = "StuckUiRecovery",
                Attempt = 2,
                Message = "Game UI did not change."
            },
            Exception = new InvalidOperationException("recovery failed")
        };
    }

    private static Mat CreateTestFrame()
    {
        return new Mat(3, 4, MatType.CV_8UC3, new Scalar(10, 20, 30));
    }

    private static string CreateTemporaryDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "BetterBTD.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();

        public override TimeZoneInfo LocalTimeZone { get; } =
            TimeZoneInfo.CreateCustomTimeZone("Test", now.Offset, "Test", "Test");
    }
}
