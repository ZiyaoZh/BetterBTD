using System.Text.Json;
using Btd6.AutoVision;
using BetterBTD.Core.AutoTasks;
using BetterBTD.Core.AutoTasks.Strategies;
using BetterBTD.Core.AutoTasks.Runtime;
using BetterBTD.Core.ScriptExecution;
using BetterBTD.Core.ScriptExecution.Runtime;
using BetterBTD.Core.Simulator;
using BetterBTD.Helpers;
using BetterBTD.Models;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.GameElements;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Services.Start.Capture;
using BetterBTD.Services.Tasks.AutoTasks;
using BetterBTD.Services.Tasks.CaptureAnalysis;
using BetterBTD.Services.Tasks.Input;
using BetterBTD.Tests.TestDoubles;

namespace BetterBTD.Tests.AutoTasks;

public sealed partial class AutoTaskSkeletonTests
{
    [Fact]
    public async Task LoopLimit_CountsSuccessfulStagesAndStopsAtHome()
    {
        var state = new AutoTaskRuntimeState(new AutoTaskRequest
        {
            Kind = AutoTaskKind.LoopStage, StageTarget = CreateTarget(), MaxRuns = 2
        });
        var strategy = new LoopStageAutoTaskStrategy();
        var home = new GameUiSnapshot { State = GameUiStateId.MainMenu };
        for (var i = 0; i < 2; i++)
        {
            state.BeginStageAttempt();
            state.RecordScriptExecutionResult(CreateSuccessfulScriptResult());
            Assert.True(state.TryRecordStageCompletion(GameUiStateId.StageSettlement));
            Assert.False(state.TryRecordStageCompletion(GameUiStateId.Victory));
            if (i == 0)
                Assert.NotEqual(AutoTaskDecisionKind.Complete, (await strategy.DecideNextAsync(state, home)).Kind);
        }
        Assert.Equal(AutoTaskDecisionKind.Complete, (await strategy.DecideNextAsync(state, home)).Kind);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Runner_WaitsForStableBattleAgainAfterDismissingModeIntro(bool popupDuringResolution)
    {
        var strategy = new StageEntryStrategy();
        var dispatcher = new RecordingInputSimulationCommandDispatcher();
        var input = new ScriptInputSimulationService(new FakeScriptInputSimulationEnvironment(
            new GameWindowInfo((nint)123, "test", new NativeWindowBounds(0, 0, 1920, 1080),
                new NativeWindowBounds(0, 0, 1920, 1080), 1d)), dispatcher);
        var resolver = new RecordingAutoTaskScriptResolver("stage.btd");
        var scriptExecutor = new RecordingAutoTaskScriptExecutor(CreateSuccessfulScriptResult());
        await using var runtime = CreateRuntimeServices(new QueueGameUiStateService([]),
            new GameUiActionExecutor(input), resolver, scriptExecutor);
        var runner = new AutoTaskRunner(new SingleStrategyRegistry(strategy), runtime.Services,
            AutoTaskRuntimeScriptPreviewService.Instance);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var run = runner.ExecuteAsync(new AutoTaskRequest { Kind = strategy.Kind, StageTarget = CreateTarget() },
            cancellationToken: cancellation.Token);

        var waitingFrames = new System.Collections.Concurrent.ConcurrentDictionary<DateTimeOffset, byte>();
        var session = Assert.IsType<AutoTaskExecutionSession>(runner.CurrentSession);
        session.ProgressChanged += (_, progress) =>
        {
            if (progress is { CurrentActivity: AutoTaskActivityKind.Waiting, LastUiSnapshot.CapturedAt: var observedAt })
                waitingFrames.TryAdd(observedAt, 0);
        };

        var timeout = TimeSpan.FromSeconds(2);
        var at = DateTimeOffset.UtcNow.AddSeconds(5);
        var control = new VisionControl("standard", null, new System.Drawing.Rectangle(20, 20, 20, 20),
            "available", true, default);
        runtime.Navigation.Publish(GameUiStateId.EasyModeSelect, new VisionSnapshot("recognized", "easy", null, [control]), at);
        await WaitUntilAsync(() => runner.CurrentSession?.GetSnapshot().NavigationTarget?.Id == "standard", timeout);
        var battle = new VisionSnapshot("recognized", "battle", null, []);
        var intro = new VisionSnapshot("recognized", "battle", "deflation_intro", [control with { Id = "dismiss" }]);

        async Task PublishBattleAndWaitAsync(int milliseconds, int expectedResolutions)
        {
            var capturedAt = at.AddMilliseconds(milliseconds);
            runtime.Navigation.Publish(GameUiStateId.InLevel, battle, capturedAt);
            await WaitUntilAsync(() => waitingFrames.ContainsKey(capturedAt), timeout);
            Assert.Equal(expectedResolutions, resolver.Queries.Count);
            Assert.Empty(scriptExecutor.ExecutedFilePaths);
        }

        await PublishBattleAndWaitAsync(100, 0);
        await PublishBattleAndWaitAsync(500, 0);
        if (popupDuringResolution)
        {
            resolver.Resolving = () =>
                runtime.Navigation.Publish(GameUiStateId.StageHint, intro, at.AddMilliseconds(1150));
            await PublishBattleAndWaitAsync(900, 0);
            runtime.Navigation.Publish(GameUiStateId.InLevel, battle, at.AddMilliseconds(1100));
        }
        else
        {
            runtime.Navigation.Publish(GameUiStateId.StageHint, intro, at.AddMilliseconds(600));
        }
        await WaitUntilAsync(() => runner.CurrentSession?.GetSnapshot().NavigationTarget?.Id == "dismiss", timeout);

        var expectedResolutions = popupDuringResolution ? 1 : 0;
        await PublishBattleAndWaitAsync(1300, expectedResolutions);
        await PublishBattleAndWaitAsync(1700, expectedResolutions);
        await PublishBattleAndWaitAsync(2100, expectedResolutions);
        runtime.Navigation.Publish(GameUiStateId.InLevel, battle, at.AddMilliseconds(2300));
        await WaitUntilAsync(() => runtime.WorkerState == ScriptWorkerState.Completed, timeout);
        runtime.Navigation.Publish(GameUiStateId.Victory, new VisionSnapshot("recognized", "victory", null, []),
            at.AddMilliseconds(2400));

        Assert.Equal(AutoTaskExecutionStatus.Completed, (await run.WaitAsync(timeout)).Status);
        Assert.Single(resolver.Queries);
        Assert.Single(scriptExecutor.ExecutedFilePaths);
    }

    [Fact]
    public async Task Runner_HandlesBattleLevelUpChainAndResumesScriptFromNextStep()
    {
        var strategy = new StageEntryStrategy(endStepIndexExclusive: 5);
        var dispatcher = new RecordingInputSimulationCommandDispatcher();
        var input = new ScriptInputSimulationService(new FakeScriptInputSimulationEnvironment(
            new GameWindowInfo((nint)123, "test", new NativeWindowBounds(0, 0, 1920, 1080),
                new NativeWindowBounds(0, 0, 1920, 1080), 1d)), dispatcher);
        var resolver = new RecordingAutoTaskScriptResolver("stage.btd");
        var scriptExecutor = new ResumableAutoTaskScriptExecutor(cancelledLastCompletedStepIndex: 1);
        await using var runtime = CreateRuntimeServices(new QueueGameUiStateService([]),
            new GameUiActionExecutor(input), resolver, scriptExecutor);
        var runner = new AutoTaskRunner(new SingleStrategyRegistry(strategy), runtime.Services,
            AutoTaskRuntimeScriptPreviewService.Instance);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var run = runner.ExecuteAsync(new AutoTaskRequest { Kind = strategy.Kind, StageTarget = CreateTarget() },
            new AutoTaskExecutionOptions { DefaultDecisionDelayMs = 20, ScriptOffLevelGracePeriod = TimeSpan.FromMinutes(1) },
            cancellation.Token);

        var waitingFrames = new System.Collections.Concurrent.ConcurrentDictionary<DateTimeOffset, byte>();
        var session = Assert.IsType<AutoTaskExecutionSession>(runner.CurrentSession);
        session.ProgressChanged += (_, progress) =>
        {
            if (progress is { CurrentActivity: AutoTaskActivityKind.Waiting, LastUiSnapshot.CapturedAt: var observedAt })
                waitingFrames.TryAdd(observedAt, 0);
        };

        var timeout = TimeSpan.FromSeconds(2);
        var at = DateTimeOffset.UtcNow.AddSeconds(5);
        var control = new VisionControl("standard", null, new System.Drawing.Rectangle(20, 20, 20, 20),
            "available", true, default);
        runtime.Navigation.Publish(GameUiStateId.EasyModeSelect, new VisionSnapshot("recognized", "easy", null, [control]), at);
        await WaitUntilAsync(() => runner.CurrentSession?.GetSnapshot().NavigationTarget?.Id == "standard", timeout);

        var battle = new VisionSnapshot("recognized", "battle", null, []);
        async Task PublishBattleAndWaitAsync(int milliseconds)
        {
            var capturedAt = at.AddMilliseconds(milliseconds);
            runtime.Navigation.Publish(GameUiStateId.InLevel, battle, capturedAt);
            await WaitUntilAsync(() => waitingFrames.ContainsKey(capturedAt), timeout);
        }

        await PublishBattleAndWaitAsync(100);
        await PublishBattleAndWaitAsync(500);
        await PublishBattleAndWaitAsync(900);
        runtime.Navigation.Publish(GameUiStateId.InLevel, battle, at.AddMilliseconds(1200));
        await WaitUntilAsync(() => scriptExecutor.RecordedOptions.Count == 1, timeout);
        Assert.Equal(0, scriptExecutor.RecordedOptions[0].StartStepIndex);
        Assert.Equal(5, scriptExecutor.RecordedOptions[0].EndStepIndexExclusive);

        var levelUp = new VisionSnapshot("recognized", "battle", "player_level_up", [control with { Id = "advance" }]);
        var monkeyUnlock = new VisionSnapshot("recognized", "battle", "monkey_unlock", [control with { Id = "unlock" }]);
        var reward = new VisionSnapshot("recognized", "reward", null, [control with { Id = "dismiss" }]);

        runtime.Navigation.Publish(GameUiStateId.LevelUp, levelUp, at.AddMilliseconds(1300));
        await WaitUntilAsync(() => runner.CurrentSession?.GetSnapshot().NavigationTarget?.Id == "advance", timeout);

        runtime.Navigation.Publish(GameUiStateId.InstaMonkeyReward, monkeyUnlock, at.AddMilliseconds(1400));
        await WaitUntilAsync(() => runner.CurrentSession?.GetSnapshot().NavigationTarget?.Id == "unlock", timeout);

        runtime.Navigation.Publish(GameUiStateId.Reward, reward, at.AddMilliseconds(1500));
        await WaitUntilAsync(() => runner.CurrentSession?.GetSnapshot().NavigationTarget?.Id == "dismiss", timeout);
        Assert.Equal(0, runner.CurrentSession?.GetSnapshot().CompletedStageCount);

        await PublishBattleAndWaitAsync(1600);
        Assert.Single(scriptExecutor.RecordedOptions);
        await PublishBattleAndWaitAsync(2000);
        await PublishBattleAndWaitAsync(2400);
        runtime.Navigation.Publish(GameUiStateId.InLevel, battle, at.AddMilliseconds(2700));
        await WaitUntilAsync(() => scriptExecutor.RecordedOptions.Count == 2, timeout);
        Assert.Equal(2, scriptExecutor.RecordedOptions[1].StartStepIndex);
        Assert.Equal(5, scriptExecutor.RecordedOptions[1].EndStepIndexExclusive);

        scriptExecutor.CompleteCurrent(CreateSuccessfulScriptResult());
        await WaitUntilAsync(() => runtime.WorkerState == ScriptWorkerState.Completed, timeout);
        runtime.Navigation.Publish(GameUiStateId.Victory, new VisionSnapshot("recognized", "victory", null, []),
            at.AddMilliseconds(2800));

        var result = await run.WaitAsync(timeout);
        Assert.Equal(AutoTaskExecutionStatus.Completed, result.Status);
        Assert.Equal(1, result.FinalProgress.CompletedStageCount);
        Assert.Single(resolver.Queries);
    }

    [Fact]
    public async Task Runner_HandlesBattleLevelUpChainAfterScriptCompletedWithoutFalseStageCount()
    {
        var strategy = new StageEntryStrategy();
        var dispatcher = new RecordingInputSimulationCommandDispatcher();
        var input = new ScriptInputSimulationService(new FakeScriptInputSimulationEnvironment(
            new GameWindowInfo((nint)123, "test", new NativeWindowBounds(0, 0, 1920, 1080),
                new NativeWindowBounds(0, 0, 1920, 1080), 1d)), dispatcher);
        var resolver = new RecordingAutoTaskScriptResolver("stage.btd");
        var scriptExecutor = new RecordingAutoTaskScriptExecutor(CreateSuccessfulScriptResult());
        await using var runtime = CreateRuntimeServices(new QueueGameUiStateService([]),
            new GameUiActionExecutor(input), resolver, scriptExecutor);
        var runner = new AutoTaskRunner(new SingleStrategyRegistry(strategy), runtime.Services,
            AutoTaskRuntimeScriptPreviewService.Instance);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var run = runner.ExecuteAsync(new AutoTaskRequest { Kind = strategy.Kind, StageTarget = CreateTarget() },
            new AutoTaskExecutionOptions { DefaultDecisionDelayMs = 20 },
            cancellation.Token);

        var waitingFrames = new System.Collections.Concurrent.ConcurrentDictionary<DateTimeOffset, byte>();
        var session = Assert.IsType<AutoTaskExecutionSession>(runner.CurrentSession);
        session.ProgressChanged += (_, progress) =>
        {
            if (progress is { CurrentActivity: AutoTaskActivityKind.Waiting, LastUiSnapshot.CapturedAt: var observedAt })
                waitingFrames.TryAdd(observedAt, 0);
        };

        var timeout = TimeSpan.FromSeconds(2);
        var at = DateTimeOffset.UtcNow.AddSeconds(5);
        var control = new VisionControl("standard", null, new System.Drawing.Rectangle(20, 20, 20, 20),
            "available", true, default);
        runtime.Navigation.Publish(GameUiStateId.EasyModeSelect, new VisionSnapshot("recognized", "easy", null, [control]), at);
        await WaitUntilAsync(() => runner.CurrentSession?.GetSnapshot().NavigationTarget?.Id == "standard", timeout);

        var battle = new VisionSnapshot("recognized", "battle", null, []);
        async Task PublishBattleAndWaitAsync(int milliseconds)
        {
            var capturedAt = at.AddMilliseconds(milliseconds);
            runtime.Navigation.Publish(GameUiStateId.InLevel, battle, capturedAt);
            await WaitUntilAsync(() => waitingFrames.ContainsKey(capturedAt), timeout);
        }

        await PublishBattleAndWaitAsync(100);
        await PublishBattleAndWaitAsync(500);
        await PublishBattleAndWaitAsync(900);
        runtime.Navigation.Publish(GameUiStateId.InLevel, battle, at.AddMilliseconds(1200));
        await WaitUntilAsync(() => runtime.WorkerState == ScriptWorkerState.Completed, timeout);

        var levelUp = new VisionSnapshot("recognized", "battle", "player_level_up", [control with { Id = "advance" }]);
        var reward = new VisionSnapshot("recognized", "reward", null, [control with { Id = "dismiss" }]);
        runtime.Navigation.Publish(GameUiStateId.LevelUp, levelUp, at.AddMilliseconds(1300));
        await WaitUntilAsync(() => runner.CurrentSession?.GetSnapshot().NavigationTarget?.Id == "advance", timeout);

        runtime.Navigation.Publish(GameUiStateId.Reward, reward, at.AddMilliseconds(1400));
        await WaitUntilAsync(() => runner.CurrentSession?.GetSnapshot().NavigationTarget?.Id == "dismiss", timeout);
        Assert.Equal(0, runner.CurrentSession?.GetSnapshot().CompletedStageCount);

        await PublishBattleAndWaitAsync(1500);
        await PublishBattleAndWaitAsync(1900);
        await PublishBattleAndWaitAsync(2300);
        await PublishBattleAndWaitAsync(2600);
        Assert.Single(scriptExecutor.ExecutedFilePaths);
        Assert.Equal(0, runner.CurrentSession?.GetSnapshot().CompletedStageCount);

        runtime.Navigation.Publish(GameUiStateId.Victory, new VisionSnapshot("recognized", "victory", null, []),
            at.AddMilliseconds(2700));
        var result = await run.WaitAsync(timeout);
        Assert.Equal(AutoTaskExecutionStatus.Completed, result.Status);
        Assert.Equal(1, result.FinalProgress.CompletedStageCount);
        Assert.Single(scriptExecutor.ExecutedFilePaths);
    }

    [Fact]
    public async Task Runner_KeepsActivityRewardOutOfStageProgress()
    {
        var actions = new RecordingGameUiActionExecutor();
        await using var runtime = CreateRuntimeServices(
            new QueueGameUiStateService([]), actions,
            new RecordingAutoTaskScriptResolver("unused.btd"),
            new RecordingAutoTaskScriptExecutor(CreateSuccessfulScriptResult()));
        var strategy = new StageProgressStrategy();
        var runner = new AutoTaskRunner(new SingleStrategyRegistry(strategy), runtime.Services,
            AutoTaskRuntimeScriptPreviewService.Instance);
        var run = runner.ExecuteAsync(new AutoTaskRequest { Kind = strategy.Kind, StageTarget = CreateTarget() });
        var timeout = TimeSpan.FromSeconds(2);

        runtime.Navigation.Publish(GameUiStateId.MapSearch);
        await WaitUntilAsync(() => actions.ObservedStates.Count == 1, timeout);
        runtime.Navigation.Publish(GameUiStateId.ConfirmDialog, new VisionSnapshot("recognized", null, "boss_results", []));
        await WaitUntilAsync(() => actions.ObservedStates.Count == 2, timeout);
        runtime.Navigation.Publish(GameUiStateId.Reward, new VisionSnapshot("recognized", "reward", null, []));
        await WaitUntilAsync(() => actions.ObservedStates.Count == 3, timeout);
        Assert.Equal(0, runner.CurrentSession?.GetSnapshot().CompletedStageCount);

        runtime.Navigation.Publish(GameUiStateId.Victory, new VisionSnapshot("recognized", "victory", null, []));
        var result = await run.WaitAsync(timeout);
        Assert.Equal(AutoTaskExecutionStatus.Completed, result.Status);
        Assert.Equal(1, result.FinalProgress.CompletedStageCount);
        Assert.Equal([GameUiStateId.MapSearch, GameUiStateId.Victory], strategy.ObservedStates);
    }

    [Fact]
    public async Task Runner_PreservesScriptFailureForLocalization_WithoutChangingSerializedFailure()
    {
        var scriptResult = new ScriptExecutionResult
        {
            Status = ScriptExecutionStatus.Failed,
            ExecutedStepCount = 2,
            LastCompletedStepIndex = 1,
            Failure = new ScriptExecutionFailureDetails
            {
                StepIndex = 2,
                CommandType = "UpgradeMonkey",
                Checkpoint = "UpgradeMonkeyPanel",
                Message = "Failed to detect the upgrade panel for the selected monkey.",
                MessageKey = "Editor.Runtime.Error.UpgradeMonkeyPanel",
                MessageArguments = []
            }
        };
        await using var runtime = CreateRuntimeServices(
            new QueueGameUiStateService([new GameUiSnapshot { State = GameUiStateId.InLevel }]),
            new RecordingGameUiActionExecutor(),
            new RecordingAutoTaskScriptResolver("failure.btd"),
            new RecordingAutoTaskScriptExecutor(scriptResult));
        var runner = new AutoTaskRunner();
        var resultTask = runner.ExecuteAsync(
            new AutoTaskRequest
            {
                Kind = AutoTaskKind.Custom,
                StageTarget = CreateTarget(),
                PreferredScriptPath = "failure.btd"
            },
            new AutoTaskExecutionOptions { RuntimeServices = runtime.Services });

        runtime.Navigation.Publish(GameUiStateId.InLevel);
        await WaitUntilAsync(() => runtime.WorkerState == ScriptWorkerState.Failed, TimeSpan.FromSeconds(2));
        runtime.Navigation.Publish(GameUiStateId.InLevel);
        var result = await resultTask.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(AutoTaskExecutionStatus.Failed, result.Status);
        Assert.NotNull(result.Failure);
        Assert.Same(scriptResult, result.Failure.ScriptFailure);
        Assert.Equal(scriptResult.Failure.Message, result.Failure.Message);
        var legacyFailure = new AutoTaskFailureDetails
        {
            Phase = result.Failure.Phase,
            UiState = result.Failure.UiState,
            Checkpoint = result.Failure.Checkpoint,
            Attempt = result.Failure.Attempt,
            Message = result.Failure.Message
        };
        Assert.Equal(JsonSerializer.Serialize(legacyFailure), JsonSerializer.Serialize(result.Failure));
    }

    [Fact]
    public void AutoTaskExecutionOptions_HasNoDefaultLoopLimit()
    {
        var options = new AutoTaskExecutionOptions();

        Assert.Null(options.MaxLoopIterations);
        Assert.Equal(TimeSpan.FromSeconds(5), options.WorkerAcknowledgementTimeout);
        Assert.Equal(TimeSpan.FromSeconds(3), options.ScriptOffLevelGracePeriod);
    }

    [Fact]
    public async Task Runner_RejectsNonPositiveWorkerAcknowledgementTimeout()
    {
        var runner = new AutoTaskRunner();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => runner.ExecuteAsync(
            new AutoTaskRequest { Kind = AutoTaskKind.Custom, StageTarget = CreateTarget() },
            new AutoTaskExecutionOptions { WorkerAcknowledgementTimeout = TimeSpan.Zero }));
    }

