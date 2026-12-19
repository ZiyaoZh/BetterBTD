using System.IO;
using System.Text.Json;
using BetterBTD.Core.RobotControl;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.RobotControl;
using BetterBTD.Models.ScriptEditor;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Services.MyScripts;

namespace BetterBTD.Tests.RobotControl;

public sealed class RobotScriptActionTests
{
    [Fact]
    public void OnlyManagedIdsCanStartOnAnUnobstructedBattle()
    {
        using var root = new TemporaryLibrary();
        var source = Path.Combine(root.Path, "test.btd");
        ScriptDocumentService.Instance.Save(source, new ScriptDocument());
        var script = root.Library.ImportScript(source);

        var item = Assert.Single(RobotScriptAction.GetScripts(root.Library));
        Assert.Equal(script.ScriptId, item.ScriptId);
        Assert.DoesNotContain(root.Path, JsonSerializer.Serialize(item));
        var battle = new GameUiSnapshot { State = GameUiStateId.InLevel };
        var popup = new GameUiSnapshot
        {
            State = GameUiStateId.InLevel,
            Vision = new("recognized", "battle", "freeplay_intro", [])
        };
        RobotActionPrecheckResult Resolve(GameUiSnapshot snapshot, object id) =>
            RobotScriptAction.Resolve(snapshot, new RobotActionRequest
            {
                Parameters = new Dictionary<string, object?> { ["scriptId"] = id }
            }, root.Library, out _, out _);

        Assert.True(Resolve(battle, JsonSerializer.SerializeToElement(item.ScriptId)).CanExecute);
        Assert.Equal(RobotActionErrorCodes.InvalidGameState, Resolve(new(), item.ScriptId).Code);
        Assert.Equal(RobotActionErrorCodes.InvalidGameState, Resolve(popup, item.ScriptId).Code);
        Assert.Equal(RobotActionErrorCodes.InvalidParameter, Resolve(battle, source).Code);
        Assert.Equal(RobotActionErrorCodes.InvalidParameter, Resolve(battle, "../test").Code);
        Assert.Equal(RobotActionErrorCodes.InvalidParameter, Resolve(battle, "unknown").Code);
        File.Delete(script.StoredFilePath);
        Assert.Equal(RobotActionErrorCodes.InvalidParameter, Resolve(battle, item.ScriptId).Code);
        Assert.Empty(RobotScriptAction.GetScripts(root.Library));
    }

    [Theory]
    [InlineData(ScriptExecutionStatus.Completed, RobotActionExecutionStatus.Completed)]
    [InlineData(ScriptExecutionStatus.Cancelled, RobotActionExecutionStatus.Cancelled)]
    [InlineData(ScriptExecutionStatus.Failed, RobotActionExecutionStatus.Failed)]
    public void PreservesScriptResultAndStepCounts(ScriptExecutionStatus status, RobotActionExecutionStatus expected)
    {
        var result = RobotScriptAction.ToActionResult("test", new ScriptExecutionResult
        {
            Status = status,
            ExecutedStepCount = 3,
            LastCompletedStepIndex = 2
        });
        Assert.Equal(expected, result.Status);
        Assert.Equal(3, result.Data["executedStepCount"]);
        Assert.Equal("test", result.Data["scriptId"]);
    }

    internal sealed class TemporaryLibrary : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory().FullName;
        public ManagedScriptLibraryService Library { get; }

        public TemporaryLibrary()
        {
            Library = new ManagedScriptLibraryService(System.IO.Path.Combine(Path, "managed"),
                ScriptDocumentService.Instance, ManagedScriptSlotCatalogService.Instance);
        }

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
