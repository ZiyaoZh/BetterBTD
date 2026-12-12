using System.IO;
using BetterBTD.Core.GameControl;
using BetterBTD.Services.Diagnostics;
using OpenCvSharp;
using BetterBTD.Core.ScriptExecution;
using BetterBTD.Core.ScriptExecution.Runtime;
using BetterBTD.Models.ScriptEditor;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Tests.TestDoubles;

namespace BetterBTD.Tests.ScriptExecution;

public sealed class ScriptTaskFlowExecutorGameControlTests
{
    [Fact]
    public async Task RequestStop_CancelsRunningScriptBeforeReleasingLease()
    {
        var leaseCoordinator = new GameControlLeaseCoordinator();
        var input = new RecordingScriptInputService();
        var executor = new ScriptTaskFlowExecutor(leaseCoordinator);
        var waitInstruction = new ScriptInstructionDocument
        {
            CommandType = ScriptCommandType.Wait.ToString(),
            WaitMode = WaitModeType.Time.ToString(),
            WaitTimeMilliseconds = int.MaxValue
        };
        var taskFlow = new ScriptTaskFlow
        {
            SourceFilePath = "wait-test.json",
            Document = new ScriptDocument
            {
                Instructions = [waitInstruction]
            },
            Steps =
            [
                new ScriptTaskFlowStep
                {
                    Index = 0,
                    CommandType = ScriptCommandType.Wait,
                    Instruction = waitInstruction
                }
            ],
            MonkeyObjectsByBindingId = new Dictionary<string, ScriptMonkeyObjectDocument>()
        };
        var options = new ScriptExecutionOptions
        {
            RequireCaptureService = false,
            RequireTargetWindow = false,
            RuntimeServices = new ScriptExecutionRuntimeServices
            {
                Capture = new NullScriptCaptureService(),
                Input = input,
                GameStageState = new QueueGameStageStateService([null])
            }
        };

        var executionTask = executor.ExecuteAsync(taskFlow, options);
        await WaitUntilAsync(() => executor.IsRunning);

        Assert.True(executor.RequestStop());
        var result = await executionTask.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(ScriptExecutionStatus.Cancelled, result.Status);
        Assert.False(executor.IsRunning);
        Assert.False(leaseCoordinator.HasActiveLease);
        Assert.Equal(1, input.ReleaseAllKeysCallCount);
    }

    [Fact]
    public async Task InputReleaseFailure_PoisonsLeaseWithoutOverridingExecutionResult()
    {
        var leaseCoordinator = new GameControlLeaseCoordinator();
        var input = new RecordingScriptInputService
        {
            ReleaseAllKeysException = new InvalidOperationException("release failed")
        };
        var executor = new ScriptTaskFlowExecutor(leaseCoordinator);
        var taskFlow = new ScriptTaskFlow
        {
            SourceFilePath = "empty-test.json",
            Document = new ScriptDocument(),
            Steps = [],
            MonkeyObjectsByBindingId = new Dictionary<string, ScriptMonkeyObjectDocument>()
        };
        var options = new ScriptExecutionOptions
        {
            RequireCaptureService = false,
            RequireTargetWindow = false,
            RuntimeServices = new ScriptExecutionRuntimeServices
            {
                Capture = new NullScriptCaptureService(),
                Input = input,
                GameStageState = new QueueGameStageStateService([null])
            }
        };

        var result = await executor.ExecuteAsync(taskFlow, options);

        Assert.Equal(ScriptExecutionStatus.Completed, result.Status);
        Assert.Equal(1, input.ReleaseAllKeysCallCount);
        Assert.True(leaseCoordinator.IsPoisoned);
        Assert.False(leaseCoordinator.HasActiveLease);
        Assert.False(executor.IsRunning);
    }

