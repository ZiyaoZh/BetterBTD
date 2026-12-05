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
    public async Task WriteAsync_CreatesTimestampedLogAndGameScreenshot()
    {
        var userRoot = CreateTemporaryDirectory();
        var occurredAt = new DateTimeOffset(2026, 9, 2, 14, 35, 12, 345, TimeSpan.FromHours(8));
        var service = new AutoTaskFailureArtifactService(
            userRoot,
            new FixedTimeProvider(occurredAt),
            CreateTestFrame,
            () => "Primary-Session-42");

        try
        {
            await service.WriteAsync(CreateFailedResult());

            var artifactDirectory = Assert.Single(Directory.GetDirectories(
                Path.Combine(userRoot, "Logs", "AutoTasks", "Errors", "Primary-Session-42", "20260902")));
            Assert.Equal("20260902_143512_345_collection", Path.GetFileName(artifactDirectory));

            var screenshotPath = Path.Combine(artifactDirectory, "game.png");
            var logPath = Path.Combine(artifactDirectory, "task.log");
            Assert.True(File.Exists(screenshotPath));
            using var screenshot = Cv2.ImRead(screenshotPath);
            Assert.False(screenshot.Empty());
            Assert.Equal(4, screenshot.Width);
            Assert.Equal(3, screenshot.Height);

            var log = await File.ReadAllTextAsync(logPath);
            Assert.Contains("OccurredAtLocal: 2026-09-02 14:35:12.345 +08:00", log);
            Assert.Contains("TaskKind: Collection", log);
            Assert.Contains("Checkpoint: StuckUiRecovery", log);
            Assert.Contains("UiState: Loading", log);
            Assert.Contains("Message: Game UI did not change.", log);
            Assert.Contains("ScreenshotStatus: Saved", log);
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
        var service = new AutoTaskFailureArtifactService(userRoot, TimeProvider.System, CreateTestFrame);
        using var observation = ExecutionObservationScope.Begin(true);
        Assert.NotNull(observation);
        using var recognized = new Mat(4, 5, MatType.CV_8UC3, new Scalar(31, 42, 53));
        observation.Capture(recognized, 41, DateTimeOffset.UtcNow);
        var result = CreateFailedResult();
        try
        {
            await service.WriteAsync(result);

            var directory = Assert.IsType<string>(result.FailureArtifactDirectory);
            using var saved = Cv2.ImRead(Path.Combine(directory, "observation.png"));
            Assert.Equal(recognized.Size(), saved.Size());
            Assert.Equal(0d, Cv2.Norm(recognized, saved, NormTypes.INF));
            using var latest = Cv2.ImRead(Path.Combine(directory, "game.png"));
            Assert.NotEqual(latest.Size(), saved.Size());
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
        var service = new AutoTaskFailureArtifactService(userRoot, TimeProvider.System, CreateTestFrame);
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
            new FixedTimeProvider(DateTimeOffset.UtcNow),
            () => null);

        try
        {
            await service.WriteAsync(CreateFailedResult());

            var logPath = Assert.Single(Directory.GetFiles(userRoot, "task.log", SearchOption.AllDirectories));
            var log = await File.ReadAllTextAsync(logPath);
            Assert.Contains("ScreenshotStatus: Failed: no current game frame was available.", log);
            Assert.Empty(Directory.GetFiles(userRoot, "*.png", SearchOption.AllDirectories));
        }
        finally
        {
            Directory.Delete(userRoot, recursive: true);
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
