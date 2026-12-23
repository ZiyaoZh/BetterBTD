using System.Drawing;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using BetterBTD.Core.AutoTasks;
using BetterBTD.Core.AutoTasks.Runtime;
using BetterBTD.Core.AutoTasks.Strategies;
using BetterBTD.Core.ScriptExecution;
using BetterBTD.Core.ScriptExecution.Runtime;
using BetterBTD.Core.Simulator;
using BetterBTD.Helpers;
using BetterBTD.Models;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.GameElements;
using BetterBTD.Models.MyScripts;
using BetterBTD.Models.ScriptEditor;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Services.MyScripts;
using BetterBTD.Services.Tasks.AutoTasks;
using BetterBTD.Services.Tasks.Input;
using BetterBTD.Tests.TestDoubles;
using Btd6.AutoVision;

namespace BetterBTD.Tests.AutoTasks;

public sealed class StageBattleOwnershipFlowTests
{
    [Fact]
    public async Task LoopStage_StartedInBattle_ExitsViaPauseHomeThenEntersStageAndRunsScript()
    {
        var scriptPath = CreateTempScript();
        try
        {
            var clickedControls = new List<(string PageId, string ControlId)>();
            var executor = CreateExecutor();
            var scriptExecutor = new RecordingScriptExecutor();
            var nav = new ScriptedNavigationObservationService();
            var runtimeServices = CreateRuntimeServices(executor, nav, scriptExecutor, scriptPath);
            var runner = new AutoTaskRunner(
                AutoTaskStrategyRegistry.Instance,
                runtimeServices,
                AutoTaskRuntimeScriptPreviewService.Instance,
                isRuntimeLoggingEnabled: () => false);

            var request = new AutoTaskRequest
            {
                Kind = AutoTaskKind.LoopStage,
                StageTarget = CreateTarget(),
                PreferredScriptPath = scriptPath
            };

            var runTask = runner.ExecuteAsync(
                request,
                new AutoTaskExecutionOptions
                {
                    RuntimeServices = runtimeServices,
                    DefaultDecisionDelayMs = 10,
                    EnablePreScriptSettingsCheck = false,
                    StuckUiTimeout = TimeSpan.FromSeconds(10),
                    MaxLoopIterations = 25
                });

            var baseTime = DateTimeOffset.UtcNow.AddSeconds(1);

            // 1. User starts LoopStage while already inside an unlinked battle -> should click pause.
            var battleWithPause = Observe("battle", null, [Control("pause")], 1, baseTime.AddSeconds(1));
            nav.Publish(battleWithPause);
            await WaitUntilAsync(() => executor.LastClickedControlId == "pause");
            clickedControls.Add(("battle", executor.LastClickedControlId!));

            // 2. Pause menu opens -> should click home.
            var pauseMenu = Observe("pause", null, [Control("home"), Control("resume")], 2, baseTime.AddSeconds(2));
            nav.Publish(pauseMenu);
            await WaitUntilAsync(() => executor.LastClickedControlId == "home");
            clickedControls.Add(("pause", executor.LastClickedControlId!));

            // 3. Back at MainMenu -> ownership resets to Unlinked, strategy starts normal flow -> clicks play.
            var mainMenu = Observe("home", null, [Control("play")], 3, baseTime.AddSeconds(3));
            nav.Publish(mainMenu);
            await WaitUntilAsync(() => executor.LastClickedControlId == "play");
            clickedControls.Add(("home", executor.LastClickedControlId!));

            // 4. Simulate map/difficulty/hero already chosen and reaching Easy mode page -> clicks standard (sets EnteringStage).
            executor.PreconfigureSelectedMapAndHero = true;
            var easyPage = Observe("easy", null, [Control("standard"), Control("changeHero")], 4, baseTime.AddSeconds(4));
            nav.Publish(easyPage);
            await WaitUntilAsync(() => executor.LastClickedControlId == "standard");
            clickedControls.Add(("easy", executor.LastClickedControlId!));

            // 5. Enter battle with 1s+ stability window -> transitions to LinkedInBattle and runs script!
            nav.Publish(Observe("battle", null, [Control("pause")], 5, baseTime.AddSeconds(5)));
            nav.Publish(Observe("battle", null, [Control("pause")], 6, baseTime.AddSeconds(5.4)));
            nav.Publish(Observe("battle", null, [Control("pause")], 7, baseTime.AddSeconds(5.8)));
            nav.Publish(Observe("battle", null, [Control("pause")], 8, baseTime.AddSeconds(6.2)));

            await WaitUntilAsync(() => scriptExecutor.ExecutedFilePaths.Count == 1);

            // 6. Script finishes while still in battle (waiting for victory) -> must NOT click pause!
            scriptExecutor.CompleteCurrentScript();
            nav.Publish(Observe("battle", null, [Control("pause")], 9, baseTime.AddSeconds(7)));
            await Task.Delay(60);
            Assert.Equal("standard", executor.LastClickedControlId);

            // 7. Victory -> home -> MainMenu -> ownership resets cleanly.
            nav.Publish(Observe("victory", null, [Control("home")], 10, baseTime.AddSeconds(8)));
            await WaitUntilAsync(() => executor.LastClickedControlId == "home");

            using var cts = new CancellationTokenSource();
            // Cancel after confirming full cycle completed without StageEntry failure.
            nav.Complete();
            var result = await runTask.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.NotEqual("StageEntry", result.Failure?.Checkpoint);
            Assert.Equal(
                [("battle", "pause"), ("pause", "home"), ("home", "play"), ("easy", "standard")],
                clickedControls);
            Assert.Single(scriptExecutor.ExecutedFilePaths);
        }
        finally
        {
            DeleteTempScript(scriptPath);
        }
    }

