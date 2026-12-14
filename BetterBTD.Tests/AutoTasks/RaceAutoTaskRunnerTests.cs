using System.IO;
using Btd6.AutoVision;
using BetterBTD.Core.AutoTasks;
using BetterBTD.Core.AutoTasks.Runtime;
using BetterBTD.Helpers;
using BetterBTD.Models;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Services.Tasks.AutoTasks;
using BetterBTD.Services.Tasks.CaptureAnalysis;
using BetterBTD.Services.Tasks.Input;
using BetterBTD.Tests.TestDoubles;
using OpenCvSharp;

namespace BetterBTD.Tests.AutoTasks;

public sealed partial class AutoTaskSkeletonTests
{
    [Fact]
    public async Task RaceRunner_RetriesAfterLossAndPaidWin_StopsAtTargetWins()
    {
        var executor = new RecordingAutoTaskScriptExecutor(CreateSuccessfulScriptResult());
        await using var replay = new RaceReplay(executor, targetWins: 2);
        await replay.ClickAsync(RacePage("home", null, "race"), "race");
        await replay.ClickAsync(RaceFixture("race-event.jpg"), "start");
        await replay.ClickAsync(RaceFixture("race-intro.png"), "dismiss");
        var battle = RaceFixture("race-running.jpg");
        await replay.StartScriptAsync(battle, () => executor.ExecutedFilePaths.Count == 1);
        await replay.ClickAsync(RacePage("defeat", null, "retryRace"), "retryRace");
        await replay.ClickAsync(RacePage("defeat", "race_retry_confirm", "confirm"), "confirm");
        await replay.StartScriptAsync(battle, () => executor.ExecutedFilePaths.Count == 2);
        await replay.ClickAsync(RaceFixture("race-victory-paid.jpg"), "retryRace");
        await replay.ClickAsync(RaceFixture("race-retry-confirm-victory.png"), "confirm");
        await replay.StartScriptAsync(battle, () => executor.ExecutedFilePaths.Count == 3);
        replay.Publish(RaceFixture("race-victory.jpg"));

        var result = await replay.FinishAsync();
        Assert.Equal(AutoTaskExecutionStatus.Completed, result.Status);
        Assert.Equal(2, result.FinalProgress.CompletedStageCount);
        var stats = result.FinalProgress.RaceStats;
        Assert.NotNull(stats);
        Assert.Equal(3, stats.Attempts);
        Assert.Equal(1, stats.Losses);
        Assert.Equal(2, stats.Wins);
        Assert.Equal("02:18.83", stats.LastTime);
        Assert.Equal("02:18.16", stats.BestTime);
        Assert.Equal(3, executor.ExecutedFilePaths.Count);
    }

    [Fact]
    public async Task RaceRunner_ResumesAfterLevelUp_ResetsScriptAfterFreeRetry()
    {
        var executor = new ResumableAutoTaskScriptExecutor(cancelledLastCompletedStepIndex: 1);
        await using var replay = new RaceReplay(executor, targetWins: 1);
        var battle = RaceFixture("race-running.jpg");
        await replay.StartScriptAsync(battle, () => executor.RecordedOptions.Count == 1);
        await replay.ClickAsync(RacePage("battle", "player_level_up", "advance"), "advance");
        await replay.StartScriptAsync(battle, () => executor.RecordedOptions.Count == 2);
        await replay.ClickAsync(RaceFixture("race-defeat-pass.jpg"), "retryRace");
        await replay.StartScriptAsync(battle, () => executor.RecordedOptions.Count == 3);
        replay.Publish(RaceFixture("race-victory.jpg"));

        var result = await replay.FinishAsync();
        Assert.Equal(AutoTaskExecutionStatus.Completed, result.Status);
        Assert.Equal(new[] { 0, 2, 0 }, executor.RecordedOptions.Select(option => option.StartStepIndex));
        Assert.Equal(2, result.FinalProgress.RaceStats?.Attempts);
        Assert.Equal(1, result.FinalProgress.RaceStats?.Wins);
    }

    [Fact]
    public async Task RaceRunner_StopsAfterThreeConsecutiveScriptErrors()
    {
        var executor = new RecordingAutoTaskScriptExecutor(new ScriptExecutionResult
        {
            Status = ScriptExecutionStatus.Failed,
            ExecutedStepCount = 1,
            LastCompletedStepIndex = 0,
            Failure = new ScriptExecutionFailureDetails { StepIndex = 1, Message = "Placement failed." },
            FinalProgress = new ScriptExecutionProgressSnapshot()
        });
        await using var replay = new RaceReplay(executor, targetWins: 0);
        var battle = RaceFixture("race-running.jpg");
        var pause = RaceFixture("race-pause-pass.jpg");
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            await replay.StartScriptAsync(battle, () => executor.ExecutedFilePaths.Count == attempt);
            await WaitUntilAsync(() => replay.WorkerState == ScriptWorkerState.Failed, TimeSpan.FromSeconds(3));
            if (attempt == 3)
            {
                replay.Publish(battle);
                break;
            }
            await replay.ClickAsync(battle, "pause");
            await replay.ClickAsync(pause, "retryRace");
        }

