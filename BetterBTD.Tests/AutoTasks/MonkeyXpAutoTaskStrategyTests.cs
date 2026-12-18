using BetterBTD.Core.AutoTasks.Strategies;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.GameElements;
using BetterBTD.Models.ScriptExecution;

namespace BetterBTD.Tests.AutoTasks;

public sealed class MonkeyXpAutoTaskStrategyTests
{
    private static AutoTaskRuntimeState Start() => new(new AutoTaskRequest
    {
        Kind = AutoTaskKind.MonkeyXp,
        StageTarget = new StageEntryTarget
        {
            Map = GameMapType.MonkeyMeadow, Difficulty = StageDifficulty.Easy, Mode = StageMode.Standard
        }
    });

    [Theory]
    [InlineData(GameUiStateId.Victory)]
    [InlineData(GameUiStateId.Defeat)]
    public async Task ReturnsToWarehouseBeforeChangingTarget(GameUiStateId outcome)
    {
        var state = Start();
        var visits = new List<string?>();
        var strategy = new MonkeyXpAutoTaskStrategy((_, previous, _) =>
        {
            visits.Add(previous);
            return Task.FromResult<string?>(previous switch
            {
                null => "DartMonkey", "DartMonkey" => "MonkeySub", _ => null
            });
        }, MonkeyXpCatalog.ScriptPath);

        Task<AutoTaskDecision> See(GameUiStateId page) =>
            strategy.DecideNextAsync(state, new GameUiSnapshot { State = page });

        foreach (var map in new[] { GameMapType.MonkeyMeadow, GameMapType.SpaPits })
        {
            Assert.Equal(AutoTaskDecisionKind.Wait, (await See(GameUiStateId.MainMenu)).Kind);
            Assert.Equal(AutoTaskDecisionKind.Navigate, (await See(GameUiStateId.MainMenu)).Kind);
            var start = await See(GameUiStateId.InLevel);
            Assert.Equal(AutoTaskKind.MonkeyXp, start.ScriptQuery?.Kind);
            Assert.Equal(map, start.ScriptQuery?.StageTarget?.Map);
            state.RecordScriptExecutionResult(new ScriptExecutionResult
            {
                Status = ScriptExecutionStatus.Completed,
                ExecutedStepCount = 1, LastCompletedStepIndex = 0, FinalProgress = new()
            });
            Assert.Equal(AutoTaskDecisionKind.Navigate, (await See(outcome)).Kind);
        }
        Assert.Equal(AutoTaskDecisionKind.Complete, (await See(GameUiStateId.MainMenu)).Kind);
        Assert.Equal(new string?[] { null, "DartMonkey", "MonkeySub" }, visits);
    }

    [Fact]
    public async Task RejectsWrongMapBeforeNavigating()
    {
        var strategy = new MonkeyXpAutoTaskStrategy((_, _, _) => Task.FromResult<string?>("MonkeySub"),
            _ => MonkeyXpCatalog.ScriptPath("DartMonkey"));
        var decision = await strategy.DecideNextAsync(Start(), new GameUiSnapshot { State = GameUiStateId.MainMenu });
        Assert.Equal(AutoTaskDecisionKind.Fail, decision.Kind);
    }
}