    [Theory]
    [InlineData(AutoTaskKind.BlackBorder)]
    [InlineData(AutoTaskKind.GoldBalloon)]
    [InlineData(AutoTaskKind.Collection)]
    public async Task StageNavigationTasks_StartedInBattle_ExitViaPauseHomeWithoutFailing(AutoTaskKind kind)
    {
        var executor = CreateExecutor();
        var scriptExecutor = new RecordingScriptExecutor();
        var nav = new ScriptedNavigationObservationService();
        var runtimeServices = CreateRuntimeServices(executor, nav, scriptExecutor, "unused.btd");
        var runner = new AutoTaskRunner(
            AutoTaskStrategyRegistry.Instance,
            runtimeServices,
            AutoTaskRuntimeScriptPreviewService.Instance,
            isRuntimeLoggingEnabled: () => false);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var runTask = runner.ExecuteAsync(
            new AutoTaskRequest
            {
                Kind = kind,
                StageTarget = CreateTarget()
            },
            new AutoTaskExecutionOptions
            {
                RuntimeServices = runtimeServices,
                DefaultDecisionDelayMs = 10,
                EnablePreScriptSettingsCheck = false,
                StuckUiTimeout = TimeSpan.FromSeconds(10),
                MaxLoopIterations = 10
            },
            cts.Token);

        var baseTime = DateTimeOffset.UtcNow.AddSeconds(1);
        nav.Publish(Observe("battle", null, [Control("pause")], 1, baseTime.AddSeconds(1)));
        await WaitUntilAsync(() => executor.LastClickedControlId == "pause");

        nav.Publish(Observe("pause", null, [Control("home")], 2, baseTime.AddSeconds(2)));
        await WaitUntilAsync(() => executor.LastClickedControlId == "home");

        nav.Publish(Observe("home", null, [Control("play")], 3, baseTime.AddSeconds(3)));
        await WaitUntilAsync(() => executor.LastClickedControlId == "play");

        cts.Cancel();
        var result = await runTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(AutoTaskExecutionStatus.Cancelled, result.Status);
        Assert.Equal(["pause", "home", "play"], executor.ClickedControlIds);
    }

