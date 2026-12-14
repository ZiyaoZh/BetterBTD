using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Btd6.AutoVision;
using BetterBTD.Core.AutoTasks;
using BetterBTD.Core.AutoTasks.Runtime;
using BetterBTD.Core.ScriptExecution;
using BetterBTD.Core.ScriptExecution.Runtime;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.ScriptExecution;

namespace BetterBTD.Tests.AutoTasks;

public sealed class AutoTaskNavigationControllerTests
{
    [Fact]
    public async Task RaceLosingCapture_StopsWorkerAndReportsTimeout()
    {
        var observations = new TestObservationService();
        var engine = new ControllableEngine();
        var worker = new ScriptTaskFlowWorker(engine, TimeProvider.System);
        try
        {
            var controller = new AutoTaskNavigationController(observations, worker,
                raceUnknownTimeout: TimeSpan.FromSeconds(10));
            var at = DateTimeOffset.UtcNow;
            var run = controller.RunAsync("race.json", CreateOptions());
            observations.Publish(GameUiStateId.InLevel, at);
            await engine.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
            observations.Publish(GameUiStateId.Unknown, at.AddSeconds(1));
            observations.Publish(GameUiStateId.Unknown, at.AddSeconds(12));
            var result = await run.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal(ScriptExecutionStatus.Failed, result.ScriptResult.Status);
            Assert.IsType<TimeoutException>(result.ScriptResult.Exception);
            Assert.False(engine.IsRunning);
        }
        finally
        {
            await worker.StopAsync();
        }
    }

    [Fact]
    public async Task CompletedScript_RemainsIdleInLevel_ThenHandsPageToNavigation()
    {
        var observations = new TestObservationService();
        var engine = new ControllableEngine();
        var worker = new ScriptTaskFlowWorker(engine, TimeProvider.System);
        var controller = CreateController(observations, worker);
        var startedAt = DateTimeOffset.UtcNow;

        var runTask = controller.RunAsync("completed.json", CreateOptions());
        observations.Publish(GameUiStateId.InLevel, startedAt);
        await engine.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        engine.Complete(ScriptExecutionStatus.Completed);
        await WaitUntilAsync(() => worker.State == ScriptWorkerState.Completed);

        observations.Publish(GameUiStateId.InLevel, startedAt.AddSeconds(1));
        await Task.Delay(50);

        Assert.False(runTask.IsCompleted);
        Assert.Equal(1, engine.ExecuteCallCount);
        Assert.Equal(0, engine.RequestPauseCallCount);

        observations.Publish(GameUiStateId.Victory, startedAt.AddSeconds(2));
        var result = await runTask.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(ScriptExecutionStatus.Completed, result.ScriptResult.Status);
        Assert.Equal(GameUiStateId.Victory, result.HandoffSnapshot?.State);
        Assert.Equal(StageChallengeState.NavigationFallback, controller.State);
        Assert.Equal(0, observations.StartCount);
        Assert.Equal(0, observations.StopCount);
        await worker.StopAsync();
    }

    [Fact]
    public async Task SharedActivityResult_HandsOffWithoutWaitingForOffLevelGrace()
    {
        var observations = new TestObservationService();
        var engine = new ControllableEngine();
        var worker = new ScriptTaskFlowWorker(engine, TimeProvider.System);
        var controller = new AutoTaskNavigationController(observations, worker,
            offLevelGracePeriod: TimeSpan.FromMinutes(1), handlesSharedActivityResults: true);
        var at = DateTimeOffset.UtcNow;
        var runTask = controller.RunAsync("shared-result.json", CreateOptions());
        observations.Publish(GameUiStateId.InLevel, at);
        await engine.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var popup = new VisionSnapshot("recognized", null, "boss_results", []);

        observations.Publish(GameUiStateId.ConfirmDialog, at.AddSeconds(1), popup);
        var result = await runTask.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Same(popup, result.HandoffSnapshot?.Vision);
        Assert.Equal(ScriptExecutionStatus.Cancelled, result.ScriptResult.Status);
        Assert.Equal(0, result.ScriptResult.LastCompletedStepIndex);
        Assert.Equal(1, engine.RequestPauseCallCount);
        Assert.False(engine.IsRunning);
        await worker.StopAsync();
    }

