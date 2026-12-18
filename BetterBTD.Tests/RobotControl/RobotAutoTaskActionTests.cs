using BetterBTD.Core.GameControl;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.RobotControl;
using BetterBTD.Services.Tasks.RobotControl;

namespace BetterBTD.Tests.RobotControl;

public sealed class RobotAutoTaskActionTests
{
    [Theory]
    [InlineData("robot", null)]
    [InlineData("collection", null)]
    [InlineData("odyssey", null)]
    [InlineData("custom", null)]
    [InlineData("MonkeyXp", "monkeyxp")]
    [InlineData("LoopStage", "loopstage")]
    [InlineData("race", "race")]
    [InlineData("goldballoon", "goldballoon")]
    [InlineData("blackborder", "blackborder")]
    public void ResolveTaskKey_OnlyAllowsSupportedTaskCards(string key, string? expected)
    {
        var request = new RobotActionRequest
        {
            Parameters = new Dictionary<string, object?> { ["taskKey"] = key }
        };
        Assert.Equal(expected, RobotAutoTaskAction.ResolveTaskKey(request));
    }

    [Theory]
    [InlineData(AutoTaskExecutionStatus.Completed, RobotActionExecutionStatus.Completed)]
    [InlineData(AutoTaskExecutionStatus.Cancelled, RobotActionExecutionStatus.Cancelled)]
    [InlineData(AutoTaskExecutionStatus.Failed, RobotActionExecutionStatus.Failed)]
    public void TerminalResult_PreservesOutcomeAndCount(AutoTaskExecutionStatus status, RobotActionExecutionStatus expected)
    {
        var result = RobotAutoTaskAction.ToActionResult("race", new AutoTaskExecutionResult
        {
            Status = status,
            FinalProgress = new AutoTaskProgressSnapshot { CompletedStageCount = 2 }
        });
        Assert.Equal(expected, result.Status);
        Assert.Equal(2, result.Data["completedStageCount"]);
    }

    [Fact]
    public void NestedTask_RequiresMatchingRobotOwnerAndRetainsControlDuringShutdown()
    {
        var leases = new GameControlLeaseCoordinator();
        Assert.True(leases.TryAcquire(GameControlOwnerKind.RobotTask, "robot", out var robot));
        Assert.False(leases.TryJoinRobotTask(out _));
        using var scope = GameControlLeaseContext.Push(robot.OwnerId);
        robot.MarkPoisoned();
        Assert.False(leases.TryJoinRobotTask(out _));
        robot.ConfirmInputReleased();
        Assert.True(leases.TryJoinRobotTask(out var nested));
        robot.Dispose();
        Assert.False(leases.TryAcquire(GameControlOwnerKind.AutoTask, "ui", out _));
        nested.Dispose();
        Assert.False(leases.HasActiveLease);
        Assert.True(leases.TryAcquire(GameControlOwnerKind.ScriptExecution, "robot", out var script));
        Assert.False(leases.TryJoinRobotTask(out _));
        script.Dispose();
    }
}