    [Fact]
    public async Task EnteringStage_StaleInLevelFrame_WaitsWithoutExitingOrFailing()
    {
        var scriptPath = CreateTempScript();
        try
        {
            var executor = CreateExecutor();
            executor.PreconfigureSelectedMapAndHero = true;
            var scriptExecutor = new RecordingScriptExecutor();
            var nav = new ScriptedNavigationObservationService();
            var runtimeServices = CreateRuntimeServices(executor, nav, scriptExecutor, scriptPath);
            var runner = new AutoTaskRunner(
                AutoTaskStrategyRegistry.Instance,
                runtimeServices,
                AutoTaskRuntimeScriptPreviewService.Instance,
                isRuntimeLoggingEnabled: () => false);

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var runTask = runner.ExecuteAsync(
                new AutoTaskRequest
                {
                    Kind = AutoTaskKind.LoopStage,
                    StageTarget = CreateTarget(),
                    PreferredScriptPath = scriptPath
                },
                new AutoTaskExecutionOptions
                {
                    RuntimeServices = runtimeServices,
                    DefaultDecisionDelayMs = 10,
                    EnablePreScriptSettingsCheck = false,
                    StuckUiTimeout = TimeSpan.FromSeconds(10),
                    MaxLoopIterations = 20
                },
                cts.Token);

            var baseTime = DateTimeOffset.UtcNow.AddSeconds(1);

            // Click standard on easy page -> sets EnteringStage with sequence = 10.
            nav.Publish(Observe("easy", null, [Control("standard")], 10, baseTime.AddSeconds(1)));
            await WaitUntilAsync(() => executor.LastClickedControlId == "standard");

            // Deliver a stale battle frame (sequence 9 <= 10) -> must WAIT, not click pause or fail!
            nav.Publish(Observe("battle", null, [Control("pause")], 9, baseTime.AddSeconds(2)));
            await Task.Delay(60);
            Assert.Equal(["standard"], executor.ClickedControlIds);
            Assert.False(runTask.IsCompleted);

            // Now deliver fresh battle frames -> script starts cleanly.
            nav.Publish(Observe("battle", null, [Control("pause")], 11, baseTime.AddSeconds(3)));
            nav.Publish(Observe("battle", null, [Control("pause")], 12, baseTime.AddSeconds(3.4)));
            nav.Publish(Observe("battle", null, [Control("pause")], 13, baseTime.AddSeconds(3.8)));
            nav.Publish(Observe("battle", null, [Control("pause")], 14, baseTime.AddSeconds(4.2)));

            await WaitUntilAsync(() => scriptExecutor.ExecutedFilePaths.Count == 1);
            Assert.Equal(["standard"], executor.ClickedControlIds);

            cts.Cancel();
            await runTask.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            DeleteTempScript(scriptPath);
        }
    }

    [Fact]
    public async Task ExitingUnlinked_MissingPauseControl_TriggersStuckUiTimeout()
    {
        var scriptPath = CreateTempScript();
        try
        {
            var executor = CreateExecutor();
            var scriptExecutor = new RecordingScriptExecutor();
            var nav = new ScriptedNavigationObservationService();
            var runtimeServices = CreateRuntimeServices(executor, nav, scriptExecutor, scriptPath);
            var runner = new AutoTaskRunner(
                AutoTaskStrategyRegistry.Instance,
                runtimeServices,
                AutoTaskRuntimeScriptPreviewService.Instance,
                isRuntimeLoggingEnabled: () => false);

            var runTask = runner.ExecuteAsync(
                new AutoTaskRequest
                {
                    Kind = AutoTaskKind.LoopStage,
                    StageTarget = CreateTarget(),
                    PreferredScriptPath = scriptPath
                },
                new AutoTaskExecutionOptions
                {
                    RuntimeServices = runtimeServices,
                    DefaultDecisionDelayMs = 10,
                    EnablePreScriptSettingsCheck = false,
                    StuckUiTimeout = TimeSpan.FromSeconds(5),
                    MaxLoopIterations = 10
                });

            var baseTime = DateTimeOffset.UtcNow.AddSeconds(1);
            // Battle frames without a pause control: StuckUiTracker must NOT exempt InLevel during ExitingUnlinked.
            nav.Publish(Observe("battle", null, [], 1, baseTime));
            nav.Publish(Observe("battle", null, [], 2, baseTime.AddSeconds(6)));

            var result = await runTask.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(AutoTaskExecutionStatus.Failed, result.Status);
            Assert.Equal("StuckUiTimeout", result.Failure?.Checkpoint);
        }
        finally
        {
            DeleteTempScript(scriptPath);
        }
    }