    [Fact]
    public void RuntimeState_CountsOnlyConfirmedSuccessfulStageOutcomes()
    {
        var state = new AutoTaskRuntimeState(new AutoTaskRequest
        {
            Kind = AutoTaskKind.LoopStage,
            StageTarget = CreateTarget()
        });

        state.BeginStageAttempt();
        state.RecordScriptExecutionResult(CreateSuccessfulScriptResult());

        Assert.False(state.TryRecordStageCompletion(GameUiStateId.InLevel));
        Assert.True(state.TryRecordStageCompletion(GameUiStateId.StageSettlement));
        Assert.False(state.TryRecordStageCompletion(GameUiStateId.Victory));
        Assert.Equal(1, state.CompletedStageCount);

        state.BeginStageAttempt();
        state.RecordScriptExecutionResult(CreateSuccessfulScriptResult());
        state.RecordStageFailure();

        Assert.False(state.TryRecordStageCompletion(GameUiStateId.Victory));
        Assert.Equal(1, state.CompletedStageCount);
    }

    [Fact]
    public void RuntimeState_FreeplayCountsOnlyAfterTargetRoundAndMainMenu()
    {
        var state = new AutoTaskRuntimeState(new AutoTaskRequest
        {
            Kind = AutoTaskKind.LoopStage,
            StageTarget = CreateTarget(),
            LoopStageRunMode = LoopStageRunMode.FreeplayUntilRound,
            ExitAfterRound = 102
        });

        state.BeginStageAttempt();
        state.RecordScriptExecutionResult(CreateSuccessfulScriptResult());
        state.SetProperty(LoopStageAutoTaskStateKeys.ScriptRunState, LoopStageScriptRunState.WaitingForExit);
        state.SetProperty(LoopStageAutoTaskStateKeys.TargetRoundReached, true);

        Assert.False(state.TryRecordStageCompletion(GameUiStateId.Victory));
        Assert.False(state.TryRecordStageCompletion(GameUiStateId.StageSettlement));
        Assert.True(state.TryRecordStageCompletion(GameUiStateId.MainMenu));
        Assert.Equal(1, state.CompletedStageCount);
    }

