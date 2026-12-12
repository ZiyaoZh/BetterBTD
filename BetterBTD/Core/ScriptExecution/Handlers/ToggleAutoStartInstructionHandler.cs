using BetterBTD.Core.Config;
using BetterBTD.Models.ScriptEditor;
using BetterBTD.Models.ScriptExecution;

namespace BetterBTD.Core.ScriptExecution.Handlers;

public sealed class ToggleAutoStartInstructionHandler : ScriptInstructionHandlerBase
{
    private const int PollIntervalMilliseconds = 100;
    private const int OpenPauseAttemptTimeoutMilliseconds = 2000;
    private const int ToggleConfirmTimeoutMilliseconds = 1500;
    private const int ClosePauseAttemptTimeoutMilliseconds = 1500;
    private const int MaxAttempts = 3;

    public override ScriptCommandType CommandType => ScriptCommandType.ToggleAutoStart;

    public override async Task HandleAsync(
        ScriptInstructionExecutionContext context,
        CancellationToken cancellationToken)
    {
        var desiredEnabled = ResolveDesiredState(context);
        var pauseSnapshot = await EnsurePauseMenuOpenAsync(context, cancellationToken).ConfigureAwait(false);

        if (pauseSnapshot.AutoStartEnabled != desiredEnabled)
        {
            pauseSnapshot = await SwitchAutoStartAsync(context, pauseSnapshot, desiredEnabled, cancellationToken)
                .ConfigureAwait(false);
        }

        await ClosePauseMenuAsync(context, pauseSnapshot, cancellationToken).ConfigureAwait(false);
    }

    private static bool ResolveDesiredState(ScriptInstructionExecutionContext context)
    {
        var raw = context.Step.Instruction.AutoStartState;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return true;
        }

        if (Enum.TryParse<AutoStartStateType>(raw, ignoreCase: true, out var parsed))
        {
            return parsed == AutoStartStateType.Enabled;
        }