    [Fact]
    public async Task GameUiActionExecutor_BattleMapConfirmation_CancelsOnlyWhenExitingUnlinked()
    {
        var dispatcher = new RecordingInputSimulationCommandDispatcher();
        var input = new ScriptInputSimulationService(new FakeScriptInputSimulationEnvironment(
            new GameWindowInfo((nint)123, "test", new NativeWindowBounds(0, 0, 1920, 1080),
                new NativeWindowBounds(0, 0, 1920, 1080), 1d)), dispatcher);
        var executor = new GameUiActionExecutor(input);
        var state = new AutoTaskRuntimeState(new AutoTaskRequest
        {
            Kind = AutoTaskKind.LoopStage,
            StageTarget = CreateTarget()
        });
        var snapshot = Observe("battle", "battle_map_confirm", [Control("cancel")], 1, DateTimeOffset.UtcNow.AddSeconds(1));

        GameUiActionExecutor.SetBattleOwnershipState(state, StageBattleOwnershipState.LinkedInBattle);
        var linkedResult = await executor.ExecuteAsync(state, snapshot);
        Assert.True(linkedResult.Succeeded);
        Assert.Empty(dispatcher.Commands);

        GameUiActionExecutor.SetBattleOwnershipState(state, StageBattleOwnershipState.ExitingUnlinked);
        var exitingResult = await executor.ExecuteAsync(state, snapshot);
        Assert.True(exitingResult.Succeeded);
        Assert.Contains(dispatcher.Commands, c => c.Type == InputSimulationCommandType.MouseButtonDown);
    }

    [Fact]
    public async Task LinkedInBattle_UnexpectedPause_ResumesScriptInsteadOfReturningHome()
    {
        var scriptPath = CreateTempScript();
        try
        {
            var executor = CreateExecutor();
            executor.PreconfigureSelectedMapAndHero = true;
            var scriptExecutor = new RecordingScriptExecutor();
            var nav = new ScriptedNavigationObservationService();
            var runtimeServices = CreateRuntimeServices(executor, nav, scriptExecutor, scriptPath);
            var runner = new AutoTaskRunner(
                AutoTaskStrategyRegistry.Instance,
                runtimeServices,
                AutoTaskRuntimeScriptPreviewService.Instance,
                isRuntimeLoggingEnabled: () => false);

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var runTask = runner.ExecuteAsync(
                new AutoTaskRequest
                {
                    Kind = AutoTaskKind.LoopStage,
                    StageTarget = CreateTarget(),
                    PreferredScriptPath = scriptPath
                },
                new AutoTaskExecutionOptions
                {
                    RuntimeServices = runtimeServices,
                    DefaultDecisionDelayMs = 10,
                    ScriptOffLevelGracePeriod = TimeSpan.Zero,
                    EnablePreScriptSettingsCheck = false,
                    StuckUiTimeout = TimeSpan.FromSeconds(10),
                    MaxLoopIterations = 25
                },
                cts.Token);

            var baseTime = DateTimeOffset.UtcNow.AddSeconds(1);

            nav.Publish(Observe("easy", null, [Control("standard")], 1, baseTime.AddSeconds(1)));
            await WaitUntilAsync(() => executor.LastClickedControlId == "standard");

            nav.Publish(Observe("battle", null, [Control("pause")], 2, baseTime.AddSeconds(2)));
            nav.Publish(Observe("battle", null, [Control("pause")], 3, baseTime.AddSeconds(2.4)));
            nav.Publish(Observe("battle", null, [Control("pause")], 4, baseTime.AddSeconds(2.8)));
            nav.Publish(Observe("battle", null, [Control("pause")], 5, baseTime.AddSeconds(3.2)));
            await WaitUntilAsync(() => scriptExecutor.ExecutedFilePaths.Count == 1);

            // Unexpected pause while script is running -> controller hands off, then runner clicks resume (NOT home) and resumes script!
            nav.Publish(Observe("pause", null, [Control("resume"), Control("home")], 6, baseTime.AddSeconds(4)));
            await WaitUntilAsync(() => !scriptExecutor.IsRunning);
            nav.Publish(Observe("pause", null, [Control("resume"), Control("home")], 7, baseTime.AddSeconds(4.5)));
            await WaitUntilAsync(() => executor.LastClickedControlId == "resume");
            Assert.DoesNotContain("home", executor.ClickedControlIds);

            nav.Publish(Observe("battle", null, [Control("pause")], 8, baseTime.AddSeconds(5)));
            nav.Publish(Observe("battle", null, [Control("pause")], 9, baseTime.AddSeconds(5.4)));
            nav.Publish(Observe("battle", null, [Control("pause")], 10, baseTime.AddSeconds(5.8)));
            nav.Publish(Observe("battle", null, [Control("pause")], 11, baseTime.AddSeconds(6.2)));
            await WaitUntilAsync(() => scriptExecutor.ExecutedFilePaths.Count == 2);

            cts.Cancel();
            await runTask.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            DeleteTempScript(scriptPath);
        }
    }

