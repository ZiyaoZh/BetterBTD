using BetterBTD.Models.ScriptEditor;
using BetterBTD.Models.ScriptExecution;

namespace BetterBTD.Core.ScriptExecution.Handlers;

public sealed class FreeplayBoundaryInstructionHandler : ScriptInstructionHandlerBase
{
    private const int PollIntervalMilliseconds = 100;
    private const int IndefiniteWaitTimeoutMilliseconds = int.MaxValue;
    private const int TransitionTimeoutMilliseconds = 15000;
    private const int ClickRetryCooldownMilliseconds = 800;
    private const int PostFreeplayInLevelSettleMilliseconds = 1200;

    public override ScriptCommandType CommandType => ScriptCommandType.FreeplayBoundary;

    public override async Task HandleAsync(
        ScriptInstructionExecutionContext context,
        CancellationToken cancellationToken)
    {
        var entrySnapshot = await WaitForSettlementOrVictoryAsync(context, cancellationToken).ConfigureAwait(false);
        await CompleteFreeplayTransitionAsync(context, entrySnapshot, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<ScriptFreeplayUiSnapshot> WaitForSettlementOrVictoryAsync(
        ScriptInstructionExecutionContext context,
        CancellationToken cancellationToken)
    {
        ScriptFreeplayUiSnapshot? detected = null;
        await ScriptExecutionOperations.WaitUntilAsync(
            context,
            new ScriptWaitOptions
            {
                TimeoutMilliseconds = IndefiniteWaitTimeoutMilliseconds,
                PollIntervalMilliseconds = PollIntervalMilliseconds,
                Description = "victory settlement or victory screen"
            },
            async token =>
            {
                var snapshot = await context.RuntimeServices.GameStageState
                    .GetFreeplayUiAsync(token)
                    .ConfigureAwait(false);
                if (snapshot is { ActionCoordinate: not null } &&
                    snapshot.Stage is ScriptFreeplayUiStage.VictoryStats
                        or ScriptFreeplayUiStage.VictoryRewards
                        or ScriptFreeplayUiStage.FreeplayIntro)
                {
                    detected = snapshot;
                    return true;
                }

                return false;
            },
            cancellationToken).ConfigureAwait(false);

        return detected ?? throw ScriptInstructionHandlerSupport.CreateExecutionException(
            context,
            "FreeplayBoundaryWaitSettlement",
            "Failed to recognize the victory settlement screen.",
            messageKey: "Editor.Runtime.Error.FreeplayTransitionFailed");
    }

    private static async Task CompleteFreeplayTransitionAsync(
        ScriptInstructionExecutionContext context,
        ScriptFreeplayUiSnapshot initialSnapshot,
        CancellationToken cancellationToken)
    {
        var deadline = Environment.TickCount64 + TransitionTimeoutMilliseconds;
        var current = initialSnapshot;
        var clickedFreeplay = false;
        var dismissedFreeplayIntro = false;
        ScriptFreeplayUiStage? lastClickedStage = null;
        long lastClickTick = 0;
        long? inLevelSinceTick = null;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (current is not null)
            {
                var now = Environment.TickCount64;
                switch (current.Stage)
                {
                    case ScriptFreeplayUiStage.VictoryStats:
                        inLevelSinceTick = null;
                        if (current.ActionCoordinate is { } nextCoord &&
                            ShouldClickStage(ScriptFreeplayUiStage.VictoryStats, lastClickedStage, lastClickTick, now))
                        {
                            await ScriptExecutionOperations.CheckpointAsync(
                                context,
                                "FreeplayBoundaryClickNext",
                                $"Clicking Next on victory stats at {ScriptInstructionHandlerSupport.FormatPoint(nextCoord)}.",
                                cancellationToken).ConfigureAwait(false);
                            ScriptExecutionOperations.ClickMouseAtScriptCoordinate(context, nextCoord, cancellationToken);
                            lastClickedStage = ScriptFreeplayUiStage.VictoryStats;
                            lastClickTick = Environment.TickCount64;
                        }
                        break;

                    case ScriptFreeplayUiStage.VictoryRewards:
                        inLevelSinceTick = null;
                        if (current.ActionCoordinate is { } freeplayCoord &&
                            ShouldClickStage(ScriptFreeplayUiStage.VictoryRewards, lastClickedStage, lastClickTick, now))
                        {
                            await ScriptExecutionOperations.CheckpointAsync(
                                context,
                                "FreeplayBoundaryClickFreeplay",
                                $"Clicking Freeplay on victory screen at {ScriptInstructionHandlerSupport.FormatPoint(freeplayCoord)}.",
                                cancellationToken).ConfigureAwait(false);
                            ScriptExecutionOperations.ClickMouseAtScriptCoordinate(context, freeplayCoord, cancellationToken);
                            clickedFreeplay = true;
                            lastClickedStage = ScriptFreeplayUiStage.VictoryRewards;
                            lastClickTick = Environment.TickCount64;
                        }
                        break;

                    case ScriptFreeplayUiStage.FreeplayIntro:
                        inLevelSinceTick = null;
                        if (current.ActionCoordinate is { } dismissCoord &&
                            ShouldClickStage(ScriptFreeplayUiStage.FreeplayIntro, lastClickedStage, lastClickTick, now))
                        {
                            await ScriptExecutionOperations.CheckpointAsync(
                                context,
                                "FreeplayBoundaryDismissIntro",
                                $"Dismissing freeplay intro prompt at {ScriptInstructionHandlerSupport.FormatPoint(dismissCoord)}.",
                                cancellationToken).ConfigureAwait(false);
                            ScriptExecutionOperations.ClickMouseAtScriptCoordinate(context, dismissCoord, cancellationToken);
                            dismissedFreeplayIntro = true;
                            lastClickedStage = ScriptFreeplayUiStage.FreeplayIntro;
                            lastClickTick = Environment.TickCount64;
                        }
                        break;

                    case ScriptFreeplayUiStage.InLevel:
                        if (dismissedFreeplayIntro)
                        {
                            return;
                        }

                        if (clickedFreeplay)
                        {
                            inLevelSinceTick ??= now;
                            if (now - inLevelSinceTick.Value >= PostFreeplayInLevelSettleMilliseconds)
                            {
                                return;
                            }
                        }
                        break;
                }
            }

            if (Environment.TickCount64 >= deadline)
            {
                throw ScriptInstructionHandlerSupport.CreateExecutionException(
                    context,
                    "FreeplayBoundaryTransition",
                    "Failed to complete the victory settlement and freeplay entry sequence within the timeout.",
                    messageKey: "Editor.Runtime.Error.FreeplayTransitionFailed");
            }

            await ScriptExecutionOperations.DelayAsync(
                context,
                PollIntervalMilliseconds,
                "FreeplayBoundaryPoll",
                cancellationToken).ConfigureAwait(false);

            current = await context.RuntimeServices.GameStageState
                .GetFreeplayUiAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private static bool ShouldClickStage(
        ScriptFreeplayUiStage stage,
        ScriptFreeplayUiStage? lastClickedStage,
        long lastClickTick,
        long now)
    {
        return lastClickedStage != stage || now - lastClickTick >= ClickRetryCooldownMilliseconds;
    }
}
