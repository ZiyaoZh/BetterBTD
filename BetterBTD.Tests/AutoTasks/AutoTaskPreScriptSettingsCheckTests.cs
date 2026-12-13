using System.Collections.Concurrent;
using System.Drawing;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Btd6.AutoVision;
using BetterBTD.Core.AutoTasks;
using BetterBTD.Core.AutoTasks.Runtime;
using BetterBTD.Core.ScriptExecution;
using BetterBTD.Core.ScriptExecution.Runtime;
using BetterBTD.Models;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.GameElements;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Services;
using BetterBTD.Services.Diagnostics;
using BetterBTD.Services.Settings;
using BetterBTD.Services.Shared;
using BetterBTD.Services.Tasks.AutoTasks;
using BetterBTD.Services.Tasks.CaptureAnalysis;
using BetterBTD.Services.Updates;
using BetterBTD.ViewModels;
using WpfPoint = System.Windows.Point;

namespace BetterBTD.Tests.AutoTasks;

public sealed class AutoTaskPreScriptSettingsCheckTests
{
    [Fact]
    public void Configuration_DefaultsPreScriptCheckEnabledForLegacyConfigAndPersistsToggle()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """{ "LanguageCode": "zh-CN" }""");
            var service = new ConfigurationService(path);

            Assert.True(service.Current.AutoTaskPreScriptSettingsCheckEnabled);
            Assert.True(service.GetAutoTaskExecutionOptions().EnablePreScriptSettingsCheck);

            service.Save(new AppConfiguration { AutoTaskPreScriptSettingsCheckEnabled = false });

            var reloaded = new ConfigurationService(path);
            Assert.False(reloaded.Current.AutoTaskPreScriptSettingsCheckEnabled);
            Assert.False(reloaded.GetAutoTaskExecutionOptions().EnablePreScriptSettingsCheck);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void FromPauseVision_ParsesAllRequiredSettingsAndCoordinates()
    {
        var vision = new VisionSnapshot(
            "recognized",
            "pause",
            null,
            [
                CreateControl("dragAndDrop", new Rectangle(840, 280, 40, 30), true),
                CreateControl("autoStart", new Rectangle(1280, 280, 80, 30), false),
                CreateControl("disableFineTuning", new Rectangle(850, 430, 80, 30), true),
                CreateControl("gameHints", new Rectangle(1280, 355, 80, 30), true),
                CreateControl("resume", new Rectangle(1000, 800, 120, 60), null)
            ]);

        var capturedAt = DateTimeOffset.UtcNow;
        var snapshot = GameStageStateService.FromPauseVision(vision, 42, capturedAt);

        Assert.NotNull(snapshot);
        Assert.True(snapshot.HasCompleteRequiredSettings);
        Assert.True(snapshot.DragAndDropSelected);
        Assert.Equal(new WpfPoint(860, 295), snapshot.DragAndDropCoordinate);
        Assert.False(snapshot.AutoStartEnabled);
        Assert.Equal(new WpfPoint(1320, 295), snapshot.AutoStartCoordinate);
        Assert.True(snapshot.DisableFineTuningEnabled);
        Assert.Equal(new WpfPoint(890, 445), snapshot.DisableFineTuningCoordinate);
        Assert.True(snapshot.GameHintsEnabled);
        Assert.Equal(new WpfPoint(1320, 370), snapshot.GameHintsCoordinate);
        Assert.Equal(new WpfPoint(1060, 830), snapshot.ResumeCoordinate);
        Assert.Equal(42, snapshot.SourceFrameSequence);
        Assert.Equal(capturedAt, snapshot.CapturedAt);

        var nonPause = new VisionSnapshot("recognized", "battle", null, []);
        Assert.Null(GameStageStateService.FromPauseVision(nonPause, 43, capturedAt));

        var pauseWithPopup = new VisionSnapshot("recognized", "pause", "restart_confirm", vision.Controls);
        Assert.Null(GameStageStateService.FromPauseVision(pauseWithPopup, 44, capturedAt));
    }

    [Fact]
    public async Task Checker_WhenAllSettingsAlreadyMatch_DoesNotClickAnySettingAndReturnsToBattle()
    {
        var runtime = new FakePauseSettingsRuntime(
            dragAndDrop: true,
            autoStart: true,
            disableFineTuning: false,
            gameHints: false);
        var checker = new AutoTaskPreScriptSettingsChecker(
            runtime,
            pollIntervalMilliseconds: 0,
            openPauseAttemptTimeoutMilliseconds: 500,
            toggleConfirmTimeoutMilliseconds: 500,
            closePauseAttemptTimeoutMilliseconds: 500);
        var session = new AutoTaskExecutionSession("loopstage", AutoTaskKind.LoopStage);

        var result = await checker.EnsureRequiredSettingsAsync(session);

        Assert.True(result.Succeeded);
        Assert.Equal(0, result.AdjustedSettingCount);
        Assert.Equal(2, runtime.EscapePressCount);
        Assert.Empty(runtime.ClickedCoordinates);
        Assert.False(runtime.IsPauseOpen);
    }

    [Fact]
    public async Task Checker_WhenSettingsDiffer_AdjustsAllFourAndReverifiesBeforeClosing()
    {
        var runtime = new FakePauseSettingsRuntime(
            dragAndDrop: false,
            autoStart: false,
            disableFineTuning: true,
            gameHints: true);
        var checker = new AutoTaskPreScriptSettingsChecker(
            runtime,
            pollIntervalMilliseconds: 0,
            openPauseAttemptTimeoutMilliseconds: 500,
            toggleConfirmTimeoutMilliseconds: 500,
            closePauseAttemptTimeoutMilliseconds: 500);
        var session = new AutoTaskExecutionSession("loopstage", AutoTaskKind.LoopStage);

        var result = await checker.EnsureRequiredSettingsAsync(session);

        Assert.True(result.Succeeded);
        Assert.Equal(4, result.AdjustedSettingCount);
        Assert.True(runtime.DragAndDropSelected);
        Assert.True(runtime.AutoStartEnabled);
        Assert.False(runtime.DisableFineTuningEnabled);
        Assert.False(runtime.GameHintsEnabled);
        Assert.False(runtime.IsPauseOpen);
        Assert.Equal(
            [
                FakePauseSettingsRuntime.DragAndDropPoint,
                FakePauseSettingsRuntime.AutoStartPoint,
                FakePauseSettingsRuntime.DisableFineTuningPoint,
                FakePauseSettingsRuntime.GameHintsPoint
            ],
            runtime.ClickedCoordinates);
    }

    [Fact]
    public async Task Checker_WhenEscapeFailsToClosePause_FallsBackToResumeButton()
    {
        var runtime = new FakePauseSettingsRuntime(
            dragAndDrop: true,
            autoStart: true,
            disableFineTuning: false,
            gameHints: false)
        {
            IgnoreEscapeOnClose = true
        };
        var checker = new AutoTaskPreScriptSettingsChecker(
            runtime,
            pollIntervalMilliseconds: 0,
            openPauseAttemptTimeoutMilliseconds: 50,
            toggleConfirmTimeoutMilliseconds: 50,
            closePauseAttemptTimeoutMilliseconds: 50);
        var session = new AutoTaskExecutionSession("loopstage", AutoTaskKind.LoopStage);

        var result = await checker.EnsureRequiredSettingsAsync(session);

        Assert.True(result.Succeeded);
        Assert.False(runtime.IsPauseOpen);
        Assert.Contains(FakePauseSettingsRuntime.ResumePoint, runtime.ClickedCoordinates);
    }

    [Fact]
    public async Task Checker_WhenSettingNeverChanges_FailsAfterRetries()
    {
        var runtime = new FakePauseSettingsRuntime(
            dragAndDrop: true,
            autoStart: true,
            disableFineTuning: true,
            gameHints: false)
        {
            BlockDisableFineTuningToggle = true
        };
        var checker = new AutoTaskPreScriptSettingsChecker(
            runtime,
            pollIntervalMilliseconds: 0,
            openPauseAttemptTimeoutMilliseconds: 50,
            toggleConfirmTimeoutMilliseconds: 30,
            closePauseAttemptTimeoutMilliseconds: 50,
            maxAttempts: 2);
        var session = new AutoTaskExecutionSession("loopstage", AutoTaskKind.LoopStage);

        var result = await checker.EnsureRequiredSettingsAsync(session);

        Assert.False(result.Succeeded);
        Assert.Equal("PreScriptCheckToggleSetting", result.Checkpoint);
        Assert.Contains("Disable Nudge Mode", result.Message, StringComparison.Ordinal);
        Assert.Equal(2, runtime.ClickedCoordinates.Count);
    }

    [Fact]
    public void SettingsPageViewModel_PreScriptSettingsCheckDefaultsTrueAndPersistsToggle()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "BetterBTD.Tests", Guid.NewGuid().ToString("N"));
        var configPath = Path.Combine(tempRoot, "appsettings.json");
        var logsRoot = Path.Combine(tempRoot, "Logs");
        Directory.CreateDirectory(logsRoot);

        try
        {
            var configService = new ConfigurationService(configPath);
            var logService = new RuntimeLogManagementService(logsRoot, _ => { });
            using var viewModel = new SettingsPageViewModel(
                configService,
                LocalizationService.Instance,
                ThemeService.Instance,
                ApplicationUpdateService.Instance,
                logService,
                _ => AppDialogResult.Close);

            Assert.True(viewModel.AutoTaskPreScriptSettingsCheckEnabled);
            Assert.False(string.IsNullOrWhiteSpace(viewModel.AutoTaskPreScriptCheckTitle));
            Assert.False(string.IsNullOrWhiteSpace(viewModel.AutoTaskPreScriptCheckSubtitle));

            viewModel.AutoTaskPreScriptSettingsCheckEnabled = false;
            Assert.False(new ConfigurationService(configPath).Current.AutoTaskPreScriptSettingsCheckEnabled);

            viewModel.AutoTaskPreScriptSettingsCheckEnabled = true;
            Assert.True(new ConfigurationService(configPath).Current.AutoTaskPreScriptSettingsCheckEnabled);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Runner_RunsPreScriptSettingsCheckOnlyOnceAcrossMultipleScripts()
    {
        var strategy = new TwoScriptCustomStrategy();
        var navigation = new PushNavigationObservationService();
        var scriptExecutor = new ImmediateScriptExecutor();
        var worker = new ScriptTaskFlowWorker(new AdapterExecutionEngine(scriptExecutor), TimeProvider.System);
        var checker = new RecordingPreScriptChecker(() =>
        {
            navigation.Publish(GameUiStateId.StageSettings, new VisionSnapshot("recognized", "pause", null, []));
            _ = Task.Run(async () =>
            {
                await Task.Delay(20);
                navigation.Publish(GameUiStateId.InLevel, new VisionSnapshot("recognized", "battle", null, []));
            });
            return AutoTaskPreScriptCheckResult.Ok("Adjusted settings.", 1);
        });

        var runner = new AutoTaskRunner(
            new SingleStrategyRegistry(strategy),
            new AutoTaskRuntimeServices
            {
                GameUiState = new StaticUiStateService(),
                NavigationObservation = navigation,
                UiActionExecutor = new NoOpActionExecutor(),
                ScriptResolver = new StaticScriptResolver("stage.btd"),
                ScriptExecutor = scriptExecutor,
                ScriptWorker = worker,
                PreScriptSettingsChecker = checker
            },
            AutoTaskRuntimeScriptPreviewService.Instance);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var run = runner.ExecuteAsync(
            new AutoTaskRequest { Kind = AutoTaskKind.Custom, StageTarget = CreateTarget() },
            new AutoTaskExecutionOptions
            {
                EnablePreScriptSettingsCheck = true,
                DefaultDecisionDelayMs = 10
            },
            cts.Token);

        navigation.Publish(GameUiStateId.InLevel, new VisionSnapshot("recognized", "battle", null, []));
        await WaitUntilAsync(() => scriptExecutor.ExecutionCount == 1 && worker.State == ScriptWorkerState.Completed, cts.Token);
        navigation.Publish(GameUiStateId.Victory, new VisionSnapshot("recognized", "victory", null, []));
        await Task.Delay(50, cts.Token);
        navigation.Publish(GameUiStateId.InLevel, new VisionSnapshot("recognized", "battle", null, []));
        await WaitUntilAsync(() => scriptExecutor.ExecutionCount == 2 && worker.State == ScriptWorkerState.Completed, cts.Token);
        navigation.Publish(GameUiStateId.Victory, new VisionSnapshot("recognized", "victory", null, []));

        var result = await run;

        Assert.Equal(AutoTaskExecutionStatus.Completed, result.Status);
        Assert.Equal(1, checker.InvocationCount);
        Assert.Equal(2, scriptExecutor.ExecutionCount);
    }

    [Fact]
    public async Task Runner_SkipsPreScriptSettingsCheckWhenDisabledInOptions()
    {
        var strategy = new TwoScriptCustomStrategy();
        var navigation = new PushNavigationObservationService();
        var scriptExecutor = new ImmediateScriptExecutor();
        var worker = new ScriptTaskFlowWorker(new AdapterExecutionEngine(scriptExecutor), TimeProvider.System);
        var checker = new RecordingPreScriptChecker(() => AutoTaskPreScriptCheckResult.Ok("OK", 0));

        var runner = new AutoTaskRunner(
            new SingleStrategyRegistry(strategy),
            new AutoTaskRuntimeServices
            {
                GameUiState = new StaticUiStateService(),
                NavigationObservation = navigation,
                UiActionExecutor = new NoOpActionExecutor(),
                ScriptResolver = new StaticScriptResolver("stage.btd"),
                ScriptExecutor = scriptExecutor,
                ScriptWorker = worker,
                PreScriptSettingsChecker = checker
            },
            AutoTaskRuntimeScriptPreviewService.Instance);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var run = runner.ExecuteAsync(
            new AutoTaskRequest { Kind = AutoTaskKind.Custom, StageTarget = CreateTarget() },
            new AutoTaskExecutionOptions
            {
                EnablePreScriptSettingsCheck = false,
                DefaultDecisionDelayMs = 10
            },
            cts.Token);

        navigation.Publish(GameUiStateId.InLevel, new VisionSnapshot("recognized", "battle", null, []));
        await WaitUntilAsync(() => scriptExecutor.ExecutionCount == 1 && worker.State == ScriptWorkerState.Completed, cts.Token);
        navigation.Publish(GameUiStateId.Victory, new VisionSnapshot("recognized", "victory", null, []));
        await Task.Delay(50, cts.Token);
        navigation.Publish(GameUiStateId.InLevel, new VisionSnapshot("recognized", "battle", null, []));
        await WaitUntilAsync(() => scriptExecutor.ExecutionCount == 2 && worker.State == ScriptWorkerState.Completed, cts.Token);
        navigation.Publish(GameUiStateId.Victory, new VisionSnapshot("recognized", "victory", null, []));

        var result = await run;

        Assert.Equal(AutoTaskExecutionStatus.Completed, result.Status);
        Assert.Equal(0, checker.InvocationCount);
        Assert.Equal(2, scriptExecutor.ExecutionCount);
    }

    [Fact]
    public async Task Runner_TerminatesTaskWhenPreScriptSettingsCheckFails()
    {
        var strategy = new TwoScriptCustomStrategy();
        var navigation = new PushNavigationObservationService();
        var scriptExecutor = new ImmediateScriptExecutor();
        var worker = new ScriptTaskFlowWorker(new AdapterExecutionEngine(scriptExecutor), TimeProvider.System);
        var checker = new RecordingPreScriptChecker(() =>
            AutoTaskPreScriptCheckResult.Fail("PreScriptCheckOpenPause", "Could not open pause menu.", 3));

        var runner = new AutoTaskRunner(
            new SingleStrategyRegistry(strategy),
            new AutoTaskRuntimeServices
            {
                GameUiState = new StaticUiStateService(),
                NavigationObservation = navigation,
                UiActionExecutor = new NoOpActionExecutor(),
                ScriptResolver = new StaticScriptResolver("stage.btd"),
                ScriptExecutor = scriptExecutor,
                ScriptWorker = worker,
                PreScriptSettingsChecker = checker
            },
            AutoTaskRuntimeScriptPreviewService.Instance);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var run = runner.ExecuteAsync(
            new AutoTaskRequest { Kind = AutoTaskKind.Custom, StageTarget = CreateTarget() },
            new AutoTaskExecutionOptions
            {
                EnablePreScriptSettingsCheck = true,
                DefaultDecisionDelayMs = 10
            },
            cts.Token);

        navigation.Publish(GameUiStateId.InLevel, new VisionSnapshot("recognized", "battle", null, []));
        var result = await run;

        Assert.Equal(AutoTaskExecutionStatus.Failed, result.Status);
        Assert.Equal("PreScriptCheckOpenPause", result.Failure?.Checkpoint);
        Assert.Equal(1, checker.InvocationCount);
        Assert.Equal(0, scriptExecutor.ExecutionCount);
    }

    private static VisionControl CreateControl(string id, Rectangle bounds, bool? value)
    {
        var json = value is null
            ? JsonSerializer.SerializeToElement<object?>(null)
            : JsonSerializer.SerializeToElement(value.Value);
        return new VisionControl(id, null, bounds, "available", true, json);
    }

    private static async Task WaitUntilAsync(Func<bool> predicate, CancellationToken cancellationToken)
    {
        while (!predicate())
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Delay(10, cancellationToken);
        }
    }

    private static StageEntryTarget CreateTarget() => new()
    {
        Map = GameMapType.MonkeyMeadow,
        Difficulty = StageDifficulty.Easy,
        Mode = StageMode.Standard
    };

    private sealed class FakePauseSettingsRuntime : IAutoTaskPauseSettingsRuntime
    {
        public static readonly WpfPoint DragAndDropPoint = new(860, 295);
        public static readonly WpfPoint AutoStartPoint = new(1320, 295);
        public static readonly WpfPoint DisableFineTuningPoint = new(890, 445);
        public static readonly WpfPoint GameHintsPoint = new(1320, 370);
        public static readonly WpfPoint ResumePoint = new(1060, 830);

        private long _sequence = 10;

        public FakePauseSettingsRuntime(
            bool dragAndDrop,
            bool autoStart,
            bool disableFineTuning,
            bool gameHints)
        {
            DragAndDropSelected = dragAndDrop;
            AutoStartEnabled = autoStart;
            DisableFineTuningEnabled = disableFineTuning;
            GameHintsEnabled = gameHints;
        }

        public bool IsPauseOpen { get; private set; }
        public bool DragAndDropSelected { get; private set; }
        public bool AutoStartEnabled { get; private set; }
        public bool DisableFineTuningEnabled { get; private set; }
        public bool GameHintsEnabled { get; private set; }
        public bool IgnoreEscapeOnClose { get; init; }
        public bool BlockDisableFineTuningToggle { get; init; }
        public int EscapePressCount { get; private set; }
        public List<WpfPoint> ClickedCoordinates { get; } = [];

        public Task<AutoTaskPauseSettingsSnapshot?> ReadPauseSettingsAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsPauseOpen)
            {
                return Task.FromResult<AutoTaskPauseSettingsSnapshot?>(null);
            }

            return Task.FromResult<AutoTaskPauseSettingsSnapshot?>(new AutoTaskPauseSettingsSnapshot
            {
                DragAndDropSelected = DragAndDropSelected,
                DragAndDropCoordinate = DragAndDropPoint,
                AutoStartEnabled = AutoStartEnabled,
                AutoStartCoordinate = AutoStartPoint,
                DisableFineTuningEnabled = DisableFineTuningEnabled,
                DisableFineTuningCoordinate = DisableFineTuningPoint,
                GameHintsEnabled = GameHintsEnabled,
                GameHintsCoordinate = GameHintsPoint,
                ResumeCoordinate = ResumePoint,
                SourceFrameSequence = _sequence,
                CapturedAt = DateTimeOffset.UtcNow
            });
        }

        public Task<bool?> GetIsInLevelAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult<bool?>(!IsPauseOpen);
        }

        public void PressEscape()
        {
            EscapePressCount++;
            _sequence++;
            if (!IsPauseOpen)
            {
                IsPauseOpen = true;
            }
            else if (!IgnoreEscapeOnClose)
            {
                IsPauseOpen = false;
            }
        }

        public void ClickScriptCoordinate(WpfPoint coordinate)
        {
            ClickedCoordinates.Add(coordinate);
            _sequence++;
            if (coordinate == DragAndDropPoint)
            {
                DragAndDropSelected = true;
            }
            else if (coordinate == AutoStartPoint)
            {
                AutoStartEnabled = !AutoStartEnabled;
            }
            else if (coordinate == DisableFineTuningPoint && !BlockDisableFineTuningToggle)
            {
                DisableFineTuningEnabled = !DisableFineTuningEnabled;
            }
            else if (coordinate == GameHintsPoint)
            {
                GameHintsEnabled = !GameHintsEnabled;
            }
            else if (coordinate == ResumePoint)
            {
                IsPauseOpen = false;
            }
        }
    }

    private sealed class RecordingPreScriptChecker(Func<AutoTaskPreScriptCheckResult> run) : IAutoTaskPreScriptSettingsChecker
    {
        public int InvocationCount { get; private set; }

        public Task<AutoTaskPreScriptCheckResult> EnsureRequiredSettingsAsync(
            AutoTaskExecutionSession session,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            InvocationCount++;
            return Task.FromResult(run());
        }
    }

    private sealed class TwoScriptCustomStrategy : IAutoTaskStrategy
    {
        private int _runs;

        public AutoTaskKind Kind => AutoTaskKind.Custom;

        public Task<AutoTaskDecision> DecideNextAsync(
            AutoTaskRuntimeState state,
            GameUiSnapshot snapshot,
            CancellationToken cancellationToken = default)
        {
            if (_runs >= 2)
            {
                return Task.FromResult(AutoTaskDecision.Complete("Completed two scripts."));
            }

            if (snapshot.State != GameUiStateId.InLevel)
            {
                return Task.FromResult(AutoTaskDecision.Wait("Waiting for battle.", 10));
            }

            _runs++;
            return Task.FromResult(AutoTaskDecision.StartScript(
                new AutoTaskScriptQuery { Kind = AutoTaskKind.Custom, PreferredFilePath = "stage.btd" },
                $"Start script #{_runs}."));
        }
    }

    private sealed class SingleStrategyRegistry(IAutoTaskStrategy strategy) : IAutoTaskStrategyRegistry
    {
        public IAutoTaskStrategy GetRequiredStrategy(AutoTaskKind kind) => strategy;
    }

    private sealed class StaticUiStateService : IGameUiStateService
    {
        public Task<GameUiSnapshot> CaptureSnapshotAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new GameUiSnapshot { State = GameUiStateId.InLevel });

        public void ResetStabilizationState() { }
    }

    private sealed class NoOpActionExecutor : IGameUiActionExecutor
    {
        public Task<GameUiActionExecutionResult> ExecuteAsync(
            AutoTaskRuntimeState state,
            GameUiSnapshot snapshot,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new GameUiActionExecutionResult { Succeeded = true, RecommendedDelayMs = 10 });
    }

    private sealed class StaticScriptResolver(string path) : IAutoTaskScriptResolver
    {
        public Task<AutoTaskScriptResolution> ResolveAsync(
            AutoTaskScriptQuery query,
            AutoTaskRuntimeState state,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new AutoTaskScriptResolution { IsResolved = true, FilePath = path, Query = query });
    }

    private sealed class ImmediateScriptExecutor(Action? afterExecute = null) : IAutoTaskScriptExecutor
    {
        public int ExecutionCount { get; private set; }

        public event EventHandler<ScriptExecutionProgressSnapshot>? ProgressChanged { add { } remove { } }

        public bool IsRunning => false;

        public bool RequestPause() => false;

        public bool Resume() => false;

        public Task<ScriptExecutionResult> ExecuteAsync(
            string filePath,
            ScriptExecutionOptions options,
            CancellationToken cancellationToken = default)
        {
            ExecutionCount++;
            afterExecute?.Invoke();
            return Task.FromResult(new ScriptExecutionResult
            {
                Status = ScriptExecutionStatus.Completed,
                ExecutedStepCount = 1,
                FinalProgress = new ScriptExecutionProgressSnapshot
                {
                    RunState = ScriptExecutionRunState.Completed,
                    CompletedStepCount = 1
                },
                LastCompletedStepIndex = 0
            });
        }
    }

    private sealed class AdapterExecutionEngine(IAutoTaskScriptExecutor executor) : IScriptTaskFlowExecutionEngine
    {
        public bool IsRunning => executor.IsRunning;

        public event EventHandler<ScriptExecutionProgressSnapshot>? ProgressChanged
        {
            add => executor.ProgressChanged += value;
            remove => executor.ProgressChanged -= value;
        }

        public bool RequestPause() => executor.RequestPause();

        public bool Resume() => executor.Resume();

        public bool RequestStop() => false;

        public Task<ScriptExecutionResult> ExecuteAsync(
            string filePath,
            ScriptExecutionOptions? options = null,
            CancellationToken cancellationToken = default) =>
            executor.ExecuteAsync(filePath, options ?? new ScriptExecutionOptions(), cancellationToken);
    }

    private sealed class PushNavigationObservationService : INavigationObservationService
    {
        private readonly ConcurrentQueue<NavigationObservation> _history = new();
        private readonly object _gate = new();
        private readonly List<System.Threading.Channels.Channel<NavigationObservation>> _channels = [];
        private long _sequence;

        public NavigationObservation? LatestObservation { get; private set; }

        public NavigationObservationDiagnostics GetDiagnostics() => new();

        public void Start(CancellationToken cancellationToken = default) { }

        public Task StopAsync()
        {
            lock (_gate)
            {
                foreach (var channel in _channels)
                {
                    channel.Writer.TryComplete();
                }
            }

            return Task.CompletedTask;
        }

        public void Publish(GameUiStateId state, VisionSnapshot vision)
        {
            var seq = Interlocked.Increment(ref _sequence);
            var now = DateTimeOffset.UtcNow;
            var observation = new NavigationObservation(
                seq,
                now,
                new GameUiSnapshot
                {
                    SourceFrameSequence = seq,
                    CapturedAt = now,
                    State = state,
                    Vision = vision
                });

            lock (_gate)
            {
                LatestObservation = observation;
                _history.Enqueue(observation);
                foreach (var channel in _channels)
                {
                    channel.Writer.TryWrite(observation);
                }
            }
        }

        public async IAsyncEnumerable<NavigationObservation> SubscribeAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var channel = System.Threading.Channels.Channel.CreateUnbounded<NavigationObservation>();
            lock (_gate)
            {
                _channels.Add(channel);
                if (LatestObservation is not null)
                {
                    channel.Writer.TryWrite(LatestObservation);
                }
            }

            try
            {
                await foreach (var item in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
                {
                    yield return item;
                }
            }
            finally
            {
                lock (_gate)
                {
                    _channels.Remove(channel);
                }
            }
        }
    }
}