    [Fact]
    public async Task CustomTask_StartedInBattle_RunsScriptDirectlyWithoutExiting()
    {
        var scriptPath = CreateTempScript();
        try
        {
            var executor = CreateExecutor();
            var scriptExecutor = new RecordingScriptExecutor();
            var nav = new ScriptedNavigationObservationService();
            var runtimeServices = CreateRuntimeServices(executor, nav, scriptExecutor, scriptPath);
            var runner = new AutoTaskRunner(
                AutoTaskStrategyRegistry.Instance,
                runtimeServices,
                AutoTaskRuntimeScriptPreviewService.Instance,
                isRuntimeLoggingEnabled: () => false);

            var runTask = runner.ExecuteAsync(
                new AutoTaskRequest
                {
                    Kind = AutoTaskKind.Custom,
                    StageTarget = CreateTarget(),
                    PreferredScriptPath = scriptPath
                },
                new AutoTaskExecutionOptions
                {
                    RuntimeServices = runtimeServices,
                    DefaultDecisionDelayMs = 10,
                    EnablePreScriptSettingsCheck = false,
                    MaxLoopIterations = 10
                });

            var baseTime = DateTimeOffset.UtcNow.AddSeconds(1);
            nav.Publish(Observe("battle", null, [Control("pause")], 1, baseTime.AddSeconds(1)));
            await WaitUntilAsync(() => scriptExecutor.ExecutedFilePaths.Count == 1);
            Assert.Empty(executor.ClickedControlIds);

            scriptExecutor.CompleteCurrentScript();
            await WaitUntilAsync(() => !scriptExecutor.IsRunning);
            nav.Publish(Observe("victory", null, [Control("home")], 2, baseTime.AddSeconds(2)));
            var result = await runTask.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(AutoTaskExecutionStatus.Completed, result.Status);
        }
        finally
        {
            DeleteTempScript(scriptPath);
        }
    }

    private static TrackingGameUiActionExecutor CreateExecutor()
    {
        var dispatcher = new RecordingInputSimulationCommandDispatcher();
        var input = new ScriptInputSimulationService(new FakeScriptInputSimulationEnvironment(
            new GameWindowInfo((nint)123, "test", new NativeWindowBounds(0, 0, 1920, 1080),
                new NativeWindowBounds(0, 0, 1920, 1080), 1d)), dispatcher);
        return new TrackingGameUiActionExecutor(new GameUiActionExecutor(input));
    }

    private static AutoTaskRuntimeServices CreateRuntimeServices(
        IGameUiActionExecutor actionExecutor,
        INavigationObservationService navigationObservation,
        RecordingScriptExecutor scriptExecutor,
        string scriptPath)
    {
        return new AutoTaskRuntimeServices
        {
            GameUiState = new UnusedUiStateService(),
            NavigationObservation = navigationObservation,
            UiActionExecutor = actionExecutor,
            ScriptResolver = new FixedScriptResolver(scriptPath),
            ScriptExecutor = scriptExecutor,
            ScriptWorker = new ScriptTaskFlowWorker(
                new ScriptExecutionEngineAdapter(scriptExecutor),
                TimeProvider.System)
        };
    }