        var result = await replay.FinishAsync();
        Assert.Equal(AutoTaskExecutionStatus.Failed, result.Status);
        Assert.Equal("Error.AutoTask.Race.ScriptFailures", result.Failure?.MessageKey);
        Assert.Equal(1, result.Failure?.ScriptFailure?.Failure?.StepIndex);
        Assert.Equal(3, executor.ExecutedFilePaths.Count);
        Assert.Equal(0, result.FinalProgress.CompletedStageCount);
    }

    private static VisionSnapshot RaceFixture(string fileName)
    {
        using var image = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Vision", "Fixtures", fileName));
        return AutoVisionFrames.Read(image);
    }

    private static VisionSnapshot RacePage(string page, string? popup, string action) =>
        new("recognized", page, popup,
            [new VisionControl(action, null, new System.Drawing.Rectangle(20, 20, 20, 20), "available", true, default)]);

    private sealed class RaceReplay : IAsyncDisposable
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);
        private readonly TestAutoTaskRuntime _runtime;
        private readonly AutoTaskExecutionSession _session;
        private readonly System.Collections.Concurrent.ConcurrentDictionary<DateTimeOffset, byte> _waitingFrames = [];
        private readonly CancellationTokenSource _cancellation = new(TimeSpan.FromSeconds(20));
        private readonly Task<AutoTaskExecutionResult> _run;
        private DateTimeOffset _at = DateTimeOffset.UtcNow.AddSeconds(10);

        public RaceReplay(IAutoTaskScriptExecutor executor, int targetWins)
        {
            var bounds = new NativeWindowBounds(0, 0, 1920, 1080);
            var input = new ScriptInputSimulationService(new FakeScriptInputSimulationEnvironment(
                new GameWindowInfo((nint)123, "test", bounds, bounds, 1d)), new RecordingInputSimulationCommandDispatcher());
            _runtime = CreateRuntimeServices(new QueueGameUiStateService([]), new GameUiActionExecutor(input),
                new RecordingAutoTaskScriptResolver("race.btd"), executor);
            var runner = new AutoTaskRunner(AutoTaskStrategyRegistry.Instance, _runtime.Services,
                AutoTaskRuntimeScriptPreviewService.Instance);
            _run = runner.ExecuteAsync(new AutoTaskRequest
            {
                Kind = AutoTaskKind.Race,
                StageTarget = CreateTarget(),
                PreferredScriptPath = "race.btd",
                RaceTargetWins = targetWins
            }, new AutoTaskExecutionOptions { DefaultDecisionDelayMs = 20, ScriptOffLevelGracePeriod = TimeSpan.Zero },
                _cancellation.Token);
            _session = Assert.IsType<AutoTaskExecutionSession>(runner.CurrentSession);
            _session.ProgressChanged += (_, progress) =>
            {
                if (progress is { CurrentActivity: AutoTaskActivityKind.Waiting, LastUiSnapshot.CapturedAt: var at })
                    _waitingFrames.TryAdd(at, 0);
            };
        }

        public ScriptWorkerState WorkerState => _runtime.WorkerState;

        public void Publish(VisionSnapshot vision)
        {
            _at = _at.AddMilliseconds(400);
            var state = GameUiStateService.Observe(vision, 1, _at).State;
            _runtime.Navigation.Publish(state, vision, _at);
        }

        public async Task ClickAsync(VisionSnapshot vision, string id)
        {
            Publish(vision);
            await WaitUntilAsync(() => _session.GetSnapshot() is { NavigationTarget.Id: var target,
                LastUiSnapshot.CapturedAt: var observed } && target == id && observed == _at, Timeout);
        }

        public async Task StartScriptAsync(VisionSnapshot battle, Func<bool> started)
        {
            for (var i = 0; i < 3; i++)
            {
                Publish(battle);
                await WaitUntilAsync(() => _waitingFrames.ContainsKey(_at), Timeout);
                Assert.False(started());
            }
            Publish(battle);
            await WaitUntilAsync(() => started() || _run.IsCompleted, Timeout);
            Assert.True(started(), _run.IsCompleted ? (await _run).Failure?.Message : _session.GetSnapshot().Message);
        }

        public Task<AutoTaskExecutionResult> FinishAsync() => _run.WaitAsync(Timeout);

        public async ValueTask DisposeAsync()
        {
            await _cancellation.CancelAsync();
            await _run.WaitAsync(Timeout);
            await _runtime.DisposeAsync();
            _cancellation.Dispose();
        }
    }
}