    [Fact]
    public void RoundProgressTracker_RequiresConsecutiveValidTargetObservations()
    {
        var tracker = new LoopStageRoundProgressTracker(102);

        Assert.False(tracker.Observe(null));
        Assert.False(tracker.Observe(102));
        Assert.False(tracker.Observe(101));
        Assert.False(tracker.Observe(102));
        Assert.True(tracker.Observe(102));
    }

    [Fact]
    public void RoundProgressTracker_RejectsObviousHighValuesAndRestartsConfirmation()
    {
        var tracker = new LoopStageRoundProgressTracker(102);

        Assert.False(tracker.Observe(102));
        Assert.False(tracker.Observe(999));
        Assert.False(tracker.Observe(102));
        Assert.True(tracker.Observe(102));
    }

    [Fact]
    public async Task Runner_StartsScriptImmediately_WhenAlreadyInLevel()
    {
        var uiStateService = new QueueGameUiStateService(
        [
            new GameUiSnapshot { State = GameUiStateId.InLevel },
            new GameUiSnapshot { State = GameUiStateId.Victory }
        ]);
        var actionExecutor = new RecordingGameUiActionExecutor();
        var scriptResolver = new RecordingAutoTaskScriptResolver("custom-stage.json");
        var scriptExecutor = new RecordingAutoTaskScriptExecutor(CreateSuccessfulScriptResult());
        await using var runtime = CreateRuntimeServices(
            uiStateService,
            actionExecutor,
            scriptResolver,
            scriptExecutor);
        var runtimeServices = runtime.Services;

        var runner = new AutoTaskRunner();
        var resultTask = runner.ExecuteAsync(
            new AutoTaskRequest
            {
                Kind = AutoTaskKind.Custom,
                StageTarget = CreateTarget(),
                PreferredScriptPath = "custom-stage.json"
            },
            new AutoTaskExecutionOptions
            {
                RuntimeServices = runtimeServices,
                MaxLoopIterations = 10,
                ScriptOffLevelGracePeriod = TimeSpan.Zero
            });

        runtime.Navigation.Publish(GameUiStateId.InLevel);
        await WaitUntilAsync(() => scriptExecutor.ExecutedFilePaths.Count == 1, TimeSpan.FromSeconds(2));
        Assert.False(resultTask.IsCompleted);
        runtime.Navigation.Publish(GameUiStateId.Victory);

        var result = await resultTask.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(AutoTaskExecutionStatus.Completed, result.Status);
        Assert.Single(scriptResolver.Queries);
        Assert.Equal("custom-stage.json", scriptResolver.Queries[0].PreferredFilePath);
        Assert.Single(scriptExecutor.ExecutedFilePaths);
        Assert.Equal("custom-stage.json", scriptExecutor.ExecutedFilePaths[0]);
        Assert.Empty(actionExecutor.ObservedStates);
        Assert.Equal(1, result.FinalProgress.CompletedStageCount);
        Assert.Equal(0, uiStateService.CaptureCount);
        Assert.Equal(1, runtime.Navigation.StartCount);
        Assert.Equal(1, runtime.Navigation.StopCount);
    }

