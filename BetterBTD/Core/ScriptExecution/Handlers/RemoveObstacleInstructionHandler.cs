using BetterBTD.Models.ScriptEditor;
using BetterBTD.Models.ScriptExecution;
using WpfPoint = System.Windows.Point;

namespace BetterBTD.Core.ScriptExecution.Handlers;

public sealed class RemoveObstacleInstructionHandler : ScriptInstructionHandlerBase
{
    private const int GoldPollIntervalMilliseconds = 100;
    private const int DefaultConfirmationTimeoutMilliseconds = 5000;
    private const int DefaultConfirmationPollIntervalMilliseconds = 100;
    private const int IndefiniteGoldTimeoutMilliseconds = int.MaxValue;

    private readonly int _confirmationTimeoutMilliseconds;
    private readonly int _confirmationPollIntervalMilliseconds;
    private readonly TimeProvider _timeProvider;

    public RemoveObstacleInstructionHandler()
        : this(DefaultConfirmationTimeoutMilliseconds, DefaultConfirmationPollIntervalMilliseconds, TimeProvider.System)
    {
    }

    internal RemoveObstacleInstructionHandler(
        int confirmationTimeoutMilliseconds,
        int confirmationPollIntervalMilliseconds,
        TimeProvider? timeProvider = null)
    {
        _confirmationTimeoutMilliseconds = Math.Max(0, confirmationTimeoutMilliseconds);
        _confirmationPollIntervalMilliseconds = Math.Max(10, confirmationPollIntervalMilliseconds);
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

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
        confirmation = await WaitForClickableConfirmationAsync(context, confirmation, cancellationToken)
            .ConfigureAwait(false);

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
            _confirmationPollIntervalMilliseconds,
            "RemoveObstacleConfirmSettle",
            cancellationToken).ConfigureAwait(false);
        await ScriptExecutionOperations.WaitUntilAsync(
            context,
            new ScriptWaitOptions
            {
                TimeoutMilliseconds = _confirmationTimeoutMilliseconds,
                PollIntervalMilliseconds = _confirmationPollIntervalMilliseconds,
                Description = "obstacle confirmation dialog dismissed"
            },
            async token => await context.RuntimeServices.GameStageState
                .GetObstacleConfirmationAsync(token)
                .ConfigureAwait(false) is null,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<ScriptObstacleConfirmationSnapshot> WaitForConfirmationAsync(
        ScriptInstructionExecutionContext context,
        CancellationToken cancellationToken)
    {
        ScriptObstacleConfirmationSnapshot? confirmation = null;
        await ScriptExecutionOperations.WaitUntilAsync(
            context,
            new ScriptWaitOptions
            {
                TimeoutMilliseconds = _confirmationTimeoutMilliseconds,
                PollIntervalMilliseconds = _confirmationPollIntervalMilliseconds,
                Description = "obstacle confirmation dialog"
            },
            async token =>
            {
                confirmation = await context.RuntimeServices.GameStageState
                    .GetObstacleConfirmationAsync(token)
                    .ConfigureAwait(false);
                return confirmation is not null;
            },
            cancellationToken).ConfigureAwait(false);

        return confirmation ?? throw ScriptInstructionHandlerSupport.CreateExecutionException(
            context,
            "RemoveObstacleConfirm",
            "Obstacle confirmation dialog could not be recognized.",
            messageKey: "Editor.Runtime.Error.ObstacleConfirmationUnavailable");
    }

    private async Task<ScriptObstacleConfirmationSnapshot> WaitForClickableConfirmationAsync(
        ScriptInstructionExecutionContext context,
        ScriptObstacleConfirmationSnapshot initialConfirmation,
        CancellationToken cancellationToken)
    {
        if (initialConfirmation.CanClick)
        {
            return initialConfirmation;
        }

        ScriptObstacleConfirmationSnapshot? clickableConfirmation = null;
        DateTimeOffset? missingSince = null;

        await ScriptExecutionOperations.WaitUntilAsync(
            context,
            new ScriptWaitOptions
            {
                TimeoutMilliseconds = IndefiniteGoldTimeoutMilliseconds,
                PollIntervalMilliseconds = _confirmationPollIntervalMilliseconds,
                Description = "obstacle confirmation button clickable"
            },
            async token =>
            {
                var current = await context.RuntimeServices.GameStageState
                    .GetObstacleConfirmationAsync(token)
                    .ConfigureAwait(false);
                if (current is null)
                {
                    var now = _timeProvider.GetUtcNow();
                    missingSince ??= now;
                    if ((now - missingSince.Value).TotalMilliseconds >= _confirmationTimeoutMilliseconds)
                    {
                        throw ScriptInstructionHandlerSupport.CreateExecutionException(
                            context,
                            "RemoveObstacleConfirm",
                            $"Obstacle confirmation dialog disappeared for {_confirmationTimeoutMilliseconds} ms while waiting for the confirm button to become clickable.",
                            messageKey: "Editor.Runtime.Error.ObstacleConfirmationUnavailable");
                    }

                    return false;
                }

                missingSince = null;
                if (!current.CanClick)
                {
                    return false;
                }

                clickableConfirmation = current;
                return true;
            },
            cancellationToken).ConfigureAwait(false);

        return clickableConfirmation ?? throw ScriptInstructionHandlerSupport.CreateExecutionException(
            context,
            "RemoveObstacleConfirm",
            "Obstacle confirmation dialog could not be recognized.",
            messageKey: "Editor.Runtime.Error.ObstacleConfirmationUnavailable");
    }
}
