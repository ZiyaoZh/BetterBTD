using System.Text.Json;
using Btd6.AutoVision;
using BetterBTD.Core.AutoTasks.Strategies;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.GameElements;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Services.Tasks.AutoTasks;

namespace BetterBTD.Tests.AutoTasks;

public sealed class RaceAutoTaskStrategyTests
{
    private readonly RaceAutoTaskStrategy _strategy = new();
    private readonly AutoTaskRuntimeState _state = new(new AutoTaskRequest
    {
        Kind = AutoTaskKind.Race,
        StageTarget = new StageEntryTarget
        {
            Map = GameMapType.MonkeyMeadow,
            Difficulty = StageDifficulty.Easy,
            Mode = StageMode.Standard
        },
        PreferredScriptPath = "race-stage.btd6"
    });

    private static VisionControl Control(string id, string? value = null) =>
        new(id, null, new System.Drawing.Rectangle(10, 10, 40, 40), "available", true,
            JsonSerializer.SerializeToElement(value));

    private Task<AutoTaskDecision> Decide(string page, string? popup = null, params VisionControl[] controls) =>
        _strategy.DecideNextAsync(_state, GameUiStateService.Observe(
            new VisionSnapshot("recognized", page, popup, controls), 1, DateTimeOffset.UtcNow));

    private string Action()
    {
        Assert.True(_state.TryGetProperty<string>(RaceAutoTaskStateKeys.NavigationAction, out var action));
        return action;
    }

    [Fact]
    public async Task EnteringOrdinaryBattle_ExitsViaPauseAndHome()
    {
        await Decide("battle", null, Control("powers"));
        Assert.Equal("pause", Action());
        await Decide("pause", null, Control("restart"));
        Assert.Equal("home", Action());
        await Decide("home", null, Control("race"));
        Assert.Equal("race", Action());
        Assert.Equal(0, RaceAutoTaskStrategy.GetRun(_state).Stats.Attempts);
    }

    [Fact]
    public async Task EnteredFromEvent_GreyNextRoundStillStartsOnceAndWaitsForResult()
    {
        await Decide("event_race", null, Control("entryStatus", "passActive"), Control("start"));
        Assert.Equal("start", Action());
        _state.SetProperty(RaceAutoTaskStateKeys.EntryPending, true);
        Assert.Equal(AutoTaskDecisionKind.Wait, (await Decide("loading")).Kind);
        var start = await Decide("battle");
        Assert.Equal(AutoTaskDecisionKind.StartScriptExecution, start.Kind);
        Assert.Equal("race-stage.btd6", start.ScriptQuery?.PreferredFilePath);
        _state.RecordScriptExecutionResult(new ScriptExecutionResult
        {
            Status = ScriptExecutionStatus.Completed,
            ExecutedStepCount = 1,
            LastCompletedStepIndex = 0,
            FinalProgress = new ScriptExecutionProgressSnapshot()
        });
        Assert.Equal(AutoTaskDecisionKind.Wait, (await Decide("battle")).Kind);
        Assert.Equal("passActive", RaceAutoTaskStrategy.GetRun(_state).Stats.EntryStatus);
        await Decide("pause");
        Assert.Equal("resume", Action());
        await Decide("home", null, Control("race"));
        await Decide("battle");
        Assert.Equal("pause", Action());
    }

    [Theory]
    [InlineData("victory", "paid")]
    [InlineData("defeat", null)]
    [InlineData("pause", "free")]
    public async Task StartingAtRetry_DoesNotCountAnExistingAttempt(string page, string? cost)
    {
        await Decide(page, null, Control("retryRace", cost));
        Assert.Equal("retryRace", Action());
        Assert.Equal(new RaceRunStats { RetryStatus = cost }, RaceAutoTaskStrategy.GetRun(_state).Stats);
    }

    [Fact]
    public async Task DuplicateResult_DoesNotDoubleCountOrConsumeScriptFailureBudget()
    {
        await Decide("battle", null, Control("nextRound"));
        _state.RecordScriptExecutionResult(new ScriptExecutionResult
        {
            Status = ScriptExecutionStatus.Failed,
            ExecutedStepCount = 1,
            LastCompletedStepIndex = 0,
            Failure = new ScriptExecutionFailureDetails { StepIndex = 1 },
            FinalProgress = new ScriptExecutionProgressSnapshot()
        });
        for (var i = 0; i < 2; i++)
        {
            await Decide("defeat", null, Control("retryRace", "free"));
            Assert.Equal("retryRace", Action());
        }
        var run = RaceAutoTaskStrategy.GetRun(_state);
        Assert.Equal(1, run.Stats.Losses);
        Assert.Equal(0, run.ConsecutiveErrors);
    }

    [Fact]
    public async Task OnlyRaceConfirmationCanAuthorizePayment()
    {
        await Decide("defeat", "race_retry_confirm", Control("confirm"));
        Assert.Equal("confirm", Action());
        Assert.Equal(AutoTaskDecisionKind.Wait, (await Decide("defeat", "unknown", Control("confirm"))).Kind);
        Assert.False(_state.TryGetProperty<string>(RaceAutoTaskStateKeys.NavigationAction, out _));
        var failed = await Decide("defeat", "monkey_money_insufficient");
        Assert.Equal("Error.AutoTask.Race.InsufficientFunds", failed.FailureMessageKey);
    }

    [Fact]
    public async Task MissingEvent_MustPersistBeforeStopping()
    {
        var home = new VisionSnapshot("recognized", "home", null, []);
        var at = DateTimeOffset.UtcNow;
        var first = await _strategy.DecideNextAsync(_state, GameUiStateService.Observe(home, 1, at));
        Assert.Equal(AutoTaskDecisionKind.Wait, first.Kind);
        var last = await _strategy.DecideNextAsync(_state, GameUiStateService.Observe(home, 2, at.AddSeconds(3)));
        Assert.Equal("Error.AutoTask.Race.EventUnavailable", last.FailureMessageKey);
    }
}
