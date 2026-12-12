using BetterBTD.Core.ScriptExecution.Handlers;
using BetterBTD.Core.ScriptExecution.Runtime;
using BetterBTD.Models.ScriptEditor;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Services.Tasks.ScriptExecution;
using BetterBTD.Tests.TestDoubles;
using WpfPoint = System.Windows.Point;

namespace BetterBTD.Tests.ScriptExecution.Handlers;

public sealed class RemoveObstacleInstructionHandlerTests
{
    [Fact]
    public async Task HandleAsync_WaitsForGoldAndClicksObstacleThenDynamicConfirmation()
    {
        var input = new RecordingScriptInputService();
        var confirmation = new ScriptObstacleConfirmationSnapshot
        {
            ConfirmCoordinate = new WpfPoint(900, 500),
            SourceFrameSequence = 12
        };
        var stage = new QueueGameStageStateService(
            [new GameStageStateSnapshot { Gold = 500 }],
            [null, confirmation, null]);
        var runtime = new ScriptExecutionRuntimeServices
        {
            Capture = new NullScriptCaptureService(),
            Input = input,
            GameStageState = new ScriptObservationService(stage, TimeProvider.System)
        };
        var context = TestScriptExecutionContextFactory.Create(
            new ScriptInstructionDocument
            {
                CommandType = ScriptCommandType.RemoveObstacle.ToString(),
                PositionX = 321,
                PositionY = 654,
                ObstaclePrice = 450
            },
            runtime);

        await new RemoveObstacleInstructionHandler().HandleAsync(context, CancellationToken.None);

        Assert.Collection(
            input.Clicks,
            click => Assert.Equal(new WpfPoint(321, 654), click.Coordinate),
            click => Assert.Equal(new WpfPoint(900, 500), click.Coordinate));
    }
}
