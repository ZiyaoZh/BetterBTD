using BetterBTD.Models.ScriptEditor;
using BetterBTD.Models.ScriptExecution;
using WpfPoint = System.Windows.Point;

namespace BetterBTD.Core.ScriptExecution.Handlers;

public sealed class RemoveObstacleInstructionHandler : ScriptInstructionHandlerBase
{
    private const int GoldPollIntervalMilliseconds = 100;
    private const int ConfirmationTimeoutMilliseconds = 5000;
    private const int ConfirmationPollIntervalMilliseconds = 100;
    private const int IndefiniteGoldTimeoutMilliseconds = int.MaxValue;

    public override ScriptCommandType CommandType => ScriptCommandType.RemoveObstacle;

    public override async Task HandleAsync(
        ScriptInstructionExecutionContext context,
        CancellationToken cancellationToken)
    {
        var instruction = context.Step.Instruction;
        var price = Math.Max(0, instruction.ObstaclePrice);
        var coordinate = new WpfPoint(instruction.PositionX, instruction.PositionY);

        var existingConfirmation = await context.RuntimeServices.GameStageState
            .GetObstacleConfirmationAsync(cancellationToken)
            .ConfigureAwait(false);
        if (existingConfirmation is not null)
        {
            throw ScriptInstructionHandlerSupport.CreateExecutionException(
                context,
                "RemoveObstaclePrepare",
                "An obstacle confirmation dialog is already visible before the obstacle click.",
                messageKey: "Editor.Runtime.Error.ObstacleConfirmationAlreadyVisible");
        }

        await ScriptExecutionOperations.WaitUntilAsync(
            context,
            new ScriptWaitOptions
            {
                TimeoutMilliseconds = IndefiniteGoldTimeoutMilliseconds,
                PollIntervalMilliseconds = GoldPollIntervalMilliseconds,
                Description = $"gold >= {price}"
            },
            async token =>
            {
                var gold = await context.RuntimeServices.GameStageState
                    .GetGoldAsync(token)
                    .ConfigureAwait(false);
                return gold.HasValue && gold.Value >= price;
            },
            cancellationToken).ConfigureAwait(false);

        await ScriptExecutionOperations.CheckpointAsync(
            context,
            "RemoveObstacleClick",
            $"Clicking obstacle at {ScriptInstructionHandlerSupport.FormatPoint(coordinate)}.",
            cancellationToken).ConfigureAwait(false);
        ScriptExecutionOperations.ClickMouseAtScriptCoordinate(context, coordinate, cancellationToken);

        var confirmation = await WaitForConfirmationAsync(context, cancellationToken).ConfigureAwait(false);
        await ScriptExecutionOperations.CheckpointAsync(
            context,
            "RemoveObstacleConfirm",
            $"Confirming obstacle removal at {ScriptInstructionHandlerSupport.FormatPoint(confirmation.ConfirmCoordinate)}.",
            cancellationToken).ConfigureAwait(false);
        ScriptExecutionOperations.ClickMouseAtScriptCoordinate(
            context,
            confirmation.ConfirmCoordinate,
            cancellationToken);

        await ScriptExecutionOperations.DelayAsync(
            context,
            ConfirmationPollIntervalMilliseconds,
            "RemoveObstacleConfirmSettle",
            cancellationToken).ConfigureAwait(false);
        await ScriptExecutionOperations.WaitUntilAsync(
            context,
            new ScriptWaitOptions
            {
                TimeoutMilliseconds = ConfirmationTimeoutMilliseconds,
                PollIntervalMilliseconds = ConfirmationPollIntervalMilliseconds,
                Description = "obstacle confirmation dialog dismissed"
            },
            async token => !await context.RuntimeServices.GameStageState
                .IsObstacleConfirmationVisibleAsync(token)
                .ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task<ScriptObstacleConfirmationSnapshot> WaitForConfirmationAsync(
        ScriptInstructionExecutionContext context,
        CancellationToken cancellationToken)
    {
        ScriptObstacleConfirmationSnapshot? confirmation = null;
        await ScriptExecutionOperations.WaitUntilAsync(
            context,
            new ScriptWaitOptions
            {
                TimeoutMilliseconds = ConfirmationTimeoutMilliseconds,
                PollIntervalMilliseconds = ConfirmationPollIntervalMilliseconds,
                Description = "obstacle confirmation dialog"
            },
            async token =>
            {
                confirmation = await context.RuntimeServices.GameStageState
                    .GetObstacleConfirmationAsync(token)
                    .ConfigureAwait(false);
                return confirmation?.CanClick == true;
            },
            cancellationToken).ConfigureAwait(false);

        return confirmation ?? throw ScriptInstructionHandlerSupport.CreateExecutionException(
            context,
            "RemoveObstacleConfirm",
            "Obstacle confirmation dialog could not be recognized.",
            messageKey: "Editor.Runtime.Error.ObstacleConfirmationUnavailable");
    }
}
