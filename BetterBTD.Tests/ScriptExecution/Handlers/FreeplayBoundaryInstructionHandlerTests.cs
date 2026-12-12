using BetterBTD.Core.ScriptExecution;
using BetterBTD.Core.ScriptExecution.Handlers;
using BetterBTD.Core.ScriptExecution.Runtime;
using BetterBTD.Models.ScriptEditor;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Tests.TestDoubles;
using WpfPoint = System.Windows.Point;

namespace BetterBTD.Tests.ScriptExecution.Handlers;

public sealed class FreeplayBoundaryInstructionHandlerTests
{
    [Fact]
    public async Task HandleAsync_WaitsForSettlementClicksNextFreeplayAndDismissesIntro()
    {
        var input = new RecordingScriptInputService();
        var gameStageState = new QueueGameStageStateService(
            [new GameStageStateSnapshot { IsInLevel = true }],
            [],
            [],
            [
                new ScriptFreeplayUiSnapshot { Stage = ScriptFreeplayUiStage.InLevel },
                new ScriptFreeplayUiSnapshot { Stage = ScriptFreeplayUiStage.VictoryStats, ActionCoordinate = new WpfPoint(960, 910) },
                new ScriptFreeplayUiSnapshot { Stage = ScriptFreeplayUiStage.VictoryRewards, ActionCoordinate = new WpfPoint(1220, 845) },
                new ScriptFreeplayUiSnapshot { Stage = ScriptFreeplayUiStage.FreeplayIntro, ActionCoordinate = new WpfPoint(960, 760) },
                new ScriptFreeplayUiSnapshot { Stage = ScriptFreeplayUiStage.InLevel }
            ]);
        var context = CreateContext(input, gameStageState);

        var handler = new FreeplayBoundaryInstructionHandler();
        await handler.HandleAsync(context, CancellationToken.None);

        Assert.Equal(3, input.Clicks.Count);
        Assert.Equal(new WpfPoint(960, 910), input.Clicks[0].Coordinate);
        Assert.Equal(new WpfPoint(1220, 845), input.Clicks[1].Coordinate);
        Assert.Equal(new WpfPoint(960, 760), input.Clicks[2].Coordinate);
    }

    private static ScriptInstructionExecutionContext CreateContext(
        RecordingScriptInputService input,
        IGameStageStateService gameStageState)
    {
        var instruction = new ScriptInstructionDocument
        {
            CommandType = ScriptCommandType.FreeplayBoundary.ToString()
        };

        return new ScriptInstructionExecutionContext
        {
            TaskFlow = new ScriptTaskFlow
            {
                SourceFilePath = "freeplay-boundary.json",
                Document = new ScriptDocument { Instructions = [instruction] },
                Steps =
                [
                    new ScriptTaskFlowStep
                    {
                        Index = 0,
                        CommandType = ScriptCommandType.FreeplayBoundary,
                        Instruction = instruction
                    }
                ],
                MonkeyObjectsByBindingId = new Dictionary<string, ScriptMonkeyObjectDocument>()
            },
            Step = new ScriptTaskFlowStep
            {
                Index = 0,
                CommandType = ScriptCommandType.FreeplayBoundary,
                Instruction = instruction
            },
            State = new ScriptExecutionState(),
            Options = new ScriptExecutionOptions
            {
                RequireCaptureService = false,
                RequireTargetWindow = false
            },
            RuntimeServices = new ScriptExecutionRuntimeServices
            {
                Capture = new NullScriptCaptureService(),
                Input = input,
                GameStageState = gameStageState
            },
            ExecutionSession = new ScriptExecutionSession("freeplay-boundary.json", enableFileLogging: false)
        };
    }
}
