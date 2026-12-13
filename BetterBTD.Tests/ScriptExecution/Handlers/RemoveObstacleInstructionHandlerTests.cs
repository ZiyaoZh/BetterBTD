using BetterBTD.Core.ScriptExecution;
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
            CanClick = true,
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

    [Fact]
    public async Task HandleAsync_WaitsUntilConfirmationButtonBecomesClickableAndToleratesTransientGap()
    {
        var input = new RecordingScriptInputService();
        var disabledConfirmation = new ScriptObstacleConfirmationSnapshot
        {
            ConfirmCoordinate = new WpfPoint(900, 500),
            CanClick = false,
            SourceFrameSequence = 12
        };
        var clickableConfirmation = new ScriptObstacleConfirmationSnapshot
        {
            ConfirmCoordinate = new WpfPoint(912, 508),
            CanClick = true,
            SourceFrameSequence = 15
        };
        var stage = new QueueGameStageStateService(
            [new GameStageStateSnapshot { Gold = 500 }],
            [null, disabledConfirmation, disabledConfirmation, null, clickableConfirmation, null]);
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

        var handler = new RemoveObstacleInstructionHandler(
            confirmationTimeoutMilliseconds: 500,
            confirmationPollIntervalMilliseconds: 20);
        await handler.HandleAsync(context, CancellationToken.None);

        Assert.Collection(
            input.Clicks,
            click => Assert.Equal(new WpfPoint(321, 654), click.Coordinate),
            click => Assert.Equal(new WpfPoint(912, 508), click.Coordinate));
    }

    [Fact]
    public async Task HandleAsync_ThrowsWhenConfirmationDisappearsWhileWaitingForClickable()
    {
        var input = new RecordingScriptInputService();
        var disabledConfirmation = new ScriptObstacleConfirmationSnapshot
        {
            ConfirmCoordinate = new WpfPoint(900, 500),
            CanClick = false,
            SourceFrameSequence = 12
        };
        var stage = new QueueGameStageStateService(
            [new GameStageStateSnapshot { Gold = 500 }],
            [null, disabledConfirmation]);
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

        var handler = new RemoveObstacleInstructionHandler(
            confirmationTimeoutMilliseconds: 80,
            confirmationPollIntervalMilliseconds: 20);
        var exception = await Assert.ThrowsAsync<ScriptExecutionException>(
            () => handler.HandleAsync(context, CancellationToken.None));

        Assert.Equal("Editor.Runtime.Error.ObstacleConfirmationUnavailable", exception.MessageKey);
        Assert.Single(input.Clicks);
        Assert.Equal(new WpfPoint(321, 654), input.Clicks[0].Coordinate);
    }

    [Fact]
    public async Task HandleAsync_ThrowsTimeoutWhenConfirmationNeverAppears()
    {
        var input = new RecordingScriptInputService();
        var stage = new QueueGameStageStateService(
            [new GameStageStateSnapshot { Gold = 500 }],
            []);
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

        var handler = new RemoveObstacleInstructionHandler(
            confirmationTimeoutMilliseconds: 80,
            confirmationPollIntervalMilliseconds: 20);
        var exception = await Assert.ThrowsAsync<ScriptExecutionException>(
            () => handler.HandleAsync(context, CancellationToken.None));

        Assert.Equal("WaitTimedOut", exception.Checkpoint);
        Assert.Single(input.Clicks);
        Assert.Equal(new WpfPoint(321, 654), input.Clicks[0].Coordinate);
    }

    [Fact]
    public async Task HandleAsync_ThrowsWhenDisabledConfirmationAlreadyVisibleBeforeObstacleClick()
    {
        var input = new RecordingScriptInputService();
        var disabledConfirmation = new ScriptObstacleConfirmationSnapshot
        {
            ConfirmCoordinate = new WpfPoint(900, 500),
            CanClick = false,
            SourceFrameSequence = 12
        };
        var stage = new QueueGameStageStateService(
            [new GameStageStateSnapshot { Gold = 500 }],
            [disabledConfirmation]);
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

        var exception = await Assert.ThrowsAsync<ScriptExecutionException>(
            () => new RemoveObstacleInstructionHandler().HandleAsync(context, CancellationToken.None));

        Assert.Equal("Editor.Runtime.Error.ObstacleConfirmationAlreadyVisible", exception.MessageKey);
        Assert.Empty(input.Clicks);
    }
}