    [Fact]
    public async Task Runner_NavigatesBeforeStartingScript_WhenNotYetInLevel()
    {
        var uiStateService = new QueueGameUiStateService(
        [
            new GameUiSnapshot { State = GameUiStateId.MainMenu },
            new GameUiSnapshot { State = GameUiStateId.InLevel },
            new GameUiSnapshot { State = GameUiStateId.Victory }
        ]);
        var actionExecutor = new RecordingGameUiActionExecutor();
        var scriptResolver = new RecordingAutoTaskScriptResolver("nav-stage.json");
        var scriptExecutor = new RecordingAutoTaskScriptExecutor(CreateSuccessfulScriptResult());

        await using var runtime = CreateRuntimeServices(
            uiStateService,
            actionExecutor,
            scriptResolver,
            scriptExecutor);
        var runtimeServices = runtime.Services;

        var runner = new AutoTaskRunner();
        var resultTask = runner.ExecuteAsync(
            new AutoTaskRequest
            {
                Kind = AutoTaskKind.Custom,
                StageTarget = CreateTarget(),
                PreferredScriptPath = "nav-stage.json"
            },
            new AutoTaskExecutionOptions
            {
                RuntimeServices = runtimeServices,
                MaxLoopIterations = 10
            });

        runtime.Navigation.Publish(GameUiStateId.MainMenu);
        await WaitUntilAsync(() => actionExecutor.ObservedStates.Count == 1, TimeSpan.FromSeconds(2));
        runtime.Navigation.Publish(GameUiStateId.InLevel);
        await WaitUntilAsync(() => scriptExecutor.ExecutedFilePaths.Count == 1, TimeSpan.FromSeconds(2));
        runtime.Navigation.Publish(GameUiStateId.Victory);

        var result = await resultTask.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(AutoTaskExecutionStatus.Completed, result.Status);
        Assert.Single(actionExecutor.ObservedStates);
        Assert.Equal(GameUiStateId.MainMenu, actionExecutor.ObservedStates[0]);
        Assert.Single(scriptExecutor.ExecutedFilePaths);
        Assert.Equal(0, uiStateService.CaptureCount);
    }

    [Fact]
    public async Task Runner_IgnoresObservationPublishedBeforeExecution()
    {
        var uiStateService = new QueueGameUiStateService([]);
        var scriptExecutor = new RecordingAutoTaskScriptExecutor(CreateSuccessfulScriptResult());
        await using var runtime = CreateRuntimeServices(
            uiStateService,
            new RecordingGameUiActionExecutor(),
            new RecordingAutoTaskScriptResolver("custom-stage.json"),
            scriptExecutor);
        runtime.Navigation.Publish(GameUiStateId.InLevel);

        var runner = new AutoTaskRunner();
        var executionTask = runner.ExecuteAsync(
            new AutoTaskRequest
            {
                Kind = AutoTaskKind.Custom,
                StageTarget = CreateTarget(),
                PreferredScriptPath = "custom-stage.json"
            },
            new AutoTaskExecutionOptions
            {
                RuntimeServices = runtime.Services,
                MaxLoopIterations = 10
            });

        await WaitUntilAsync(() => runtime.Navigation.StartCount == 1, TimeSpan.FromSeconds(2));
        Assert.Empty(scriptExecutor.ExecutedFilePaths);

        runtime.Navigation.Publish(GameUiStateId.InLevel);
        await WaitUntilAsync(() => scriptExecutor.ExecutedFilePaths.Count == 1, TimeSpan.FromSeconds(2));
        runtime.Navigation.Publish(GameUiStateId.Victory);

        var result = await executionTask.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(AutoTaskExecutionStatus.Completed, result.Status);
    }

    [Fact]
    public async Task Runner_ResetsUiStateStabilization_BeforeAndAfterExecution()
    {
        var uiStateService = new QueueGameUiStateService(
        [
            new GameUiSnapshot { State = GameUiStateId.InLevel },
            new GameUiSnapshot { State = GameUiStateId.Victory }
        ]);
        var scriptExecutor = new RecordingAutoTaskScriptExecutor(CreateSuccessfulScriptResult());
        await using var runtime = CreateRuntimeServices(
            uiStateService,
            new RecordingGameUiActionExecutor(),
            new RecordingAutoTaskScriptResolver("custom-stage.json"),
            scriptExecutor);
        var runtimeServices = runtime.Services;

        var runner = new AutoTaskRunner();
        var resultTask = runner.ExecuteAsync(
            new AutoTaskRequest
            {
                Kind = AutoTaskKind.Custom,
                StageTarget = CreateTarget(),
                PreferredScriptPath = "custom-stage.json"
            },
            new AutoTaskExecutionOptions
            {
                RuntimeServices = runtimeServices,
                MaxLoopIterations = 10
            });

        runtime.Navigation.Publish(GameUiStateId.InLevel);
        await WaitUntilAsync(() => scriptExecutor.ExecutedFilePaths.Count == 1, TimeSpan.FromSeconds(2));
        runtime.Navigation.Publish(GameUiStateId.Victory);

        var result = await resultTask.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(AutoTaskExecutionStatus.Completed, result.Status);
        Assert.Equal(2, uiStateService.ResetCount);
    }