    private static GameUiSnapshot Observe(
        string pageId,
        string? popupId,
        IReadOnlyList<VisionControl> controls,
        long sequence,
        DateTimeOffset capturedAt)
    {
        return GameUiStateService.Observe(
            new VisionSnapshot("recognized", pageId, popupId, controls),
            sequence,
            capturedAt);
    }

    private static VisionControl Control(string id) =>
        new(id, null, new Rectangle(100, 100, 120, 80), "available", true, default);

    private static StageEntryTarget CreateTarget() => new()
    {
        Map = GameMapType.MonkeyMeadow,
        Difficulty = StageDifficulty.Easy,
        Mode = StageMode.Standard
    };

    private static string CreateTempScript()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ownership-test-{Guid.NewGuid():N}.btd");
        ScriptDocumentService.Instance.Save(path, new ScriptDocument
        {
            Metadata = new ScriptMetadataDocument
            {
                Map = GameMapType.MonkeyMeadow.ToString(),
                Difficulty = StageDifficulty.Easy.ToString(),
                Mode = StageMode.Standard.ToString(),
                Hero = HeroType.Quincy.ToString()
            },
            Instructions = [new ScriptInstructionDocument { CommandType = ScriptCommandType.Comment.ToString() }]
        });
        return path;
    }

    private static void DeleteTempScript(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 3000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            if (DateTime.UtcNow >= deadline)
            {
                throw new TimeoutException("Expected condition was not met before timeout.");
            }

            await Task.Delay(15);
        }
    }

    private sealed class TrackingGameUiActionExecutor(GameUiActionExecutor inner) : IGameUiActionExecutor
    {
        public bool PreconfigureSelectedMapAndHero { get; set; }
        public List<string> ClickedControlIds { get; } = [];
        public string? LastClickedControlId => ClickedControlIds.Count > 0 ? ClickedControlIds[^1] : null;

        public async Task<GameUiActionExecutionResult> ExecuteAsync(
            AutoTaskRuntimeState state,
            GameUiSnapshot snapshot,
            CancellationToken cancellationToken = default)
        {
            if (PreconfigureSelectedMapAndHero && snapshot.Vision?.PageId == "easy")
            {
                state.SetProperty("Vision.SelectedMap", GameMapType.MonkeyMeadow);
                state.SetProperty(LoopStageAutoTaskStateKeys.HeroSelected, true);
            }

            var result = await inner.ExecuteAsync(state, snapshot, cancellationToken).ConfigureAwait(false);
            var marker = " applied ";
            var appliedIndex = result.Message.IndexOf(marker, StringComparison.Ordinal);
            if (appliedIndex >= 0)
            {
                var afterApplied = result.Message[(appliedIndex + marker.Length)..];
                var parts = afterApplied.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2)
                {
                    ClickedControlIds.Add(parts[1]);
                }
            }

            return result;
        }
    }

    private sealed class ScriptedNavigationObservationService : INavigationObservationService
    {
        private readonly object _syncRoot = new();
        private readonly Dictionary<long, Channel<NavigationObservation>> _subscribers = [];
        private long _sequence;
        private long _nextSubscriberId;

        public NavigationObservation? LatestObservation { get; private set; }

        public NavigationObservationDiagnostics GetDiagnostics() => new();

        public void Start(CancellationToken cancellationToken = default)
        {
        }

        public Task StopAsync() => Task.CompletedTask;

        public void Publish(GameUiSnapshot snapshot)
        {
            var observation = new NavigationObservation(
                Interlocked.Increment(ref _sequence),
                snapshot.CapturedAt,
                snapshot);
            Channel<NavigationObservation>[] subscribers;
            lock (_syncRoot)
            {
                LatestObservation = observation;
                subscribers = [.. _subscribers.Values];
            }

            foreach (var subscriber in subscribers)
            {
                subscriber.Writer.TryWrite(observation);
            }
        }

        public void Complete()
        {
            Channel<NavigationObservation>[] subscribers;
            lock (_syncRoot)
            {
                subscribers = [.. _subscribers.Values];
            }

            foreach (var subscriber in subscribers)
            {
                subscriber.Writer.TryComplete();
            }
        }

        public async IAsyncEnumerable<NavigationObservation> SubscribeAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var channel = Channel.CreateUnbounded<NavigationObservation>();
            long id;
            NavigationObservation? latest;
            lock (_syncRoot)
            {
                id = ++_nextSubscriberId;
                _subscribers[id] = channel;
                latest = LatestObservation;
            }

            if (latest is not null)
            {
                channel.Writer.TryWrite(latest);
            }

            try
            {
                await foreach (var item in channel.Reader.ReadAllAsync(cancellationToken))
                {
                    yield return item;
                }
            }
            finally
            {
                lock (_syncRoot)
                {
                    _subscribers.Remove(id);
                }
            }
        }
    }

    private sealed class RecordingScriptExecutor : IAutoTaskScriptExecutor
    {
        private TaskCompletionSource<ScriptExecutionResult>? _currentCompletion;

        public List<string> ExecutedFilePaths { get; } = [];

        public bool IsRunning { get; private set; }

        public event EventHandler<ScriptExecutionProgressSnapshot>? ProgressChanged;

        public bool RequestPause()
        {
            if (!IsRunning)
            {
                return false;
            }

            ProgressChanged?.Invoke(this, new ScriptExecutionProgressSnapshot
            {
                RunState = ScriptExecutionRunState.PauseRequested
            });
            ProgressChanged?.Invoke(this, new ScriptExecutionProgressSnapshot
            {
                RunState = ScriptExecutionRunState.Paused
            });
            return true;
        }

        public bool Resume()
        {
            if (!IsRunning)
            {
                return false;
            }

            ProgressChanged?.Invoke(this, new ScriptExecutionProgressSnapshot
            {
                RunState = ScriptExecutionRunState.Running
            });
            return true;
        }

        public void CompleteCurrentScript()
        {
            _currentCompletion?.TrySetResult(new ScriptExecutionResult
            {
                Status = ScriptExecutionStatus.Completed,
                ExecutedStepCount = 1,
                LastCompletedStepIndex = 0
            });
        }

        public async Task<ScriptExecutionResult> ExecuteAsync(
            string filePath,
            ScriptExecutionOptions options,
            CancellationToken cancellationToken = default)
        {
            IsRunning = true;
            try
            {
                ExecutedFilePaths.Add(filePath);
                ProgressChanged?.Invoke(this, new ScriptExecutionProgressSnapshot());
                _currentCompletion = new TaskCompletionSource<ScriptExecutionResult>(TaskCreationOptions.RunContinuationsAsynchronously);
                using var reg = cancellationToken.Register(() =>
                    _currentCompletion.TrySetResult(new ScriptExecutionResult
                    {
                        Status = ScriptExecutionStatus.Cancelled,
                        ExecutedStepCount = 0,
                        LastCompletedStepIndex = -1
                    }));
                return await _currentCompletion.Task.ConfigureAwait(false);
            }
            finally
            {
                IsRunning = false;
            }
        }
    }

    private sealed class ScriptExecutionEngineAdapter(IAutoTaskScriptExecutor executor) : IScriptTaskFlowExecutionEngine
    {
        public bool IsRunning => executor.IsRunning;

        public event EventHandler<ScriptExecutionProgressSnapshot>? ProgressChanged
        {
            add => executor.ProgressChanged += value;
            remove => executor.ProgressChanged -= value;
        }

        public bool RequestPause() => executor.RequestPause();

        public bool Resume() => executor.Resume();

        public bool RequestStop() => executor.IsRunning;

        public Task<ScriptExecutionResult> ExecuteAsync(
            string filePath,
            ScriptExecutionOptions? options = null,
            CancellationToken cancellationToken = default) =>
            executor.ExecuteAsync(filePath, options ?? new ScriptExecutionOptions(), cancellationToken);
    }

    private sealed class FixedScriptResolver(string filePath) : IAutoTaskScriptResolver
    {
        public Task<AutoTaskScriptResolution> ResolveAsync(
            AutoTaskScriptQuery query,
            AutoTaskRuntimeState state,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new AutoTaskScriptResolution
            {
                IsResolved = true,
                FilePath = filePath,
                Query = query
            });
        }
    }

    private sealed class UnusedUiStateService : IGameUiStateService
    {
        public Task<GameUiSnapshot> CaptureSnapshotAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public void ResetStabilizationState()
        {
        }
    }
}
