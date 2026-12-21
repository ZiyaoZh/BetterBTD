using BetterBTD.Models.ScriptEditor;
using BetterBTD.Models.GameElements;
using BetterBTD.Models.ScriptExecution;
using WpfPoint = System.Windows.Point;

namespace BetterBTD.Core.ScriptExecution.Handlers;

public sealed class SetMonkeyAbilityInstructionHandler : ScriptInstructionHandlerBase
{
    internal const int DefaultOperationIntervalMilliseconds = 200;

    private readonly int _abilityCoordinatePanelRestoreTimeoutMilliseconds;
    private readonly int _abilityCoordinatePanelRestorePollIntervalMilliseconds;

    public SetMonkeyAbilityInstructionHandler()
        : this(
            ScriptInstructionHandlerSupport.AbilityCoordinatePanelRestoreTimeoutMilliseconds,
            ScriptInstructionHandlerSupport.AbilityCoordinatePanelRestorePollIntervalMilliseconds)
    {
    }

    internal SetMonkeyAbilityInstructionHandler(
        int abilityCoordinatePanelRestoreTimeoutMilliseconds,
        int abilityCoordinatePanelRestorePollIntervalMilliseconds)
    {
        _abilityCoordinatePanelRestoreTimeoutMilliseconds = Math.Max(0, abilityCoordinatePanelRestoreTimeoutMilliseconds);
        _abilityCoordinatePanelRestorePollIntervalMilliseconds = Math.Max(10, abilityCoordinatePanelRestorePollIntervalMilliseconds);
    }

    public override ScriptCommandType CommandType => ScriptCommandType.SetMonkeyAbility;