    [Fact]
    public async Task ExecuteAsync_ExecutesOnlyRequestedSegmentIncludingFreeplayBoundary()
    {
        var leaseCoordinator = new GameControlLeaseCoordinator();
        var input = new RecordingScriptInputService();
        var executor = new ScriptTaskFlowExecutor(leaseCoordinator);
        var instructions = new[]
        {
            new ScriptInstructionDocument { CommandType = ScriptCommandType.Comment.ToString() },
            new ScriptInstructionDocument { CommandType = ScriptCommandType.FreeplayBoundary.ToString() },
            new ScriptInstructionDocument { CommandType = ScriptCommandType.Comment.ToString() }
        };
        var taskFlow = new ScriptTaskFlow
        {
            SourceFilePath = "freeplay-boundary-test.json",
            Document = new ScriptDocument { Instructions = [.. instructions] },
            Steps =
            [
                new ScriptTaskFlowStep { Index = 0, CommandType = ScriptCommandType.Comment, Instruction = instructions[0] },
                new ScriptTaskFlowStep { Index = 1, CommandType = ScriptCommandType.FreeplayBoundary, Instruction = instructions[1] },
                new ScriptTaskFlowStep { Index = 2, CommandType = ScriptCommandType.Comment, Instruction = instructions[2] }
            ],
            MonkeyObjectsByBindingId = new Dictionary<string, ScriptMonkeyObjectDocument>()
        };

        var result = await executor.ExecuteAsync(
            taskFlow,
            new ScriptExecutionOptions
            {
                StartStepIndex = 1,
                EndStepIndexExclusive = 2,
                RequireCaptureService = false,
                RequireTargetWindow = false,
                RuntimeServices = new ScriptExecutionRuntimeServices
                {
                    Capture = new NullScriptCaptureService(),
                    Input = input,
                    GameStageState = new QueueGameStageStateService(
                        [null],
                        [],
                        [],
                        [
                            new ScriptFreeplayUiSnapshot
                            {
                                Stage = ScriptFreeplayUiStage.VictoryStats,
                                ActionCoordinate = new System.Windows.Point(960, 910)
                            },
                            new ScriptFreeplayUiSnapshot
                            {
                                Stage = ScriptFreeplayUiStage.VictoryRewards,
                                ActionCoordinate = new System.Windows.Point(1220, 845)
                            },
                            new ScriptFreeplayUiSnapshot
                            {
                                Stage = ScriptFreeplayUiStage.FreeplayIntro,
                                ActionCoordinate = new System.Windows.Point(960, 760)
                            },
                            new ScriptFreeplayUiSnapshot
                            {
                                Stage = ScriptFreeplayUiStage.InLevel
                            }
                        ])
                }
            });

        Assert.Equal(ScriptExecutionStatus.Completed, result.Status);
        Assert.Equal(1, result.ExecutedStepCount);
        Assert.Equal(1, result.LastCompletedStepIndex);
        Assert.Equal(3, input.Clicks.Count);
        Assert.Empty(input.PressedKeys);
        Assert.False(leaseCoordinator.HasActiveLease);
    }

    [Fact]
    public async Task InstructionFailure_PreservesDiagnosticMessageAndPropagatesLocalizationMetadata()
    {
        var instruction = new ScriptInstructionDocument
        {
            CommandType = ScriptCommandType.Wait.ToString(),
            WaitMode = WaitModeType.CoordinateColor.ToString(),
            WaitColorHex = "invalid-color"
        };

        var result = await ExecuteSingleInstructionAsync(instruction, new NullScriptCaptureService());

        Assert.Equal(ScriptExecutionStatus.Failed, result.Status);
        var failure = Assert.IsType<ScriptExecutionFailureDetails>(result.Failure);
        Assert.Equal(0, failure.StepIndex);
        Assert.Equal("WaitColorHex", failure.Checkpoint);
        Assert.Equal("Unsupported wait color 'invalid-color'. Expected format '#RRGGBB'.", failure.Message);
        Assert.Equal("Editor.Runtime.Error.InvalidWaitColor", failure.MessageKey);
        Assert.Equal(new object?[] { "invalid-color" }, failure.MessageArguments);
        var exception = Assert.IsType<ScriptExecutionException>(result.Exception);
        Assert.Equal(exception.Message, failure.Message);
        Assert.Equal(exception.MessageKey, failure.MessageKey);
        Assert.Equal(exception.MessageArguments, failure.MessageArguments);
    }