    [Fact]
    public async Task Runner_ForwardsPauseAndResume_ToUnderlyingScriptExecutor()
    {
        var uiStateService = new QueueGameUiStateService(
        [
            new GameUiSnapshot { State = GameUiStateId.InLevel },
            new GameUiSnapshot { State = GameUiStateId.Victory }
        ]);
        var scriptExecutor = new BlockingAutoTaskScriptExecutor();

        await using var runtime = CreateRuntimeServices(
            uiStateService,
            new RecordingGameUiActionExecutor(),
            new RecordingAutoTaskScriptResolver("blocking-stage.json"),
            scriptExecutor);
        var runtimeServices = runtime.Services;

        var runner = new AutoTaskRunner();
        var executionTask = runner.ExecuteAsync(
            new AutoTaskRequest
            {
                Kind = AutoTaskKind.Custom,
                StageTarget = CreateTarget(),
                PreferredScriptPath = "blocking-stage.json"
            },
            new AutoTaskExecutionOptions
            {
                RuntimeServices = runtimeServices,
                MaxLoopIterations = 10
            });

        runtime.Navigation.Publish(GameUiStateId.InLevel);
        await scriptExecutor.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(
            AutoTaskActivityKind.ExecutingScript,
            runner.CurrentSession?.GetSnapshot().CurrentActivity);

        Assert.True(runner.RequestPause());
        Assert.Equal(1, scriptExecutor.PauseRequestCount);

        Assert.True(runner.Resume());
        Assert.Equal(1, scriptExecutor.ResumeCount);

        scriptExecutor.Complete(CreateSuccessfulScriptResult());
        await WaitUntilAsync(
            () => runtime.WorkerState == ScriptWorkerState.Completed,
            TimeSpan.FromSeconds(2));
        runtime.Navigation.Publish(GameUiStateId.Victory);

        var result = await executionTask.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(AutoTaskExecutionStatus.Completed, result.Status);
    }

