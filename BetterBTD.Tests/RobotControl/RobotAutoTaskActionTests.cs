using System.IO;
using System.Text.Json;
using BetterBTD.Core.GameControl;
using BetterBTD.Core.RobotControl;
using BetterBTD.Models;
using BetterBTD.Services.Settings;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.RobotControl;
using BetterBTD.Services.Tasks.RobotControl;

namespace BetterBTD.Tests.RobotControl;

public sealed class RobotAutoTaskActionTests
{
    [Fact]
    public void Config_OverlayIsDetachedAndOnlyExplicitDefaultsSurviveRestart()
    {
        using var root = new RobotScriptActionTests.TemporaryLibrary();
        var path = Path.Combine(root.Path, "config.json");
        var service = new ConfigurationService(path);
        var source = new AutoTaskConfig { Key = "loopstage", ScriptId = "old" };
        var updated = RobotTaskConfiguration.Merge(source, JsonSerializer.SerializeToElement(new
        {
            scriptId = "new", runMode = "FreeplayUntilRound", exitAfterRound = 150, maxRuns = 2
        }));
        Assert.Equal("old", source.ScriptId);
        Assert.Empty(service.Current.RobotTaskDefaults);
        service.SaveRobotTaskDefaults(source.Key, JsonSerializer.SerializeToElement(RobotTaskConfiguration.Options(updated)));
        var stored = new ConfigurationService(path).Current.RobotTaskDefaults[source.Key];
        Assert.False(stored.TryGetProperty("maxRuns", out _));
        var restored = RobotTaskConfiguration.Merge(source, stored, saving: true);
        Assert.Equal("new", restored.ScriptId);
        Assert.Equal(150, restored.ExitAfterRound);
        Assert.Equal("FreeplayUntilRound", restored.SelectedLoopStageModeOption?.Code);
        Assert.Equal(source.OperationIntervalMs, restored.OperationIntervalMs);
    }

    [Theory]
    [InlineData("loopstage", """{"maxRuns":-1}""")]
    [InlineData("loopstage", """{"maxRuns":1,"maxRuns":2}""")]
    [InlineData("loopstage", """{"operationIntervalMs":19}""")]
    [InlineData("loopstage", """{"runMode":"1"}""")]
    [InlineData("loopstage", """{"scriptPath":"x"}""")]
    [InlineData("race", """{"targetWins":"1"}""")]
    [InlineData("blackborder", """{"category":"Expert","map":"MonkeyMeadow"}""")]
    [InlineData("monkeyxp", """{"scriptId":"wrong"}""")]
    [InlineData("goldballoon", """{"bindings":[]}""")]
    public void Merge_RejectsWrongFieldTypeRangeAndScope(string key, string json)
    {
        using var document = JsonDocument.Parse(json);
        Assert.Throws<JsonException>(() => RobotTaskConfiguration.Merge(new AutoTaskConfig { Key = key }, document.RootElement));
    }

    [Fact]
    public void Merge_NormalizesBlackBorderAndRaceOptions()
    {
        var black = RobotTaskConfiguration.Merge(new AutoTaskConfig { Key = "blackborder" },
            JsonSerializer.SerializeToElement(new { category = "beginner", map = "monkeymeadow" }));
        Assert.Equal("MonkeyMeadow", black.SelectedMapOption?.Code);
        Assert.Equal("__all__", RobotTaskConfiguration.Merge(black,
            JsonSerializer.SerializeToElement(new { category = "Expert" })).SelectedMapOption?.Code);
        var race = RobotTaskConfiguration.Merge(new AutoTaskConfig { Key = "race" },
            JsonSerializer.SerializeToElement(new { targetWins = 5, allowPaidRetry = true }));
        Assert.Equal(5, race.RaceTargetWins);
        Assert.False(RobotTaskConfiguration.Options(race).ContainsKey("allowPaidRetry"));
    }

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