    [Fact]
    public async Task ModeIntroBeforeWorkerStart_IsHandedBackToNavigation()
    {
        var observations = new TestObservationService();
        var engine = new ControllableEngine();
        var worker = new ScriptTaskFlowWorker(engine, TimeProvider.System);
        var controller = new AutoTaskNavigationController(observations, worker, handlesSharedActivityResults: true);
        var popup = new VisionSnapshot("recognized", "battle", "deflation_intro", []);
        var runTask = controller.RunAsync("intro.json", CreateOptions());

        observations.Publish(GameUiStateId.StageHint, DateTimeOffset.UtcNow, popup);
        var result = await runTask.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Same(popup, result.HandoffSnapshot?.Vision);
        Assert.Equal(ScriptExecutionStatus.Cancelled, result.ScriptResult.Status);
        Assert.Equal(-1, result.ScriptResult.LastCompletedStepIndex);
        Assert.Equal(0, engine.ExecuteCallCount);
        await worker.StopAsync();
    }

    [Theory]
    [InlineData("player_level_up", GameUiStateId.LevelUp)]
    [InlineData("monkey_unlock", GameUiStateId.InstaMonkeyReward)]
    public async Task BattleLevelUpPopup_HandsOffWithoutWaitingForOffLevelGrace(string popupId, GameUiStateId uiState)
    {
        var observations = new TestObservationService();
        var engine = new ControllableEngine();
        var worker = new ScriptTaskFlowWorker(engine, TimeProvider.System);
        var controller = new AutoTaskNavigationController(observations, worker,
            offLevelGracePeriod: TimeSpan.FromMinutes(1), handlesSharedActivityResults: true);
        var at = DateTimeOffset.UtcNow;
        var runTask = controller.RunAsync("level-up.json", CreateOptions());
        observations.Publish(GameUiStateId.InLevel, at);
        await engine.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var popup = new VisionSnapshot("recognized", "battle", popupId, []);

        observations.Publish(uiState, at.AddSeconds(1), popup);
        var result = await runTask.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Same(popup, result.HandoffSnapshot?.Vision);
        Assert.Equal(ScriptExecutionStatus.Cancelled, result.ScriptResult.Status);
        Assert.Equal(0, result.ScriptResult.LastCompletedStepIndex);
        Assert.Equal(1, engine.RequestPauseCallCount);
        Assert.False(engine.IsRunning);
        await worker.StopAsync();
    }

    [Fact]
    public async Task BattleLevelUpPopupBeforeWorkerStart_IsHandedBackToNavigation()
    {
        var observations = new TestObservationService();
        var engine = new ControllableEngine();
        var worker = new ScriptTaskFlowWorker(engine, TimeProvider.System);
        var controller = new AutoTaskNavigationController(observations, worker, handlesSharedActivityResults: true);
        var popup = new VisionSnapshot("recognized", "battle", "player_level_up", []);
        var runTask = controller.RunAsync("level-up.json", CreateOptions());

        observations.Publish(GameUiStateId.LevelUp, DateTimeOffset.UtcNow, popup);
        var result = await runTask.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Same(popup, result.HandoffSnapshot?.Vision);
        Assert.Equal(ScriptExecutionStatus.Cancelled, result.ScriptResult.Status);
        Assert.Equal(-1, result.ScriptResult.LastCompletedStepIndex);
        Assert.Equal(0, engine.ExecuteCallCount);
        await worker.StopAsync();
    }