    [Fact]
    public async Task RuntimeFailureWithoutLocalizationMetadata_PreservesOriginalExceptionAndMessage()
    {
        var expectedException = new InvalidOperationException("Capture backend failed.");
        var instruction = new ScriptInstructionDocument { CommandType = ScriptCommandType.Comment.ToString() };

        var result = await ExecuteSingleInstructionAsync(instruction, new FailingCaptureService(expectedException));

        Assert.Equal(ScriptExecutionStatus.Failed, result.Status);
        Assert.Same(expectedException, result.Exception);
        var failure = Assert.IsType<ScriptExecutionFailureDetails>(result.Failure);
        Assert.Equal(expectedException.Message, failure.Message);
        Assert.Empty(failure.MessageKey);
        Assert.Empty(failure.MessageArguments);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RuntimeLoggingArchive_UsesScriptScopeAndIgnoresFramesFromParent(bool runtimeLoggingEnabled)
    {
        using var parent = ExecutionObservationScope.Begin(enabled: true, isolated: true);
        Assert.NotNull(parent);
        using var frame = new Mat(2, 2, MatType.CV_8UC3, Scalar.White);
        parent.Capture(frame, 42, DateTimeOffset.UtcNow);

        var instruction = new ScriptInstructionDocument
        {
            CommandType = ScriptCommandType.Wait.ToString(),
            WaitMode = WaitModeType.CoordinateColor.ToString(),
            WaitColorHex = "invalid-color"
        };
        var result = await ExecuteSingleInstructionAsync(instruction, new NullScriptCaptureService(), runtimeLoggingEnabled);

        Assert.Equal(ScriptExecutionStatus.Failed, result.Status);
        var failure = Assert.IsType<ScriptExecutionFailureDetails>(result.Failure);
        var finalProgress = Assert.IsType<ScriptExecutionProgressSnapshot>(result.FinalProgress);
        Assert.Same(parent, ExecutionObservationScope.Current);
        Assert.Equal(42L, parent.GetEvidence()?.Sequence);
        if (!runtimeLoggingEnabled)
        {
            Assert.Null(failure.ArtifactDirectory);
            Assert.Equal(string.Empty, finalProgress.RuntimeLogFilePath);
            return;
        }

        Assert.False(string.IsNullOrWhiteSpace(finalProgress.RuntimeLogFilePath));
        Assert.True(File.Exists(finalProgress.RuntimeLogFilePath));
        var directory = Assert.IsType<string>(failure.ArtifactDirectory);
        var logPath = Path.Combine(directory, "script.log");
        try
        {
            var log = File.ReadAllText(logPath);
            Assert.Contains("Checkpoint: WaitColorHex", log);
            Assert.Contains("ObservationStep=Step 1 (Wait)", log);
            Assert.Contains("No observation in this step", log);
            Assert.False(File.Exists(Path.Combine(directory, "observation.png")));
        }
        finally
        {
            if (File.Exists(logPath))
            {
                File.Delete(logPath);
            }

            if (Directory.Exists(directory))
            {
                Directory.Delete(directory);
            }

            if (File.Exists(finalProgress.RuntimeLogFilePath))
            {
                File.Delete(finalProgress.RuntimeLogFilePath);
            }
        }
    }

    [Fact]
    public void RuntimeLogger_WhenFileLoggingDisabled_EmitsEntriesWithoutWritingFile()
    {
        var entries = new List<ScriptExecutionRuntimeLogEntry>();
        using var logger = new ScriptExecutionRuntimeLogger("demo.json", enableFileLogging: false);
        logger.EntryAdded += (_, entry) => entries.Add(entry);

        logger.Info(ScriptExecutionRuntimeLogCategory.Session, "In-memory only");

        Assert.Equal(string.Empty, logger.FilePath);
        var entry = Assert.Single(entries);
        Assert.Equal("In-memory only", entry.Message);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public async Task ExecuteAsync_ScriptFailureUploadRespectsSuppressStandaloneFlag(
        bool suppressStandaloneErrorUpload,
        int expectedUploads)
    {
        var uploaded = new List<ErrorLogUploadRequest>();
        var uploader = new RecordingUploadService(uploaded.Add);
        var instruction = new ScriptInstructionDocument
        {
            CommandType = ScriptCommandType.Wait.ToString(),
            WaitMode = WaitModeType.CoordinateColor.ToString(),
            WaitColorHex = "invalid-color"
        };
        var taskFlow = ScriptTaskFlowService.Instance.Build(new ScriptDocument { Instructions = [instruction] });
        var result = await new ScriptTaskFlowExecutor(
            new GameControlLeaseCoordinator(),
            isRuntimeLoggingEnabled: () => true,
            errorLogUploadService: uploader).ExecuteAsync(
            taskFlow,
            new ScriptExecutionOptions
            {
                RequireCaptureService = true,
                RequireTargetWindow = false,
                SuppressStandaloneErrorUpload = suppressStandaloneErrorUpload,
                RuntimeServices = new ScriptExecutionRuntimeServices
                {
                    Capture = new NullScriptCaptureService(),
                    Input = new RecordingScriptInputService(),
                    GameStageState = new QueueGameStageStateService([])
                }
            });

        try
        {
            Assert.Equal(ScriptExecutionStatus.Failed, result.Status);
            Assert.Equal(expectedUploads, uploaded.Count);
            if (expectedUploads == 1)
            {
                Assert.Equal(ErrorLogUploadSource.ScriptFailure, uploaded[0].Source);
                Assert.Contains("Checkpoint: WaitColorHex", uploaded[0].LogText);
            }
        }
        finally
        {
            var artifactDir = result.Failure?.ArtifactDirectory;
            if (!string.IsNullOrWhiteSpace(artifactDir) && Directory.Exists(artifactDir))
            {
                Directory.Delete(artifactDir, recursive: true);
            }

            var runtimeLogPath = result.FinalProgress?.RuntimeLogFilePath;
            if (!string.IsNullOrWhiteSpace(runtimeLogPath) && File.Exists(runtimeLogPath))
            {
                File.Delete(runtimeLogPath);
            }
        }
    }

    private sealed class RecordingUploadService(Action<ErrorLogUploadRequest> onQueue) : IErrorLogUploadService
    {
        public void QueueUpload(ErrorLogUploadRequest request) => onQueue(request);

        public Task<bool> UploadAsync(ErrorLogUploadRequest request, CancellationToken cancellationToken = default)
            => Task.FromResult(true);

        public Task FlushAsync(TimeSpan timeout) => Task.CompletedTask;

        public void SetTestApiMode(bool enabled)
        {
        }
    }

    private static Task<ScriptExecutionResult> ExecuteSingleInstructionAsync(
        ScriptInstructionDocument instruction,
        IScriptCaptureService capture,
        bool runtimeLoggingEnabled = false)
    {
        var taskFlow = ScriptTaskFlowService.Instance.Build(new ScriptDocument { Instructions = [instruction] });
        return new ScriptTaskFlowExecutor(new GameControlLeaseCoordinator(), () => runtimeLoggingEnabled).ExecuteAsync(
            taskFlow,
            new ScriptExecutionOptions
            {
                RequireCaptureService = true,
                RequireTargetWindow = false,
                RuntimeServices = new ScriptExecutionRuntimeServices
                {
                    Capture = capture,
                    Input = new RecordingScriptInputService(),
                    GameStageState = new QueueGameStageStateService([])
                }
            });
    }

    private sealed class FailingCaptureService(Exception exception) : IScriptCaptureService
    {
        public bool IsRunning => throw exception;

        public bool TryGetCurrentWindowInfo(out BetterBTD.Models.GameWindowInfo windowInfo)
            => throw new NotSupportedException();

        public bool TryCaptureFrame(out BetterBTD.Models.GameWindowInfo windowInfo, out OpenCvSharp.Mat frame)
            => throw new NotSupportedException();
    }

    private static async Task WaitUntilAsync(Func<bool> predicate)
    {
        using var cancellationSource = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        while (!predicate())
        {
            await Task.Delay(10, cancellationSource.Token);
        }
    }
}