    [Fact]
    public async Task Runner_CancellationSignalsUnderlyingStageScriptWorker()
    {
        var uiStateService = new QueueGameUiStateService(
        [
            new GameUiSnapshot { State = GameUiStateId.InLevel }
        ]);
        var strategy = new InterruptAwareCollectionStrategy();
        var scriptExecutor = new DelayedCancellationAutoTaskScriptExecutor();
        await using var runtime = CreateRuntimeServices(
            uiStateService,
            CreateCollectionExecutor(),
            new RecordingAutoTaskScriptResolver("collection-stage.json"),
            scriptExecutor);
        var runtimeServices = runtime.Services;
        var runner = new AutoTaskRunner(
            new SingleStrategyRegistry(strategy),
            runtimeServices,
            AutoTaskRuntimeScriptPreviewService.Instance);
        using var cancellationSource = new CancellationTokenSource();

        var executionTask = runner.ExecuteAsync(
            new AutoTaskRequest
            {
                Kind = AutoTaskKind.Collection,
                StageTarget = CreateTarget(),
                PreferredScriptPath = "collection-stage.json"
            },
            new AutoTaskExecutionOptions
            {
                RuntimeServices = runtimeServices,
                MaxLoopIterations = 10
            },
            cancellationSource.Token);

        await EnterCollectionStageAsync(runtime, runner);
        await scriptExecutor.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        cancellationSource.Cancel();
        try
        {
            await scriptExecutor.CancellationObserved.Task.WaitAsync(TimeSpan.FromSeconds(2));
            scriptExecutor.AllowExit();
            var result = await executionTask.WaitAsync(TimeSpan.FromSeconds(2));

            Assert.Equal(AutoTaskExecutionStatus.Cancelled, result.Status);
            Assert.False(scriptExecutor.IsRunning);
        }
        finally
        {
            scriptExecutor.AllowExit();
        }

        await WaitUntilAsync(() => !scriptExecutor.IsRunning, TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task Runner_FailsWhenNavigationRuntimeIsMissing()
    {
        var uiStateService = new QueueGameUiStateService(
        [
            new GameUiSnapshot { State = GameUiStateId.InLevel }
        ]);
        var scriptExecutor = new RecordingAutoTaskScriptExecutor(CreateSuccessfulScriptResult());
        var runtimeServices = new AutoTaskRuntimeServices
        {
            GameUiState = uiStateService,
            UiActionExecutor = new RecordingGameUiActionExecutor(),
            ScriptResolver = new RecordingAutoTaskScriptResolver("custom-stage.json"),
            ScriptExecutor = scriptExecutor
        };
        var runner = new AutoTaskRunner();

        var result = await runner.ExecuteAsync(
            new AutoTaskRequest
            {
                Kind = AutoTaskKind.Custom,
                StageTarget = CreateTarget(),
                PreferredScriptPath = "custom-stage.json"
            },
            new AutoTaskExecutionOptions
            {
                RuntimeServices = runtimeServices,
                MaxLoopIterations = 10,
                ScriptOffLevelGracePeriod = TimeSpan.Zero
            });

        Assert.Equal(AutoTaskExecutionStatus.Failed, result.Status);
        Assert.Equal("NavigationController", result.Failure?.Checkpoint);
        Assert.Empty(scriptExecutor.ExecutedFilePaths);
    }

    [Fact]
    public async Task Runner_InterruptsCollectionScript_WhenDefeatUiDetected()
    {
        var uiStateService = new QueueGameUiStateService(
        [
            new GameUiSnapshot { State = GameUiStateId.InLevel },
            new GameUiSnapshot { State = GameUiStateId.Defeat }
        ]);
        var strategy = new InterruptAwareCollectionStrategy();
        var scriptExecutor = new BlockingAutoTaskScriptExecutor();

        await using var runtime = CreateRuntimeServices(
            uiStateService,
            CreateCollectionExecutor(),
            new RecordingAutoTaskScriptResolver("collection-stage.json"),
            scriptExecutor);
        var runtimeServices = runtime.Services;

        var runner = new AutoTaskRunner(
            new SingleStrategyRegistry(strategy),
            runtimeServices,
            AutoTaskRuntimeScriptPreviewService.Instance);

        var resultTask = runner.ExecuteAsync(
            new AutoTaskRequest
            {
                Kind = AutoTaskKind.Collection,
                StageTarget = CreateTarget(),
                PreferredScriptPath = "collection-stage.json"
            },
            new AutoTaskExecutionOptions
            {
                RuntimeServices = runtimeServices,
                MaxLoopIterations = 10,
                ScriptOffLevelGracePeriod = TimeSpan.Zero
            });

        await EnterCollectionStageAsync(runtime, runner);
        await scriptExecutor.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        runtime.Navigation.Publish(GameUiStateId.Defeat);

        var result = await resultTask.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(AutoTaskExecutionStatus.Completed, result.Status);
        await WaitUntilAsync(() => scriptExecutor.CancellationObserved, TimeSpan.FromSeconds(2));
        Assert.Equal(new[] { GameUiStateId.Defeat }, strategy.InterruptedSnapshots);
    }

    [Fact]
    public async Task Runner_InterruptsCollectionScript_WhenSettlementUiDetected()
    {
        var uiStateService = new QueueGameUiStateService(
        [
            new GameUiSnapshot { State = GameUiStateId.InLevel },
            new GameUiSnapshot { State = GameUiStateId.StageSettlement }
        ]);
        var strategy = new InterruptAwareCollectionStrategy();
        var scriptExecutor = new BlockingAutoTaskScriptExecutor();

        await using var runtime = CreateRuntimeServices(
            uiStateService,
            CreateCollectionExecutor(),
            new RecordingAutoTaskScriptResolver("collection-stage.json"),
            scriptExecutor);
        var runtimeServices = runtime.Services;

        var runner = new AutoTaskRunner(
            new SingleStrategyRegistry(strategy),
            runtimeServices,
            AutoTaskRuntimeScriptPreviewService.Instance);

        var resultTask = runner.ExecuteAsync(
            new AutoTaskRequest
            {
                Kind = AutoTaskKind.Collection,
                StageTarget = CreateTarget(),
                PreferredScriptPath = "collection-stage.json"
            },
            new AutoTaskExecutionOptions
            {
                RuntimeServices = runtimeServices,
                MaxLoopIterations = 10,
                ScriptOffLevelGracePeriod = TimeSpan.Zero
            });

        await EnterCollectionStageAsync(runtime, runner);
        await scriptExecutor.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        runtime.Navigation.Publish(GameUiStateId.StageSettlement);

        var result = await resultTask.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(AutoTaskExecutionStatus.Completed, result.Status);
        await WaitUntilAsync(() => scriptExecutor.CancellationObserved, TimeSpan.FromSeconds(2));
        Assert.Equal(new[] { GameUiStateId.StageSettlement }, strategy.InterruptedSnapshots);
    }

    [Fact]
    public async Task Runner_WaitsForResultAfterScriptWorkerCompletes()
    {
        var uiStateService = new QueueGameUiStateService(
        [
            new GameUiSnapshot { State = GameUiStateId.InLevel },
            new GameUiSnapshot { State = GameUiStateId.Victory }
        ]);
        var scriptExecutor = new RecordingAutoTaskScriptExecutor(CreateSuccessfulScriptResult());
        await using var runtime = CreateRuntimeServices(
            uiStateService,
            new RecordingGameUiActionExecutor(),
            new RecordingAutoTaskScriptResolver("custom-stage.json"),
            scriptExecutor);
        var runner = new AutoTaskRunner();

        var executionTask = runner.ExecuteAsync(
            new AutoTaskRequest
            {
                Kind = AutoTaskKind.Custom,
                StageTarget = CreateTarget(),
                PreferredScriptPath = "custom-stage.json"
            },
            new AutoTaskExecutionOptions
            {
                RuntimeServices = runtime.Services,
                MaxLoopIterations = 10
            });

        runtime.Navigation.Publish(GameUiStateId.InLevel);
        await WaitUntilAsync(() => scriptExecutor.ExecutedFilePaths.Count == 1, TimeSpan.FromSeconds(2));

        Assert.False(executionTask.IsCompleted);

        runtime.Navigation.Publish(GameUiStateId.Victory);
        var result = await executionTask.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(AutoTaskExecutionStatus.Completed, result.Status);
    }

    private static TestAutoTaskRuntime CreateRuntimeServices(
        IGameUiStateService gameUiState,
        IGameUiActionExecutor actionExecutor,
        IAutoTaskScriptResolver scriptResolver,
        IAutoTaskScriptExecutor scriptExecutor)
    {
        return new TestAutoTaskRuntime(
            gameUiState,
            actionExecutor,
            scriptResolver,
            scriptExecutor);
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var startedAt = DateTime.UtcNow;
        while (!condition())
        {
            if (DateTime.UtcNow - startedAt >= timeout)
            {
                throw new TimeoutException("Expected condition was not reached before the timeout.");
            }

            await Task.Delay(20);
        }
    }

    private static StageEntryTarget CreateTarget()
    {
        return new StageEntryTarget
        {
            Map = GameMapType.MonkeyMeadow,
            Difficulty = StageDifficulty.Easy,
            Mode = StageMode.Standard
        };
    }

    private static ScriptExecutionResult CreateSuccessfulScriptResult()
    {
        return new ScriptExecutionResult
        {
            Status = ScriptExecutionStatus.Completed,
            ExecutedStepCount = 1,
            LastCompletedStepIndex = 0,
            FinalProgress = new ScriptExecutionProgressSnapshot()
        };
    }

    private sealed class QueueGameUiStateService : IGameUiStateService
    {
        private readonly Queue<GameUiSnapshot> _snapshots;
        private GameUiSnapshot _lastSnapshot;
        public int CaptureCount { get; private set; }
        public int ResetCount { get; private set; }

        public QueueGameUiStateService(IEnumerable<GameUiSnapshot> snapshots)
        {
            _snapshots = new Queue<GameUiSnapshot>(snapshots);
            _lastSnapshot = _snapshots.Count > 0 ? _snapshots.Peek() : new GameUiSnapshot { State = GameUiStateId.Unknown };
        }

        public Task<GameUiSnapshot> CaptureSnapshotAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CaptureCount++;

            if (_snapshots.Count > 0)
            {
                _lastSnapshot = _snapshots.Dequeue();
            }

            return Task.FromResult(_lastSnapshot);
        }

        public void ResetStabilizationState()
        {
            ResetCount++;
        }
    }

    private sealed class RecordingGameUiActionExecutor : IGameUiActionExecutor
    {
        public List<GameUiStateId> ObservedStates { get; } = [];

        public Task<GameUiActionExecutionResult> ExecuteAsync(
            AutoTaskRuntimeState state,
            GameUiSnapshot snapshot,
            CancellationToken cancellationToken = default)
        {
            ObservedStates.Add(snapshot.State);

            return Task.FromResult(new GameUiActionExecutionResult
            {
                Succeeded = true,
                RecommendedDelayMs = 0
            });
        }
    }

    private sealed class RecordingAutoTaskScriptResolver : IAutoTaskScriptResolver
    {
        private readonly string _resolvedFilePath;

        public RecordingAutoTaskScriptResolver(string resolvedFilePath)
        {
            _resolvedFilePath = resolvedFilePath;
        }

        public List<AutoTaskScriptQuery> Queries { get; } = [];

        public Action? Resolving { get; set; }

        public Task<AutoTaskScriptResolution> ResolveAsync(
            AutoTaskScriptQuery query,
            AutoTaskRuntimeState state,
            CancellationToken cancellationToken = default)
        {
            Queries.Add(query);
            Resolving?.Invoke();

            return Task.FromResult(new AutoTaskScriptResolution
            {
                IsResolved = true,
                FilePath = _resolvedFilePath,
                Query = query,
                Message = "Resolved by test double."
            });
        }
    }

    private sealed class RecordingAutoTaskScriptExecutor : IAutoTaskScriptExecutor
    {
        private readonly ScriptExecutionResult _result;

        public RecordingAutoTaskScriptExecutor(ScriptExecutionResult result)
        {
            _result = result;
        }

        public event EventHandler<ScriptExecutionProgressSnapshot>? ProgressChanged;

        public List<string> ExecutedFilePaths { get; } = [];

        public bool IsRunning => false;

        public bool RequestPause()
        {
            return false;
        }

        public bool Resume()
        {
            return false;
        }

        public Task<ScriptExecutionResult> ExecuteAsync(
            string filePath,
            ScriptExecutionOptions options,
            CancellationToken cancellationToken = default)
        {
            ExecutedFilePaths.Add(filePath);
            ProgressChanged?.Invoke(this, new ScriptExecutionProgressSnapshot
            {
                CurrentStepIndex = 0,
                LastCompletedStepIndex = -1,
                RunState = ScriptExecutionRunState.Running
            });
            return Task.FromResult(_result);
        }
    }

    private sealed class BlockingAutoTaskScriptExecutor : IAutoTaskScriptExecutor
    {
        private readonly TaskCompletionSource<ScriptExecutionResult> _completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<bool> Started { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public event EventHandler<ScriptExecutionProgressSnapshot>? ProgressChanged;

        public int PauseRequestCount { get; private set; }

        public int ResumeCount { get; private set; }

        public bool CancellationObserved { get; private set; }

        public bool IsRunning { get; private set; }

        public bool RequestPause()
        {
            PauseRequestCount++;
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
            ResumeCount++;
            ProgressChanged?.Invoke(this, new ScriptExecutionProgressSnapshot
            {
                RunState = ScriptExecutionRunState.Running
            });
            return true;
        }

        public async Task<ScriptExecutionResult> ExecuteAsync(
            string filePath,
            ScriptExecutionOptions options,
            CancellationToken cancellationToken = default)
        {
            IsRunning = true;
            Started.TrySetResult(true);
            ProgressChanged?.Invoke(this, new ScriptExecutionProgressSnapshot
            {
                CurrentStepIndex = 0,
                LastCompletedStepIndex = -1,
                RunState = ScriptExecutionRunState.Running
            });

            try
            {
                return await _completion.Task.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                CancellationObserved = true;
                return new ScriptExecutionResult
                {
                    Status = ScriptExecutionStatus.Cancelled,
                    ExecutedStepCount = 0,
                    LastCompletedStepIndex = -1,
                    FinalProgress = new ScriptExecutionProgressSnapshot
                    {
                        RunState = ScriptExecutionRunState.Cancelled
                    }
                };
            }
            finally
            {
                IsRunning = false;
            }
        }

        public void Complete(ScriptExecutionResult result)
        {
            _completion.TrySetResult(result);
        }
    }

    private sealed class ResumableAutoTaskScriptExecutor(int cancelledLastCompletedStepIndex) : IAutoTaskScriptExecutor
    {
        private TaskCompletionSource<ScriptExecutionResult> _completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public event EventHandler<ScriptExecutionProgressSnapshot>? ProgressChanged;

        public List<ScriptExecutionOptions> RecordedOptions { get; } = [];

        public bool IsRunning { get; private set; }

        public bool RequestPause()
        {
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

        public bool Resume() => true;

        public async Task<ScriptExecutionResult> ExecuteAsync(
            string filePath,
            ScriptExecutionOptions options,
            CancellationToken cancellationToken = default)
        {
            _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            IsRunning = true;
            RecordedOptions.Add(options);
            ProgressChanged?.Invoke(this, new ScriptExecutionProgressSnapshot
            {
                CurrentStepIndex = options.StartStepIndex,
                LastCompletedStepIndex = options.StartStepIndex - 1,
                RunState = ScriptExecutionRunState.Running
            });

            try
            {
                return await _completion.Task.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return new ScriptExecutionResult
                {
                    Status = ScriptExecutionStatus.Cancelled,
                    ExecutedStepCount = Math.Max(0, cancelledLastCompletedStepIndex - options.StartStepIndex + 1),
                    LastCompletedStepIndex = cancelledLastCompletedStepIndex,
                    FinalProgress = new ScriptExecutionProgressSnapshot
                    {
                        LastCompletedStepIndex = cancelledLastCompletedStepIndex,
                        RunState = ScriptExecutionRunState.Cancelled
                    }
                };
            }
            finally
            {
                IsRunning = false;
            }
        }

        public void CompleteCurrent(ScriptExecutionResult result) => _completion.TrySetResult(result);
    }

    private sealed class DelayedCancellationAutoTaskScriptExecutor : IAutoTaskScriptExecutor
    {
        private readonly TaskCompletionSource _allowExit = new(
            TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Started { get; } = new(
            TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource CancellationObserved { get; } = new(
            TaskCreationOptions.RunContinuationsAsynchronously);

        public event EventHandler<ScriptExecutionProgressSnapshot>? ProgressChanged;

        public bool IsRunning { get; private set; }

        public bool RequestPause() => false;

        public bool Resume() => false;

        public async Task<ScriptExecutionResult> ExecuteAsync(
            string filePath,
            ScriptExecutionOptions options,
            CancellationToken cancellationToken = default)
        {
            IsRunning = true;
            Started.TrySetResult();
            ProgressChanged?.Invoke(this, new ScriptExecutionProgressSnapshot
            {
                RunState = ScriptExecutionRunState.Running
            });

            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                throw new InvalidOperationException("The cancellation test script unexpectedly completed.");
            }
            catch (OperationCanceledException)
            {
                CancellationObserved.TrySetResult();
                await _allowExit.Task;
                return new ScriptExecutionResult
                {
                    Status = ScriptExecutionStatus.Cancelled,
                    ExecutedStepCount = 0,
                    LastCompletedStepIndex = -1,
                    FinalProgress = new ScriptExecutionProgressSnapshot
                    {
                        RunState = ScriptExecutionRunState.Cancelled
                    }
                };
            }
            finally
            {
                IsRunning = false;
            }
        }

        public void AllowExit()
        {
            _allowExit.TrySetResult();
        }
    }

    private sealed class TestAutoTaskRuntime : IAsyncDisposable
    {
        private readonly ScriptTaskFlowWorker _worker;

        public TestAutoTaskRuntime(
            IGameUiStateService gameUiState,
            IGameUiActionExecutor actionExecutor,
            IAutoTaskScriptResolver scriptResolver,
            IAutoTaskScriptExecutor scriptExecutor)
        {
            Navigation = new TestNavigationObservationService();
            _worker = new ScriptTaskFlowWorker(
                new AutoTaskScriptExecutionEngineAdapter(scriptExecutor),
                TimeProvider.System);
            Services = new AutoTaskRuntimeServices
            {
                GameUiState = gameUiState,
                NavigationObservation = Navigation,
                UiActionExecutor = actionExecutor,
                ScriptResolver = scriptResolver,
                ScriptExecutor = scriptExecutor,
                ScriptWorker = _worker
            };
        }

        public TestNavigationObservationService Navigation { get; }

        public AutoTaskRuntimeServices Services { get; }

        public ScriptWorkerState WorkerState => _worker.State;

        public async ValueTask DisposeAsync()
        {
            await Navigation.StopAsync();
            await _worker.StopAsync();
        }
    }

    private sealed class TestNavigationObservationService : INavigationObservationService
    {
        private readonly object _syncRoot = new();
        private readonly Dictionary<long, System.Threading.Channels.Channel<NavigationObservation>> _subscribers = [];
        private long _sequence;
        private long _nextSubscriberId;
        private bool _isRunning;

        public NavigationObservation? LatestObservation { get; private set; }

        public int StartCount { get; private set; }

        public int StopCount { get; private set; }

        public NavigationObservationDiagnostics GetDiagnostics()
        {
            return new NavigationObservationDiagnostics
            {
                IsRunning = _isRunning,
                PublishedCount = Volatile.Read(ref _sequence)
            };
        }

        public void Start(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_syncRoot)
            {
                StartCount++;
                _isRunning = true;
            }
        }

        public async IAsyncEnumerable<NavigationObservation> SubscribeAsync(
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var channel = System.Threading.Channels.Channel.CreateBounded<NavigationObservation>(
                new System.Threading.Channels.BoundedChannelOptions(1)
                {
                    SingleReader = true,
                    SingleWriter = false,
                    AllowSynchronousContinuations = false,
                    FullMode = System.Threading.Channels.BoundedChannelFullMode.DropOldest
                });
            long subscriberId;

            lock (_syncRoot)
            {
                subscriberId = ++_nextSubscriberId;
                _subscribers.Add(subscriberId, channel);
                if (LatestObservation is not null)
                {
                    channel.Writer.TryWrite(LatestObservation);
                }
            }

            try
            {
                await foreach (var observation in channel.Reader.ReadAllAsync(cancellationToken))
                {
                    yield return observation;
                }
            }
            finally
            {
                lock (_syncRoot)
                {
                    _subscribers.Remove(subscriberId);
                }

                channel.Writer.TryComplete();
            }
        }

        public Task StopAsync()
        {
            lock (_syncRoot)
            {
                StopCount++;
                _isRunning = false;
            }

            return Task.CompletedTask;
        }

        public void Publish(GameUiStateId state, VisionSnapshot? vision = null, DateTimeOffset? frameTime = null)
        {
            var capturedAt = frameTime ?? DateTimeOffset.UtcNow;
            var sequence = Interlocked.Increment(ref _sequence);
            var snapshot = new GameUiSnapshot
            {
                CapturedAt = capturedAt,
                State = state,
                Vision = vision,
                SourceFrameSequence = frameTime.HasValue ? sequence : 0
            };
            var observation = new NavigationObservation(
                sequence,
                capturedAt,
                snapshot);
            lock (_syncRoot)
            {
                LatestObservation = observation;
                foreach (var subscriber in _subscribers.Values)
                {
                    Assert.True(subscriber.Writer.TryWrite(observation));
                }
            }
        }
    }

    private sealed class AutoTaskScriptExecutionEngineAdapter : IScriptTaskFlowExecutionEngine
    {
        private readonly IAutoTaskScriptExecutor _executor;

        public AutoTaskScriptExecutionEngineAdapter(IAutoTaskScriptExecutor executor)
        {
            _executor = executor;
        }

        public bool IsRunning => _executor.IsRunning;

        public event EventHandler<ScriptExecutionProgressSnapshot>? ProgressChanged
        {
            add => _executor.ProgressChanged += value;
            remove => _executor.ProgressChanged -= value;
        }

        public bool RequestPause() => _executor.RequestPause();

        public bool Resume() => _executor.Resume();

        public bool RequestStop() => _executor.IsRunning;

        public Task<ScriptExecutionResult> ExecuteAsync(
            string filePath,
            ScriptExecutionOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            return _executor.ExecuteAsync(
                filePath,
                options ?? new ScriptExecutionOptions(),
                cancellationToken);
        }
    }

    private static GameUiActionExecutor CreateCollectionExecutor()
    {
        var input = new ScriptInputSimulationService(new FakeScriptInputSimulationEnvironment(
            new GameWindowInfo((nint)123, "test", new NativeWindowBounds(0, 0, 1920, 1080),
                new NativeWindowBounds(0, 0, 1920, 1080), 1d)), new RecordingInputSimulationCommandDispatcher());
        return new GameUiActionExecutor(input);
    }

    private static async Task EnterCollectionStageAsync(TestAutoTaskRuntime runtime, AutoTaskRunner runner)
    {
        var session = Assert.IsType<AutoTaskExecutionSession>(runner.CurrentSession);
        var waitingFrames = new System.Collections.Concurrent.ConcurrentDictionary<DateTimeOffset, byte>();
        session.ProgressChanged += (_, progress) =>
        {
            if (progress is { CurrentActivity: AutoTaskActivityKind.Waiting, LastUiSnapshot.CapturedAt: var observedAt })
                waitingFrames.TryAdd(observedAt, 0);
        };
        var at = DateTimeOffset.UtcNow.AddSeconds(3);
        var timeout = TimeSpan.FromSeconds(2);
        var standard = new VisionControl("standard", null, new System.Drawing.Rectangle(20, 20, 20, 20),
            "available", true, default);
        runtime.Navigation.Publish(GameUiStateId.EasyModeSelect,
            new VisionSnapshot("recognized", "easy", null, [standard]), at);
        await WaitUntilAsync(() => session.GetSnapshot().NavigationTarget?.Id == "standard", timeout);

        var battle = new VisionSnapshot("recognized", "battle", null, []);
        foreach (int milliseconds in new[] { 100, 500, 900 })
        {
            var captured = at.AddMilliseconds(milliseconds);
            runtime.Navigation.Publish(GameUiStateId.InLevel, battle, captured);
            await WaitUntilAsync(() => waitingFrames.ContainsKey(captured), timeout);
        }
        runtime.Navigation.Publish(GameUiStateId.InLevel, battle, at.AddMilliseconds(1300));
    }

    private sealed class InterruptAwareCollectionStrategy : IAutoTaskStrategy
    {
        public AutoTaskKind Kind => AutoTaskKind.Collection;

        public List<GameUiStateId> InterruptedSnapshots { get; } = [];

        public Task<AutoTaskDecision> DecideNextAsync(
            AutoTaskRuntimeState state,
            GameUiSnapshot snapshot,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (snapshot.State == GameUiStateId.EasyModeSelect)
            {
                var query = new AutoTaskScriptQuery { Kind = Kind, StageTarget = state.Request.StageTarget,
                    PreferredFilePath = state.Request.PreferredScriptPath };
                state.SetProperty(CollectionAutoTaskStrategy.StageKey,
                    new CollectionAutoTaskStrategy.Stage(state.Request.StageTarget, HeroType.Quincy, query));
                state.SetProperty(CollectionAutoTaskStrategy.HeroSelected, true);
                state.SetProperty("Vision.SelectedMap", state.Request.StageTarget.Map);
            }

            if (state.HasPendingScriptOutcome)
            {
                InterruptedSnapshots.Add(snapshot.State);
                return Task.FromResult(AutoTaskDecision.Complete($"Handled collection result UI '{snapshot.State}'."));
            }

            if (snapshot.State == GameUiStateId.InLevel)
            {
                return Task.FromResult(AutoTaskDecision.StartScript(
                    new AutoTaskScriptQuery
                    {
                        Kind = AutoTaskKind.Collection,
                        StageTarget = state.Request.StageTarget,
                        PreferredFilePath = "collection-stage.json",
                        Description = "Start collection test script."
                    },
                    "Start collection test script."));
            }

            return Task.FromResult(AutoTaskDecision.Navigate("Advance collection test flow."));
        }
    }

    private sealed class InterruptAwareRaceStrategy : IAutoTaskStrategy
    {
        public AutoTaskKind Kind => AutoTaskKind.Race;

        public List<GameUiStateId> InterruptedSnapshots { get; } = [];

        public Task<AutoTaskDecision> DecideNextAsync(
            AutoTaskRuntimeState state,
            GameUiSnapshot snapshot,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (state.HasPendingScriptOutcome)
            {
                InterruptedSnapshots.Add(snapshot.State);
                return Task.FromResult(AutoTaskDecision.Complete($"Handled race UI '{snapshot.State}'."));
            }

            if (snapshot.State == GameUiStateId.InLevel)
            {
                return Task.FromResult(AutoTaskDecision.StartScript(
                    new AutoTaskScriptQuery
                    {
                        Kind = AutoTaskKind.Race,
                        StageTarget = state.Request.StageTarget,
                        PreferredFilePath = "race-stage.json",
                        Description = "Start race test script."
                    },
                    "Start race test script."));
            }

            return Task.FromResult(AutoTaskDecision.Navigate("Advance race test flow."));
        }
    }

    private sealed class StageEntryStrategy(int? endStepIndexExclusive = null) : IAutoTaskStrategy
    {
        public AutoTaskKind Kind => AutoTaskKind.GoldBalloon;
        private bool _scriptCompleted;

        public Task<AutoTaskDecision> DecideNextAsync(AutoTaskRuntimeState state, GameUiSnapshot snapshot,
            CancellationToken cancellationToken = default)
        {
            if (state.HasPendingScriptOutcome)
            {
                state.ClearPendingScriptOutcome();
                state.ClearActiveScript();
                _scriptCompleted = true;
            }

            if (snapshot.State == GameUiStateId.EasyModeSelect)
            {
                state.SetProperty(GoldBalloonAutoTaskStateKeys.ResolvedScriptContext, new GoldBalloonAutoTaskScriptContext
                {
                    Map = GameMapType.MonkeyMeadow, Difficulty = StageDifficulty.Easy, Mode = StageMode.Standard,
                    Hero = HeroType.Quincy, FilePath = "stage.btd"
                });
                state.SetProperty(GoldBalloonAutoTaskStateKeys.HeroSelected, true);
                state.SetProperty("Vision.SelectedMap", GameMapType.MonkeyMeadow);
            }

            return Task.FromResult(snapshot.State switch
            {
                GameUiStateId.InLevel when _scriptCompleted => AutoTaskDecision.Wait("Waiting for stage outcome.", 20),
                GameUiStateId.InLevel => AutoTaskDecision.StartScript(new AutoTaskScriptQuery
                {
                    Kind = Kind,
                    EndStepIndexExclusive = endStepIndexExclusive
                }, "Run stage."),
                GameUiStateId.Victory => AutoTaskDecision.Complete("Stage outcome observed."),
                _ => AutoTaskDecision.Navigate("Navigate to stage.")
            });
        }
    }

    private sealed class StageProgressStrategy : IAutoTaskStrategy
    {
        public AutoTaskKind Kind => AutoTaskKind.GoldBalloon;
        public List<GameUiStateId> ObservedStates { get; } = [];

        public Task<AutoTaskDecision> DecideNextAsync(AutoTaskRuntimeState state, GameUiSnapshot snapshot,
            CancellationToken cancellationToken = default)
        {
            ObservedStates.Add(snapshot.State);
            if (snapshot.State == GameUiStateId.MapSearch)
            {
                state.RecordScriptExecutionResult(CreateSuccessfulScriptResult());
                return Task.FromResult(AutoTaskDecision.Navigate("Continue to stage outcome."));
            }

            return Task.FromResult(AutoTaskDecision.Complete("Stage outcome observed."));
        }
    }

    private sealed class SingleStrategyRegistry : IAutoTaskStrategyRegistry
    {
        private readonly IAutoTaskStrategy _strategy;

        public SingleStrategyRegistry(IAutoTaskStrategy strategy)
        {
            _strategy = strategy;
        }

        public IAutoTaskStrategy GetRequiredStrategy(AutoTaskKind kind)
        {
            Assert.Equal(_strategy.Kind, kind);
            return _strategy;
        }
    }
}