    [Fact]
    public async Task BattleMapConfirmation_KeepsInputWithTheRunningScript()
    {
        var observations = new TestObservationService();
        var engine = new ControllableEngine();
        var worker = new ScriptTaskFlowWorker(engine, TimeProvider.System);
        var controller = CreateController(observations, worker);
        var at = DateTimeOffset.UtcNow;
        var popup = new VisionSnapshot("recognized", "battle", "battle_map_confirm", []);
        var runTask = controller.RunAsync("map-interaction.json", CreateOptions());
        observations.Publish(GameUiStateId.InLevel, at);
        await engine.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));

        observations.Publish(GameUiStateId.StageSettings, at.AddSeconds(1));
        observations.Publish(GameUiStateId.ConfirmDialog, at.AddSeconds(7), popup);
        observations.Publish(GameUiStateId.ConfirmDialog, at.AddSeconds(13), popup);
        observations.Publish(GameUiStateId.InLevel, at.AddSeconds(14));
        await WaitUntilAsync(() => controller.Transitions.Any(transition =>
            transition.CurrentState == StageChallengeState.InLevel && transition.NavigationSequence == 3));

        Assert.Equal(0, engine.RequestPauseCallCount);
        Assert.Equal(1, engine.ExecuteCallCount);
        engine.Complete(ScriptExecutionStatus.Completed);
        await WaitUntilAsync(() => worker.State == ScriptWorkerState.Completed);
        observations.Publish(GameUiStateId.Victory, at.AddSeconds(15));
        var result = await runTask.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(ScriptExecutionStatus.Completed, result.ScriptResult.Status);
        Assert.Equal(GameUiStateId.Victory, result.HandoffSnapshot?.State);
        await worker.StopAsync();
    }

    [Fact]
    public async Task PersistentOffLevelPage_WaitsForScriptCancellationBeforeHandoff()
    {
        var observations = new TestObservationService();
        var engine = new ControllableEngine();
        var worker = new ScriptTaskFlowWorker(engine, TimeProvider.System);
        var controller = CreateController(observations, worker);
        var startedAt = DateTimeOffset.UtcNow;

        var runTask = controller.RunAsync("handoff.json", CreateOptions());
        observations.Publish(GameUiStateId.InLevel, startedAt);
        await engine.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        observations.Publish(GameUiStateId.StageHint, startedAt.AddSeconds(1));
        observations.Publish(GameUiStateId.InLevel, startedAt.AddSeconds(2));
        observations.Publish(GameUiStateId.StageHint, startedAt.AddSeconds(5));
        observations.Publish(GameUiStateId.Unknown, startedAt.AddSeconds(7));
        observations.Publish(GameUiStateId.MainMenu, startedAt.AddSeconds(10));
        observations.Publish(GameUiStateId.MainMenu, startedAt.AddSeconds(16));

        var result = await runTask.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(ScriptExecutionStatus.Cancelled, result.ScriptResult.Status);
        Assert.Equal(GameUiStateId.MainMenu, result.HandoffSnapshot?.State);
        Assert.Equal(ScriptWorkerState.Cancelled, worker.State);
        Assert.Equal(1, engine.RequestPauseCallCount);
        Assert.True(engine.RequestStopCallCount > 0);
        await worker.StopAsync();
    }

    [Fact]
    public async Task OffLevelScreenTransitions_ResetPerScreenGracePeriodAndAllowScriptFlow()
    {
        var observations = new TestObservationService();
        var engine = new ControllableEngine();
        var worker = new ScriptTaskFlowWorker(engine, TimeProvider.System);
        var controller = new AutoTaskNavigationController(
            observations,
            worker,
            acknowledgementTimeout: TimeSpan.FromSeconds(2),
            offLevelGracePeriod: TimeSpan.FromSeconds(3));
        var startedAt = DateTimeOffset.UtcNow;

        var runTask = controller.RunAsync("freeplay-flow.json", CreateOptions());
        observations.Publish(GameUiStateId.InLevel, startedAt);
        await engine.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));

        observations.Publish(GameUiStateId.StageSettlement, startedAt.AddSeconds(1));
        observations.Publish(GameUiStateId.StageSettlement, startedAt.AddSeconds(3));
        observations.Publish(GameUiStateId.Victory, startedAt.AddSeconds(3.5));
        observations.Publish(GameUiStateId.Victory, startedAt.AddSeconds(5.5));
        observations.Publish(GameUiStateId.FreeplayPrompt, startedAt.AddSeconds(6));
        observations.Publish(GameUiStateId.InLevel, startedAt.AddSeconds(7.5));

        await WaitUntilAsync(() => controller.Transitions.Any(transition =>
            transition.CurrentState == StageChallengeState.InLevel && transition.NavigationSequence == 7));

        Assert.Equal(0, engine.RequestPauseCallCount);
        Assert.Equal(1, engine.ExecuteCallCount);
        engine.Complete(ScriptExecutionStatus.Completed);
        await WaitUntilAsync(() => worker.State == ScriptWorkerState.Completed);
        observations.Publish(GameUiStateId.Victory, startedAt.AddSeconds(9));
        var result = await runTask.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(ScriptExecutionStatus.Completed, result.ScriptResult.Status);
        await worker.StopAsync();
    }

    [Fact]
    public async Task HandoffOnScriptCompletedInLevel_ReturnsImmediatelyWhileStillInLevel()
    {
        var observations = new TestObservationService();
        var engine = new ControllableEngine();
        var worker = new ScriptTaskFlowWorker(engine, TimeProvider.System);
        var controller = new AutoTaskNavigationController(
            observations,
            worker,
            acknowledgementTimeout: TimeSpan.FromSeconds(2),
            offLevelGracePeriod: TimeSpan.FromSeconds(3),
            handoffOnScriptCompletedInLevel: true);
        var startedAt = DateTimeOffset.UtcNow;

        var runTask = controller.RunAsync("freeplay-complete.json", CreateOptions());
        observations.Publish(GameUiStateId.InLevel, startedAt);
        await engine.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));

        engine.Complete(ScriptExecutionStatus.Completed);
        await WaitUntilAsync(() => worker.State == ScriptWorkerState.Completed);
        observations.Publish(GameUiStateId.InLevel, startedAt.AddSeconds(1));

        var result = await runTask.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(ScriptExecutionStatus.Completed, result.ScriptResult.Status);
        Assert.Equal(GameUiStateId.InLevel, result.HandoffSnapshot?.State);
        await worker.StopAsync();
    }

    [Fact]
    public async Task ShouldCancelScriptInLevel_CancelsRunningScriptAndHandsOffImmediately()
    {
        var observations = new TestObservationService();
        var engine = new ControllableEngine();
        var worker = new ScriptTaskFlowWorker(engine, TimeProvider.System);
        var targetReached = false;
        var controller = new AutoTaskNavigationController(
            observations,
            worker,
            acknowledgementTimeout: TimeSpan.FromSeconds(2),
            offLevelGracePeriod: TimeSpan.FromSeconds(3),
            handoffOnScriptCompletedInLevel: true,
            shouldCancelScriptInLevel: _ => targetReached);
        var startedAt = DateTimeOffset.UtcNow;

        var runTask = controller.RunAsync("freeplay-cancel.json", CreateOptions());
        observations.Publish(GameUiStateId.InLevel, startedAt);
        await engine.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));

        observations.Publish(GameUiStateId.InLevel, startedAt.AddSeconds(1));
        Assert.False(runTask.IsCompleted);

        targetReached = true;
        observations.Publish(GameUiStateId.InLevel, startedAt.AddSeconds(2));

        var result = await runTask.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(ScriptExecutionStatus.Cancelled, result.ScriptResult.Status);
        Assert.Equal(GameUiStateId.InLevel, result.HandoffSnapshot?.State);
        Assert.Equal(ScriptWorkerState.Cancelled, worker.State);
        Assert.Equal(1, engine.RequestPauseCallCount);
        Assert.True(engine.RequestStopCallCount > 0);
        await worker.StopAsync();
    }

    [Fact]
    public async Task ReusedWorker_StartsScriptForEachNewControllerAttempt()
    {
        var engine = new ControllableEngine();
        var worker = new ScriptTaskFlowWorker(engine, TimeProvider.System);
        var startedAt = DateTimeOffset.UtcNow;

        var firstObservations = new TestObservationService();
        var firstController = CreateController(firstObservations, worker);
        var firstRun = firstController.RunAsync("first.json", CreateOptions());
        firstObservations.Publish(GameUiStateId.InLevel, startedAt);
        await WaitUntilAsync(() => engine.ExecuteCallCount == 1);
        engine.Complete(ScriptExecutionStatus.Completed);
        await WaitUntilAsync(() => worker.State == ScriptWorkerState.Completed);
        firstObservations.Publish(GameUiStateId.Victory, startedAt.AddSeconds(1));
        _ = await firstRun.WaitAsync(TimeSpan.FromSeconds(2));

        var secondObservations = new TestObservationService();
        var secondController = CreateController(secondObservations, worker);
        var secondRun = secondController.RunAsync("second.json", CreateOptions());
        secondObservations.Publish(GameUiStateId.InLevel, startedAt.AddSeconds(2));
        await WaitUntilAsync(() => engine.ExecuteCallCount == 2);

        Assert.False(secondRun.IsCompleted);
        Assert.Equal(ScriptWorkerState.Running, worker.State);

        engine.Complete(ScriptExecutionStatus.Completed);
        await WaitUntilAsync(() => worker.State == ScriptWorkerState.Completed);
        secondObservations.Publish(GameUiStateId.Victory, startedAt.AddSeconds(3));
        var result = await secondRun.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(ScriptExecutionStatus.Completed, result.ScriptResult.Status);
        await worker.StopAsync();
    }

    private static AutoTaskNavigationController CreateController(
        TestObservationService observations,
        ScriptTaskFlowWorker worker)
    {
        return new AutoTaskNavigationController(
            observations,
            worker,
            acknowledgementTimeout: TimeSpan.FromSeconds(1),
            offLevelGracePeriod: TimeSpan.FromSeconds(5));
    }

    private static ScriptExecutionOptions CreateOptions()
    {
        return new ScriptExecutionOptions
        {
            RequireCaptureService = false,
            RequireTargetWindow = false
        };
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var timeoutAt = DateTime.UtcNow.AddSeconds(2);
        while (!condition())
        {
            if (DateTime.UtcNow >= timeoutAt)
                throw new TimeoutException("Expected condition was not reached.");
            await Task.Delay(10);
        }
    }

    private sealed class TestObservationService : INavigationObservationService
    {
        private readonly Channel<NavigationObservation> _channel = Channel.CreateUnbounded<NavigationObservation>();
        private long _sequence;

        public NavigationObservation? LatestObservation { get; private set; }

        public int StartCount { get; private set; }

        public int StopCount { get; private set; }

        public NavigationObservationDiagnostics GetDiagnostics() => new();

        public void Start(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            StartCount++;
        }

        public async IAsyncEnumerable<NavigationObservation> SubscribeAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await foreach (var observation in _channel.Reader.ReadAllAsync(cancellationToken))
                yield return observation;
        }

        public Task StopAsync()
        {
            StopCount++;
            _channel.Writer.TryComplete();
            return Task.CompletedTask;
        }

        public void Publish(GameUiStateId state, DateTimeOffset capturedAt, VisionSnapshot? vision = null)
        {
            var snapshot = new GameUiSnapshot { State = state, CapturedAt = capturedAt, Vision = vision };
            LatestObservation = new NavigationObservation(
                Interlocked.Increment(ref _sequence),
                capturedAt,
                snapshot);
            Assert.True(_channel.Writer.TryWrite(LatestObservation));
        }
    }

    private sealed class ControllableEngine : IScriptTaskFlowExecutionEngine
    {
        private TaskCompletionSource<ScriptExecutionResult> _completion = CreateCompletion();

        public bool IsRunning { get; private set; }

        public int ExecuteCallCount { get; private set; }

        public int RequestPauseCallCount { get; private set; }

        public int ResumeCallCount { get; private set; }

        public int RequestStopCallCount { get; private set; }

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public event EventHandler<ScriptExecutionProgressSnapshot>? ProgressChanged;

        public bool RequestPause()
        {
            RequestPauseCallCount++;
            ProgressChanged?.Invoke(this, new ScriptExecutionProgressSnapshot { RunState = ScriptExecutionRunState.PauseRequested });
            ProgressChanged?.Invoke(this, new ScriptExecutionProgressSnapshot { RunState = ScriptExecutionRunState.Paused });
            return true;
        }

        public bool Resume()
        {
            ResumeCallCount++;
            ProgressChanged?.Invoke(this, new ScriptExecutionProgressSnapshot { RunState = ScriptExecutionRunState.Running });
            return true;
        }

        public bool RequestStop()
        {
            RequestStopCallCount++;
            Complete(ScriptExecutionStatus.Cancelled);
            return true;
        }

        public Task<ScriptExecutionResult> ExecuteAsync(
            string filePath,
            ScriptExecutionOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            ExecuteCallCount++;
            IsRunning = true;
            _completion = CreateCompletion();
            cancellationToken.Register(() => Complete(ScriptExecutionStatus.Cancelled));
            Started.TrySetResult();
            return _completion.Task;
        }

        public void Complete(ScriptExecutionStatus status)
        {
            IsRunning = false;
            _completion.TrySetResult(new ScriptExecutionResult
            {
                Status = status,
                ExecutedStepCount = 1,
                LastCompletedStepIndex = 0
            });
        }

        private static TaskCompletionSource<ScriptExecutionResult> CreateCompletion()
        {
            return new TaskCompletionSource<ScriptExecutionResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }
}
