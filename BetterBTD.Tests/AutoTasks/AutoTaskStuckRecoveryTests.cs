using System.Text.Json;
using BetterBTD.Core.AutoTasks;
using BetterBTD.Core.AutoTasks.Runtime;
using BetterBTD.Core.AutoTasks.Strategies;
using BetterBTD.Models;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.GameElements;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Services.Tasks.AutoTasks;
using BetterBTD.Services.Settings;

namespace BetterBTD.Tests.AutoTasks;

public sealed class AutoTaskStuckRecoveryTests
{
    [Fact]
    public void Configuration_LoadsLegacyAutomationSettingsAndSavesCurrentOptions()
    {
        var directory = Directory.CreateTempSubdirectory("BetterBTD.Tests.");
        var path = Path.Combine(directory.FullName, "appsettings.json");
        try
        {
            File.WriteAllText(path, """
                {
                    "CollectionMapSearchModeButtonPositionName": "First",
                    "GoldBalloonMapSearchModeButtonPositionName": "Third",
                    "AutoTaskVisualFingerprintDistanceTolerance": 8,
                    "AutoTaskStuckRecoveryDelayMs": 1500,
                    "AutoTaskStuckRecoveryPoints": [{ "X": 12, "Y": 34 }],
                    "AutoTaskMaxConsecutiveNavigationFailures": 3,
                    "AutoTaskStuckUiTimeoutSeconds": 17,
                    "GameStartHotkey": "F8"
                }
                """);
            var configuration = new ConfigurationService(path);
            var options = configuration.GetAutoTaskExecutionOptions();
            Assert.Equal(3, options.MaxConsecutiveNavigationFailures);
            Assert.Equal(TimeSpan.FromSeconds(17), options.StuckUiTimeout);
            Assert.Equal("F8", configuration.Current.GameStartHotkey);

            configuration.Save(configuration.Current);

            using var saved = JsonDocument.Parse(File.ReadAllText(path));
            var root = saved.RootElement;
            Assert.False(root.TryGetProperty("CollectionMapSearchModeButtonPositionName", out _));
            Assert.False(root.TryGetProperty("GoldBalloonMapSearchModeButtonPositionName", out _));
            Assert.False(root.TryGetProperty("AutoTaskVisualFingerprintDistanceTolerance", out _));
            Assert.False(root.TryGetProperty("AutoTaskStuckRecoveryDelayMs", out _));
            Assert.False(root.TryGetProperty("AutoTaskStuckRecoveryPoints", out _));
            var reloaded = new ConfigurationService(path);
            Assert.Equal("F8", reloaded.Current.GameStartHotkey);
            Assert.Equal(3, reloaded.Current.AutoTaskMaxConsecutiveNavigationFailures);
            Assert.Equal(17, reloaded.Current.AutoTaskStuckUiTimeoutSeconds);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void Configuration_NormalizesNavigationFailureLimitAndStuckTimeout()
    {
        Assert.Equal(5, ConfigurationService.NormalizeAutoTaskNavigationFailureLimit(0));
        Assert.Equal(20, ConfigurationService.NormalizeAutoTaskNavigationFailureLimit(99));
        Assert.Equal(10, ConfigurationService.NormalizeAutoTaskStuckTimeoutSeconds(0));
        Assert.Equal(300, ConfigurationService.NormalizeAutoTaskStuckTimeoutSeconds(999));
    }

    [Fact]
    public void Tracker_ResetsTimeoutWhenObservedPageChanges()
    {
        var tracker = new AutoTaskStuckUiTracker(TimeSpan.FromSeconds(10));
        var startedAt = DateTimeOffset.UtcNow;
        Assert.False(tracker.Observe(CreateSnapshot(GameUiStateId.Unknown, startedAt), AutoTaskPhase.PreparingStage, 0));
        Assert.False(tracker.Observe(CreateSnapshot(GameUiStateId.MainMenu, startedAt.AddSeconds(10)), AutoTaskPhase.PreparingStage, 0));
        Assert.True(tracker.Observe(CreateSnapshot(GameUiStateId.MainMenu, startedAt.AddSeconds(20)), AutoTaskPhase.PreparingStage, 0));
    }

    [Fact]
    public void Tracker_ExemptsInLevelAndClearsPreviousObservation()
    {
        var tracker = new AutoTaskStuckUiTracker(TimeSpan.FromSeconds(10));
        var startedAt = DateTimeOffset.UtcNow;

        Assert.False(tracker.Observe(CreateSnapshot(GameUiStateId.Unknown, startedAt), AutoTaskPhase.PreparingStage, 0));
        Assert.False(tracker.Observe(CreateSnapshot(GameUiStateId.InLevel, startedAt.AddSeconds(20)), AutoTaskPhase.ExecutingScript, 0));
        Assert.False(tracker.Observe(CreateSnapshot(GameUiStateId.Unknown, startedAt.AddSeconds(30)), AutoTaskPhase.PreparingStage, 0));
    }

    [Fact]
    public async Task MonkeyXp_WarehouseVisitRestartsHomeTimeoutOnlyOnce()
    {
        var start = DateTimeOffset.UtcNow;
        var ui = new QueueUiStateService(
        [
            CreateSnapshot(GameUiStateId.MainMenu, start),
            CreateSnapshot(GameUiStateId.MainMenu, start.AddSeconds(22)),
            CreateSnapshot(GameUiStateId.MainMenu, start.AddSeconds(32))
        ]);
        var navigation = new WaitingActionExecutor();
        var services = new AutoTaskRuntimeServices
        {
            GameUiState = ui,
            UiActionExecutor = navigation,
            ScriptResolver = new UnusedScriptResolver(),
            ScriptExecutor = new UnusedScriptExecutor()
        };
        var strategy = new MonkeyXpAutoTaskStrategy(
            (_, _, _) => Task.FromResult<string?>("DartMonkey"), MonkeyXpCatalog.ScriptPath);
        var runner = new AutoTaskRunner(new SingleStrategyRegistry(strategy), services,
            AutoTaskRuntimeScriptPreviewService.Instance, () => false);

        var result = await runner.ExecuteAsync(new AutoTaskRequest
        {
            Kind = AutoTaskKind.MonkeyXp,
            StageTarget = CreateRequest().StageTarget
        }, CreateOptions(services));

        Assert.Equal("StuckUiTimeout", result.Failure?.Checkpoint);
        Assert.Equal(1, navigation.Attempts);
        Assert.Equal(3, ui.CaptureCount);
    }

    private sealed class WaitingActionExecutor : IGameUiActionExecutor
    {
        public int Attempts { get; private set; }

        public Task<GameUiActionExecutionResult> ExecuteAsync(AutoTaskRuntimeState state,
            GameUiSnapshot snapshot, CancellationToken cancellationToken = default)
        {
            Attempts++;
            return Task.FromResult(new GameUiActionExecutionResult { Succeeded = true, RecommendedDelayMs = 1 });
        }
    }

    [Theory]
    [InlineData(GameUiStateId.Unknown)]
    [InlineData(GameUiStateId.Loading)]
    public async Task Runner_FailsUnobservablePageWithoutRecoveryClicks(GameUiStateId page)
    {
        var startedAt = DateTimeOffset.UtcNow;
        var uiState = new QueueUiStateService(
        [
            CreateSnapshot(page, startedAt),
            CreateSnapshot(page, startedAt.AddSeconds(10))
        ]);
        var artifactWriter = new RecordingFailureArtifactWriter(throwOnWrite: true);
        var runner = CreateRunner(uiState, artifactWriter);

        var result = await runner.ExecuteAsync(
            CreateRequest(),
            CreateOptions(CreateRuntimeServices(uiState, artifactWriter)));

        Assert.Equal(AutoTaskExecutionStatus.Failed, result.Status);
        Assert.Equal("StuckUiTimeout", result.Failure?.Checkpoint);
        Assert.Equal(1, artifactWriter.WriteCount);
    }

    [Fact]
    public async Task Runner_SkipsFailureArtifactWriteWhenRuntimeLoggingIsDisabled()
    {
        var startedAt = DateTimeOffset.UtcNow;
        var uiState = new QueueUiStateService(
        [
            CreateSnapshot(GameUiStateId.Loading, startedAt),
            CreateSnapshot(GameUiStateId.Loading, startedAt.AddSeconds(10))
        ]);
        var artifactWriter = new RecordingFailureArtifactWriter(throwOnWrite: false);
        var runner = CreateRunner(uiState, artifactWriter, isRuntimeLoggingEnabled: () => false);

        var result = await runner.ExecuteAsync(
            CreateRequest(),
            CreateOptions(CreateRuntimeServices(uiState, artifactWriter)));

        Assert.Equal(AutoTaskExecutionStatus.Failed, result.Status);
        Assert.Equal(0, artifactWriter.WriteCount);
        Assert.Null(result.FailureArtifactDirectory);
    }

    private static AutoTaskRunner CreateRunner(
        IGameUiStateService uiState,
        IAutoTaskFailureArtifactWriter? failureArtifactWriter = null,
        Func<bool>? isRuntimeLoggingEnabled = null)
    {
        var runtimeServices = CreateRuntimeServices(uiState, failureArtifactWriter);
        return new AutoTaskRunner(
            new SingleStrategyRegistry(new RecoveryTestStrategy()),
            runtimeServices,
            AutoTaskRuntimeScriptPreviewService.Instance,
            isRuntimeLoggingEnabled);
    }

    private static AutoTaskRuntimeServices CreateRuntimeServices(
        IGameUiStateService uiState,
        IAutoTaskFailureArtifactWriter? failureArtifactWriter = null)
    {
        return new AutoTaskRuntimeServices
        {
            GameUiState = uiState,
            UiActionExecutor = new NoOpActionExecutor(),
            FailureArtifactWriter = failureArtifactWriter,
            ScriptResolver = new UnusedScriptResolver(),
            ScriptExecutor = new UnusedScriptExecutor()
        };
    }

    private sealed class RecordingFailureArtifactWriter(bool throwOnWrite) : IAutoTaskFailureArtifactWriter
    {
        public int WriteCount { get; private set; }

        public Task WriteAsync(
            AutoTaskExecutionResult result,
            CancellationToken cancellationToken = default)
        {
            WriteCount++;
            Assert.Equal(AutoTaskExecutionStatus.Failed, result.Status);
            if (throwOnWrite)
            {
                throw new IOException("Simulated artifact write failure.");
            }

            return Task.CompletedTask;
        }
    }

    private static AutoTaskExecutionOptions CreateOptions(AutoTaskRuntimeServices runtimeServices)
    {
        return new AutoTaskExecutionOptions
        {
            RuntimeServices = runtimeServices,
            MaxLoopIterations = 5,
            StuckUiTimeout = TimeSpan.FromSeconds(10),
        };
    }

    private static AutoTaskRequest CreateRequest()
    {
        return new AutoTaskRequest
        {
            Kind = AutoTaskKind.Collection,
            StageTarget = new StageEntryTarget
            {
                Map = GameMapType.MonkeyMeadow,
                Difficulty = StageDifficulty.Easy,
                Mode = StageMode.Standard
            }
        };
    }

    private static GameUiSnapshot CreateSnapshot(
        GameUiStateId state,
        DateTimeOffset capturedAt)
    {
        return new GameUiSnapshot
        {
            State = state,
            CapturedAt = capturedAt,
        };
    }

    private sealed class QueueUiStateService(IEnumerable<GameUiSnapshot> snapshots) : IGameUiStateService
    {
        private readonly Queue<GameUiSnapshot> _snapshots = new(snapshots);
        private GameUiSnapshot? _lastSnapshot;

        public int CaptureCount { get; private set; }

        public Task<GameUiSnapshot> CaptureSnapshotAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CaptureCount++;
            if (_snapshots.Count > 0)
            {
                _lastSnapshot = _snapshots.Dequeue();
            }

            return Task.FromResult(_lastSnapshot ?? new GameUiSnapshot());
        }

        public void ResetStabilizationState()
        {
        }
    }

    private sealed class RecoveryTestStrategy : IAutoTaskStrategy
    {
        public AutoTaskKind Kind => AutoTaskKind.Collection;

        public Task<AutoTaskDecision> DecideNextAsync(
            AutoTaskRuntimeState state,
            GameUiSnapshot snapshot,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(snapshot.State == GameUiStateId.MainMenu
                ? AutoTaskDecision.Complete("Recovered to the main menu.")
                : AutoTaskDecision.Wait("Waiting for UI progress.", 1));
        }
    }

    private sealed class SingleStrategyRegistry(IAutoTaskStrategy strategy) : IAutoTaskStrategyRegistry
    {
        public IAutoTaskStrategy GetRequiredStrategy(AutoTaskKind kind)
        {
            Assert.Equal(strategy.Kind, kind);
            return strategy;
        }
    }

    private sealed class NoOpActionExecutor : IGameUiActionExecutor
    {
        public Task<GameUiActionExecutionResult> ExecuteAsync(
            AutoTaskRuntimeState state,
            GameUiSnapshot snapshot,
            CancellationToken cancellationToken = default)
        {
            throw new InvalidOperationException("The recovery test must not execute normal navigation actions.");
        }
    }

    private sealed class UnusedScriptResolver : IAutoTaskScriptResolver
    {
        public Task<AutoTaskScriptResolution> ResolveAsync(
            AutoTaskScriptQuery query,
            AutoTaskRuntimeState state,
            CancellationToken cancellationToken = default)
        {
            throw new InvalidOperationException("The recovery test must not resolve scripts.");
        }
    }

    private sealed class UnusedScriptExecutor : IAutoTaskScriptExecutor
    {
        public event EventHandler<ScriptExecutionProgressSnapshot>? ProgressChanged;

        public bool IsRunning => false;

        public bool RequestPause() => false;

        public bool Resume() => false;

        public Task<ScriptExecutionResult> ExecuteAsync(
            string filePath,
            ScriptExecutionOptions options,
            CancellationToken cancellationToken = default)
        {
            _ = ProgressChanged;
            throw new InvalidOperationException("The recovery test must not execute scripts.");
        }
    }
}