    public override async Task HandleAsync(ScriptInstructionExecutionContext context, CancellationToken cancellationToken)
    {
        var instruction = context.Step.Instruction;
        if (string.IsNullOrWhiteSpace(instruction.TargetMonkeyBindingId))
        {
            throw ScriptInstructionHandlerSupport.CreateExecutionException(
                context,
                "SetMonkeyAbilityTarget",
                "Set monkey ability instruction is missing the target monkey binding ID.",
                messageKey: "Editor.Runtime.Error.MissingAbilityTarget");
        }

        if (!context.State.TryGetMonkeyState(instruction.TargetMonkeyBindingId, out var monkeyState))
        {
            throw ScriptInstructionHandlerSupport.CreateExecutionException(
                context,
                "SetMonkeyAbilityTarget",
                $"Target monkey binding '{instruction.TargetMonkeyBindingId}' does not exist in runtime state.",
                messageKey: "Editor.Runtime.Error.TargetNotFound",
                messageArguments: [instruction.TargetMonkeyBindingId]);
        }

        await ScriptInstructionHandlerSupport.RefreshCoordinateAsync(context, monkeyState, cancellationToken).ConfigureAwait(false);
        if (monkeyState.LastKnownCoordinate is null)
        {
            throw ScriptInstructionHandlerSupport.CreateExecutionException(
                context,
                "SetMonkeyAbilityCoordinate",
                $"Target monkey '{monkeyState.ObjectId}' does not have a known runtime coordinate.",
                messageKey: "Editor.Runtime.Error.TargetCoordinateUnknown",
                messageArguments: [monkeyState.ObjectId]);
        }

        if (!Enum.TryParse<MonkeyAbilityType>(instruction.SelectedAbility, true, out var abilityType))
        {
            throw ScriptInstructionHandlerSupport.CreateExecutionException(
                context,
                "SetMonkeyAbilityType",
                $"Unsupported monkey ability '{instruction.SelectedAbility}'.",
                messageKey: "Editor.Runtime.Error.UnsupportedMonkeyAbility",
                messageArguments: [instruction.SelectedAbility]);
        }

        var targetCoordinate = monkeyState.LastKnownCoordinate.Value;
        var abilityHotkey = ScriptExecutionKeyBindingResolver.ResolveMonkeyAbilityHotkey(abilityType);
        var panelDetectionEnabled = ScriptInstructionHandlerSupport.ResolveMonkeyPanelDetectionEnabled(
            monkeyState.ObjectId,
            instruction.MonkeyPanelDetectionEnabled ?? true);
        var operationIntervalMilliseconds = ScriptInstructionHandlerSupport.ResolveOperationIntervalMilliseconds(
            context.Options,
            instruction.MonkeyPanelOperationIntervalMilliseconds,
            DefaultOperationIntervalMilliseconds);
        var shouldSelectMonkey = ScriptInstructionHandlerSupport.ShouldSelectMonkeyForPanelInteraction(context);
        var shouldCloseMonkeyPanel = ScriptInstructionHandlerSupport.ShouldCloseMonkeyPanelAfterInstruction(context);

        await ScriptInstructionHandlerSupport
            .PrepareMonkeyPanelInteractionAsync(
                context,
                targetCoordinate,
                shouldSelectMonkey,
                panelDetectionEnabled,
                operationIntervalMilliseconds,
                cancellationToken)
            .ConfigureAwait(false);

        await ScriptExecutionOperations.CheckpointAsync(
            context,
            "SetMonkeyAbilityPress",
            $"Sending monkey ability hotkey '{abilityHotkey.DisplayName}' for '{abilityType}' on '{monkeyState.ObjectId}'.",
            cancellationToken).ConfigureAwait(false);

        ScriptExecutionOperations.PressHotkey(context, abilityHotkey, cancellationToken);

        var shouldCloseAfterInstruction = shouldCloseMonkeyPanel;

        if (instruction.RequiresAbilityCoordinate)
        {
            var abilityCoordinate = new WpfPoint(instruction.AbilityCoordinateX, instruction.AbilityCoordinateY);

            await ScriptExecutionOperations.DelayAsync(
                context,
                operationIntervalMilliseconds,
                "SetMonkeyAbilityTargetingDelay",
                cancellationToken).ConfigureAwait(false);

            await ScriptExecutionOperations.CheckpointAsync(
                context,
                "SetMonkeyAbilityClick",
                $"Clicking ability coordinate {ScriptInstructionHandlerSupport.FormatPoint(abilityCoordinate)}.",
                cancellationToken).ConfigureAwait(false);

            ScriptExecutionOperations.ClickMouseAtScriptCoordinate(context, abilityCoordinate, cancellationToken, clickCount: 1);

            if (panelDetectionEnabled)
            {
                await ScriptExecutionOperations.CheckpointAsync(
                    context,
                    "SetMonkeyAbilityPanelRestoreWait",
                    "Waiting for the monkey upgrade panel to reappear after clicking the ability coordinate.",
                    cancellationToken).ConfigureAwait(false);

                var restoredSnapshot = await ScriptInstructionHandlerSupport
                    .WaitForUpgradePanelVisibleWithoutClickingAsync(
                        context,
                        _abilityCoordinatePanelRestoreTimeoutMilliseconds,
                        _abilityCoordinatePanelRestorePollIntervalMilliseconds,
                        "monkey panel restore after ability coordinate",
                        cancellationToken)
                    .ConfigureAwait(false);

                if (restoredSnapshot is not null)
                {
                    await ScriptExecutionOperations.CheckpointAsync(
                        context,
                        "SetMonkeyAbilityPanelRestored",
                        "Monkey upgrade panel reappeared after clicking the ability coordinate.",
                        cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await ScriptExecutionOperations.CheckpointAsync(
                        context,
                        "SetMonkeyAbilityPanelRestoreTimedOut",
                        $"Monkey upgrade panel did not reappear within {_abilityCoordinatePanelRestoreTimeoutMilliseconds} ms after clicking the ability coordinate.",
                        cancellationToken).ConfigureAwait(false);

                    // Panel is not visible, so skip sending Escape to avoid opening the pause menu.
                    shouldCloseAfterInstruction = false;
                }
            }
            else
            {
                await ScriptExecutionOperations.DelayAsync(
                    context,
                    operationIntervalMilliseconds,
                    "SetMonkeyAbilityClickDelay",
                    cancellationToken).ConfigureAwait(false);
            }
        }

        await ScriptExecutionOperations.CheckpointAsync(
            context,
            "SetMonkeyAbilitySucceeded",
            instruction.RequiresAbilityCoordinate
                ? $"Applied monkey ability '{abilityType}' for '{monkeyState.ObjectId}' with target coordinate."
                : $"Applied monkey ability '{abilityType}' for '{monkeyState.ObjectId}'.",
            cancellationToken).ConfigureAwait(false);

        if (shouldCloseAfterInstruction)
        {
            await ScriptInstructionHandlerSupport
                .CloseUpgradePanelAsync(context, cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