        throw ScriptInstructionHandlerSupport.CreateExecutionException(
            context,
            "ToggleAutoStartValidate",
            $"Unsupported Auto Start target state '{raw}'.",
            messageKey: "Editor.Runtime.Error.UnsupportedAutoStartState",
            messageArguments: [raw]);
    }

    private static async Task<ScriptPauseAutoStartSnapshot> EnsurePauseMenuOpenAsync(
        ScriptInstructionExecutionContext context,
        CancellationToken cancellationToken)
    {
        var existing = await context.RuntimeServices.GameStageState
            .GetPauseAutoStartAsync(cancellationToken)
            .ConfigureAwait(false);
        if (existing is { AutoStartEnabled: not null, AutoStartCoordinate: not null })
        {
            return existing;
        }

        return await ScriptExecutionOperations.RetryAsync(
            context,
            new ScriptRetryOptions
            {
                MaxAttempts = MaxAttempts,
                DelayBetweenAttemptsMilliseconds = PollIntervalMilliseconds,
                Description = "open pause menu and read Auto Start switch"
            },
            async (attempt, token) =>
            {
                var current = await context.RuntimeServices.GameStageState
                    .GetPauseAutoStartAsync(token)
                    .ConfigureAwait(false);
                if (current is { AutoStartEnabled: not null, AutoStartCoordinate: not null })
                {
                    return current;
                }

                if (current is null)
                {
                    await ScriptExecutionOperations.CheckpointAsync(
                        context,
                        "ToggleAutoStartOpenPause",
                        $"Pressing Escape to open pause menu (attempt {attempt}).",
                        token).ConfigureAwait(false);
                    ScriptExecutionOperations.PressKey(context, KeyId.Escape, token);
                }

                ScriptPauseAutoStartSnapshot? detected = null;
                try
                {
                    await ScriptExecutionOperations.WaitUntilAsync(
                        context,
                        new ScriptWaitOptions
                        {
                            TimeoutMilliseconds = OpenPauseAttemptTimeoutMilliseconds,
                            PollIntervalMilliseconds = PollIntervalMilliseconds,
                            Description = "pause menu Auto Start switch"
                        },
                        async pollToken =>
                        {
                            var snapshot = await context.RuntimeServices.GameStageState
                                .GetPauseAutoStartAsync(pollToken)
                                .ConfigureAwait(false);
                            if (snapshot is { AutoStartEnabled: not null, AutoStartCoordinate: not null })
                            {
                                detected = snapshot;
                                return true;
                            }

                            return false;
                        },
                        token).ConfigureAwait(false);
                }
                catch (ScriptExecutionException) when (attempt < MaxAttempts)
                {
                    throw;
                }

                return detected ?? throw ScriptInstructionHandlerSupport.CreateExecutionException(
                    context,
                    "ToggleAutoStartReadState",
                    "Failed to recognize the Auto Start switch on the pause page.",
                    attempt: attempt,
                    messageKey: "Editor.Runtime.Error.PauseAutoStartUnavailable");
            },
            isSuccess: null,
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task<ScriptPauseAutoStartSnapshot> SwitchAutoStartAsync(
        ScriptInstructionExecutionContext context,
        ScriptPauseAutoStartSnapshot initialSnapshot,
        bool desiredEnabled,
        CancellationToken cancellationToken)
    {
        var latestSnapshot = initialSnapshot;
        return await ScriptExecutionOperations.RetryAsync(
            context,
            new ScriptRetryOptions
            {
                MaxAttempts = MaxAttempts,
                DelayBetweenAttemptsMilliseconds = PollIntervalMilliseconds,
                Description = $"set Auto Start to {(desiredEnabled ? "Enabled" : "Disabled")}"
            },
            async (attempt, token) =>
            {
                var current = await context.RuntimeServices.GameStageState
                    .GetPauseAutoStartAsync(token)
                    .ConfigureAwait(false) ?? latestSnapshot;
                latestSnapshot = current;

                if (current.AutoStartEnabled == desiredEnabled)
                {
                    return current;
                }

                if (current.AutoStartCoordinate is not { } coordinate)
                {
                    throw ScriptInstructionHandlerSupport.CreateExecutionException(
                        context,
                        "ToggleAutoStartClick",
                        "Failed to recognize the Auto Start switch on the pause page.",
                        attempt: attempt,
                        messageKey: "Editor.Runtime.Error.PauseAutoStartUnavailable");
                }

                await ScriptExecutionOperations.CheckpointAsync(
                    context,
                    "ToggleAutoStartClick",
                    $"Clicking Auto Start switch at {ScriptInstructionHandlerSupport.FormatPoint(coordinate)} (attempt {attempt}).",
                    token).ConfigureAwait(false);
                ScriptExecutionOperations.ClickMouseAtScriptCoordinate(context, coordinate, token);

                await ScriptExecutionOperations.DelayAsync(
                    context,
                    PollIntervalMilliseconds,
                    "ToggleAutoStartSettle",
                    token).ConfigureAwait(false);

                ScriptPauseAutoStartSnapshot? confirmed = null;
                try
                {
                    await ScriptExecutionOperations.WaitUntilAsync(
                        context,
                        new ScriptWaitOptions
                        {
                            TimeoutMilliseconds = ToggleConfirmTimeoutMilliseconds,
                            PollIntervalMilliseconds = PollIntervalMilliseconds,
                            Description = $"Auto Start state {(desiredEnabled ? "Enabled" : "Disabled")}"
                        },
                        async pollToken =>
                        {
                            var snapshot = await context.RuntimeServices.GameStageState
                                .GetPauseAutoStartAsync(pollToken)
                                .ConfigureAwait(false);
                            if (snapshot is not null)
                            {
                                latestSnapshot = snapshot;
                            }

                            if (snapshot?.AutoStartEnabled == desiredEnabled)
                            {
                                confirmed = snapshot;
                                return true;
                            }

                            return false;
                        },
                        token).ConfigureAwait(false);
                }
                catch (ScriptExecutionException) when (attempt < MaxAttempts)
                {
                    throw;
                }

                return confirmed ?? throw ScriptInstructionHandlerSupport.CreateExecutionException(
                    context,
                    "ToggleAutoStartConfirm",
                    "Failed to confirm the target Auto Start state after clicking the switch.",
                    attempt: attempt,
                    messageKey: "Editor.Runtime.Error.AutoStartToggleFailed");
            },
            isSuccess: null,
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task ClosePauseMenuAsync(
        ScriptInstructionExecutionContext context,
        ScriptPauseAutoStartSnapshot latestPauseSnapshot,
        CancellationToken cancellationToken)
    {
        var pauseSnapshot = latestPauseSnapshot;
        await ScriptExecutionOperations.RetryAsync(
            context,
            new ScriptRetryOptions
            {
                MaxAttempts = MaxAttempts,
                DelayBetweenAttemptsMilliseconds = PollIntervalMilliseconds,
                Description = "close pause menu and return to battle"
            },
            async (attempt, token) =>
            {
                var currentPause = await context.RuntimeServices.GameStageState
                    .GetPauseAutoStartAsync(token)
                    .ConfigureAwait(false);
                if (currentPause is not null)
                {
                    pauseSnapshot = currentPause;
                }
                else if (await context.RuntimeServices.GameStageState.GetIsInLevelAsync(token).ConfigureAwait(false) == true)
                {
                    return true;
                }

                await ScriptExecutionOperations.CheckpointAsync(
                    context,
                    "ToggleAutoStartClosePause",
                    attempt == 1 || pauseSnapshot.ResumeCoordinate is null
                        ? $"Pressing Escape to close pause menu (attempt {attempt})."
                        : $"Clicking Resume at {ScriptInstructionHandlerSupport.FormatPoint(pauseSnapshot.ResumeCoordinate.Value)} (attempt {attempt}).",
                    token).ConfigureAwait(false);

                if (attempt == 1 || pauseSnapshot.ResumeCoordinate is null)
                {
                    ScriptExecutionOperations.PressKey(context, KeyId.Escape, token);
                }
                else
                {
                    ScriptExecutionOperations.ClickMouseAtScriptCoordinate(context, pauseSnapshot.ResumeCoordinate.Value, token);
                }

                await ScriptExecutionOperations.WaitUntilAsync(
                    context,
                    new ScriptWaitOptions
                    {
                        TimeoutMilliseconds = ClosePauseAttemptTimeoutMilliseconds,
                        PollIntervalMilliseconds = PollIntervalMilliseconds,
                        Description = "battle page restored after closing pause menu"
                    },
                    async pollToken =>
                        await context.RuntimeServices.GameStageState.GetIsInLevelAsync(pollToken).ConfigureAwait(false) == true,
                    token).ConfigureAwait(false);

                return true;
            },
            isSuccess: null,
            cancellationToken).ConfigureAwait(false);
    }
}
