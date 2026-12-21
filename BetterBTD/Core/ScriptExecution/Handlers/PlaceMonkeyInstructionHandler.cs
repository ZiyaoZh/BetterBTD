using BetterBTD.Core.Config;
using BetterBTD.Core.ScriptExecution.Humanization;
using BetterBTD.Models.ScriptEditor;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Services;
using WpfPoint = System.Windows.Point;

namespace BetterBTD.Core.ScriptExecution.Handlers;

public sealed class PlaceMonkeyInstructionHandler : ScriptInstructionHandlerBase
{
    internal const int PlacementModeActivationTimeoutMilliseconds = 10 * 60 * 1000;
    internal const int PlacementModeActivationPollIntervalMilliseconds = 100;
    internal const int HeroPlacementModeActivationAttemptTimeoutMilliseconds = 1000;

    private const int PlacementAttempts = 3;
    private const int CooperativeCandidateLimit = 5;

    public override ScriptCommandType CommandType => ScriptCommandType.PlaceMonkey;

    public override async Task HandleAsync(ScriptInstructionExecutionContext context, CancellationToken cancellationToken)
    {
        var instruction = context.Step.Instruction;
        var selectionCode = ScriptEditorInstructionService.NormalizePlaceSelectionCode(instruction.SelectedMonkeyTower);
        var isHeroPlacement = ScriptEditorInstructionService.IsHeroSelectionCode(selectionCode);
        var requestedCoordinate = new WpfPoint(instruction.PositionX, instruction.PositionY);
        var placementHotkey = ScriptExecutionKeyBindingResolver.ResolvePlacementHotkey(selectionCode);
        var placementDetectionEnabled = instruction.PlacementDetectionEnabled ?? true;
        var placementFailureAdjustmentEnabled = instruction.PlacementFailureAdjustmentEnabled ?? true;
        var placementAttemptIntervalMilliseconds = ScriptInstructionHandlerSupport.ResolveOperationIntervalMilliseconds(
            context.Options,
            instruction.PlacementAttemptIntervalMilliseconds,
            defaultIntervalMilliseconds: 200);
        var placementAdjustmentAttemptIntervalMilliseconds = ScriptInstructionHandlerSupport.ResolveOperationIntervalMilliseconds(
            context.Options,
            instruction.PlacementAdjustmentAttemptIntervalMilliseconds,
            defaultIntervalMilliseconds: 200);

        await ScriptInstructionHandlerSupport.CancelPlacementModeIfActiveAsync(context, cancellationToken).ConfigureAwait(false);

        await ScriptExecutionOperations.RetryAsync(
            context,
            new ScriptRetryOptions
            {
                MaxAttempts = PlacementAttempts,
                DelayBetweenAttemptsMilliseconds = 150,
                Description = $"Place '{selectionCode}'"
            },
            async (attempt, token) =>
            {
                await ScriptInstructionHandlerSupport.CancelPlacementModeIfActiveAsync(context, token).ConfigureAwait(false);
                await ScriptExecutionOperations.CheckpointAsync(
                    context,
                    "PlaceMonkeyPrepare",
                    $"Placement attempt {attempt}: moving mouse to requested coordinate.",
                    token).ConfigureAwait(false);

                ScriptExecutionOperations.MoveMouseToScriptCoordinate(context, requestedCoordinate, token);

                if (isHeroPlacement)
                {
                    return await PlaceHeroAsync(
                        context,
                        instruction,
                        selectionCode,
                        requestedCoordinate,
                        placementHotkey,
                        attempt,
                        placementAttemptIntervalMilliseconds,
                        placementAdjustmentAttemptIntervalMilliseconds,
                        token).ConfigureAwait(false);
                }

                if (!placementDetectionEnabled)
                {
                    return await PlaceMonkeyWithoutDetectionAsync(
                        context,
                        instruction,
                        selectionCode,
                        requestedCoordinate,
                        placementHotkey,
                        attempt,
                        token).ConfigureAwait(false);
                }

                return await PlaceMonkeyWithDetectionAsync(
                    context,
                    instruction,
                    selectionCode,
                    requestedCoordinate,
                    placementHotkey,
                    placementFailureAdjustmentEnabled,
                    attempt,
                    placementAttemptIntervalMilliseconds,
                    placementAdjustmentAttemptIntervalMilliseconds,
                    token).ConfigureAwait(false);
            },
            static success => success,
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task<bool> PlaceHeroAsync(
        ScriptInstructionExecutionContext context,
        ScriptInstructionDocument instruction,
        string selectionCode,
        WpfPoint requestedCoordinate,
        HotkeyBinding placementHotkey,
        int attempt,
        int placementAttemptIntervalMilliseconds,
        int placementAdjustmentAttemptIntervalMilliseconds,
        CancellationToken cancellationToken)
    {
        await ScriptExecutionOperations.CheckpointAsync(
            context,
            "PlaceMonkeyHeroAim",
            $"Placement attempt {attempt}: aligning hero placement cursor to {ScriptInstructionHandlerSupport.FormatPoint(requestedCoordinate)}.",
            cancellationToken).ConfigureAwait(false);

        ScriptExecutionOperations.MoveMouseToScriptCoordinate(context, requestedCoordinate, cancellationToken);

        await WaitForHeroPlacementModeActiveAsync(
            context,
            placementHotkey,
            selectionCode,
            attempt,
            placementAttemptIntervalMilliseconds,
            cancellationToken).ConfigureAwait(false);

        await ScriptExecutionOperations.CheckpointAsync(
            context,
            "PlaceMonkeyClick",
            $"Hero placement is available. Clicking {ScriptInstructionHandlerSupport.FormatPoint(requestedCoordinate)} after sending '{placementHotkey.DisplayName}'.",
            cancellationToken).ConfigureAwait(false);

        ScriptExecutionOperations.ClickMouseAtScriptCoordinate(
            context,
            requestedCoordinate,
            cancellationToken,
            clickCount: 1,
            precision: ScriptClickPrecision.Exact);

        if (await WaitForPlacementModeExitAfterClickAsync(context, placementAdjustmentAttemptIntervalMilliseconds, cancellationToken).ConfigureAwait(false))
        {
            MarkPlaced(context, instruction, selectionCode, requestedCoordinate);

            await ScriptExecutionOperations.CheckpointAsync(
                context,
                "PlaceMonkeyPlaced",
                $"Placed hero '{selectionCode}' at {ScriptInstructionHandlerSupport.FormatPoint(requestedCoordinate)}.",
                cancellationToken).ConfigureAwait(false);

            return true;
        }

        await ScriptInstructionHandlerSupport.CancelPlacementModeIfActiveAsync(context, cancellationToken).ConfigureAwait(false);
        throw ScriptInstructionHandlerSupport.CreateExecutionException(
            context,
            "PlaceMonkeyClick",
            $"Hero placement at {ScriptInstructionHandlerSupport.FormatPoint(requestedCoordinate)} did not exit placement mode after the click.",
            attempt,
            messageKey: "Editor.Runtime.Error.HeroPlacementNotConfirmed",
            messageArguments: [ScriptInstructionHandlerSupport.FormatPoint(requestedCoordinate)]);
    }

    private static async Task<bool> PlaceMonkeyWithoutDetectionAsync(
        ScriptInstructionExecutionContext context,
        ScriptInstructionDocument instruction,
        string selectionCode,
        WpfPoint requestedCoordinate,
        HotkeyBinding placementHotkey,
        int attempt,
        CancellationToken cancellationToken)
    {
        await ScriptExecutionOperations.CheckpointAsync(
            context,
            "PlaceMonkeySelect",
            $"Placement attempt {attempt}: sending hotkey '{placementHotkey.DisplayName}' for '{selectionCode}' without placement detection.",
            cancellationToken).ConfigureAwait(false);

        ScriptExecutionOperations.PressHotkey(context, placementHotkey, cancellationToken);

        await ScriptExecutionOperations.CheckpointAsync(
            context,
            "PlaceMonkeyClick",
            $"Trying placement click at {ScriptInstructionHandlerSupport.FormatPoint(requestedCoordinate)} without placement detection.",
            cancellationToken).ConfigureAwait(false);

        ScriptExecutionOperations.ClickMouseAtScriptCoordinate(
            context,
            requestedCoordinate,
            cancellationToken,
            clickCount: 1,
            precision: ScriptClickPrecision.Exact);
        MarkPlaced(context, instruction, selectionCode, requestedCoordinate);

        await ScriptExecutionOperations.CheckpointAsync(
            context,
            "PlaceMonkeyPlaced",
            $"Placed '{selectionCode}' at {ScriptInstructionHandlerSupport.FormatPoint(requestedCoordinate)} without placement detection.",
            cancellationToken).ConfigureAwait(false);

        return true;
    }

    private static async Task<bool> PlaceMonkeyWithDetectionAsync(
        ScriptInstructionExecutionContext context,
        ScriptInstructionDocument instruction,
        string selectionCode,
        WpfPoint requestedCoordinate,
        HotkeyBinding placementHotkey,
        bool placementFailureAdjustmentEnabled,
        int attempt,
        int placementAttemptIntervalMilliseconds,
        int placementAdjustmentAttemptIntervalMilliseconds,
        CancellationToken cancellationToken)
    {
        var cooperative = context.Options.Deployment is { Cooperative: true } run ? run : null;
        Task SelectAsync(Func<CancellationToken, Task<bool>>? onActive = null) =>
            ScriptInstructionHandlerSupport.WaitForPlacementModeActiveAsync(
            context, placementHotkey, selectionCode, attempt, PlacementModeActivationTimeoutMilliseconds,
            placementAttemptIntervalMilliseconds, cancellationToken, onActive);

        if (cooperative is null) await SelectAsync().ConfigureAwait(false);

        var placementCoordinates = placementFailureAdjustmentEnabled
            ? ScriptInstructionHandlerSupport.BuildPlacementSearchCoordinates(requestedCoordinate)
            : [requestedCoordinate];

        var experience = placementFailureAdjustmentEnabled ? context.Experience : null;
        if (experience is not null)
        {
            placementCoordinates = experience.OrderPositions(context.Step.Index, requestedCoordinate, placementCoordinates);
        }

        if (cooperative is not null) placementCoordinates = placementCoordinates.Take(CooperativeCandidateLimit);
        var adjusting = false;
        foreach (var placementCoordinate in placementCoordinates)
        {
            Task BeforeClickAsync(CancellationToken token) => ScriptExecutionOperations.CheckpointAsync(
                context, "PlaceMonkeyClick",
                $"Trying placement click at {ScriptInstructionHandlerSupport.FormatPoint(placementCoordinate)}.", token);
            if (cooperative is not null)
            {
                cooperative.PlacementPhase = adjusting ? "PlacementAdjustment" : "PlacementActivation";
                // A rejected click stays in the same selection wait, with its original deadline and point.
                await SelectAsync(async token =>
                {
                    await BeforeClickAsync(token).ConfigureAwait(false);
                    var clicked = await context.RuntimeServices.Input.TryClickPlacementAsync(
                        placementCoordinate, ConfirmPlacementAsync, token).ConfigureAwait(false);
                    ScriptExecutionRuntimeDiagnostics.Info(ScriptExecutionRuntimeLogCategory.Action,
                        $"Cooperative placement at {ScriptInstructionHandlerSupport.FormatPoint(placementCoordinate)}: " +
                        (clicked ? "clicked." : "withheld, retrying same point."));
                    return clicked;
                }).ConfigureAwait(false);
                cooperative.PlacementPhase = "PlacementOutcome";
                adjusting = true;
            }
            else
            {
                await BeforeClickAsync(cancellationToken).ConfigureAwait(false);
                ScriptExecutionOperations.ClickMouseAtScriptCoordinate(
                    context, placementCoordinate, cancellationToken, clickCount: 1, precision: ScriptClickPrecision.Exact);
            }

            if (await WaitForPlacementModeExitAfterClickAsync(context, placementAdjustmentAttemptIntervalMilliseconds,
                    cancellationToken, cooperative is not null).ConfigureAwait(false))
            {
                MarkPlaced(context, instruction, selectionCode, placementCoordinate);
                experience?.RecordPosition(context.Step.Index, requestedCoordinate, placementCoordinate);

                await ScriptExecutionOperations.CheckpointAsync(
                    context,
                    "PlaceMonkeyPlaced",
                    $"Placed '{selectionCode}' at {ScriptInstructionHandlerSupport.FormatPoint(placementCoordinate)}.",
                    cancellationToken).ConfigureAwait(false);

                return true;
            }
        }

        async Task<bool> ConfirmPlacementAsync(CancellationToken token)
        {
            // ReadLatest can return the cached pre-move frame. Wait only for a post-settle capture.
            var settledAt = DateTimeOffset.UtcNow;
            var started = Environment.TickCount64;
            do
            {
                var frame = await context.RuntimeServices.GameStageState.CaptureSnapshotAsync(token).ConfigureAwait(false);
                if (frame is null) return false;
                if (frame.CapturedAt >= settledAt)
                    return frame is { IsInLevel: true, IsPlacingMonkey: true } &&
                           !(frame.ValidUntil <= DateTimeOffset.UtcNow);
                await Task.Delay(10, token).ConfigureAwait(false);
            } while (Environment.TickCount64 - started < placementAttemptIntervalMilliseconds);
            return false;
        }

        await ScriptInstructionHandlerSupport.CancelPlacementModeIfActiveAsync(context, cancellationToken).ConfigureAwait(false);
        if (cooperative is not null && (placementFailureAdjustmentEnabled || attempt == PlacementAttempts))
        {
            cooperative.Yield(instruction.MonkeyBindingId);
            return true;
        }
        throw ScriptInstructionHandlerSupport.CreateExecutionException(
            context,
            "PlaceMonkeyClick",
            placementFailureAdjustmentEnabled
                ? $"Failed to place '{selectionCode}' near {ScriptInstructionHandlerSupport.FormatPoint(requestedCoordinate)} after offset search."
                : $"Failed to place '{selectionCode}' at {ScriptInstructionHandlerSupport.FormatPoint(requestedCoordinate)} without failure adjustment.",
            attempt,
            messageKey: placementFailureAdjustmentEnabled
                ? "Editor.Runtime.Error.PlacementOffsetFailed"
                : "Editor.Runtime.Error.PlacementFailed",
            messageArguments: [selectionCode, ScriptInstructionHandlerSupport.FormatPoint(requestedCoordinate)]);
    }

    private static async Task<bool> WaitForPlacementModeExitAfterClickAsync(
        ScriptInstructionExecutionContext context,
        int placementAdjustmentAttemptIntervalMilliseconds,
        CancellationToken cancellationToken,
        bool cooperative = false)
    {
        long? lastExitFrame = null;
        try
        {
            await ScriptExecutionOperations.WaitUntilAsync(
                context,
                new ScriptWaitOptions
                {
                    TimeoutMilliseconds = 1000,
                    PollIntervalMilliseconds = Math.Min(75, Math.Max(10, placementAdjustmentAttemptIntervalMilliseconds)),
                    StableSuccessCount = cooperative ? 2 : 1,
                    Description = "placement mode exit"
                },
                async innerToken =>
                {
                    var postClickSnapshot = await context.RuntimeServices.GameStageState
                        .CaptureSnapshotAsync(innerToken)
                        .ConfigureAwait(false);
                    if (!cooperative) return postClickSnapshot?.IsPlacingMonkey == false;
                    // A transient exit or a repeated capture must not commit a co-op binding.
                    if (postClickSnapshot is not { IsInLevel: true, IsPlacingMonkey: false })
                        return false;
                    var sequence = postClickSnapshot.SourceFrameSequence;
                    if (sequence > 0 && lastExitFrame >= sequence) return false;
                    lastExitFrame = sequence;
                    return true;
                },
                cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (ScriptExecutionException ex) when (ScriptInstructionHandlerSupport.IsWaitTimeout(ex))
        {
            return false;
        }
    }

    private static async Task WaitForHeroPlacementModeActiveAsync(
        ScriptInstructionExecutionContext context,
        HotkeyBinding placementHotkey,
        string selectionCode,
        int attempt,
        int placementAttemptIntervalMilliseconds,
        CancellationToken cancellationToken)
    {
        var startedAt = DateTimeOffset.UtcNow;
        var activationAttempt = 0;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var elapsedOverallMilliseconds = (DateTimeOffset.UtcNow - startedAt).TotalMilliseconds;
            if (elapsedOverallMilliseconds >= PlacementModeActivationTimeoutMilliseconds)
            {
                throw ScriptInstructionHandlerSupport.CreateExecutionException(
                    context,
                    "PlaceMonkeySelect",
                    $"Failed to activate hero placement mode for '{selectionCode}' within {PlacementModeActivationTimeoutMilliseconds} ms.",
                    attempt,
                    messageKey: "Editor.Runtime.Error.HeroPlacementActivationFailed",
                    messageArguments: [selectionCode, PlacementModeActivationTimeoutMilliseconds]);
            }

            activationAttempt++;

            await ScriptExecutionOperations.CheckpointAsync(
                context,
                "PlaceMonkeySelect",
                activationAttempt == 1
                    ? $"Placement attempt {attempt}: sending hotkey '{placementHotkey.DisplayName}' for '{selectionCode}'."
                    : $"Placement attempt {attempt}: hero placement mode did not activate within {HeroPlacementModeActivationAttemptTimeoutMilliseconds} ms. Resending hotkey '{placementHotkey.DisplayName}' for '{selectionCode}' (activation attempt {activationAttempt}).",
                cancellationToken).ConfigureAwait(false);

            ScriptExecutionOperations.PressHotkey(context, placementHotkey, cancellationToken);

            try
            {
                await ScriptExecutionOperations.WaitUntilAsync(
                    context,
                    new ScriptWaitOptions
                    {
                        TimeoutMilliseconds = HeroPlacementModeActivationAttemptTimeoutMilliseconds,
                        PollIntervalMilliseconds = placementAttemptIntervalMilliseconds,
                        Description = "hero placement mode active"
                    },
                    async innerToken =>
                    {
                        var snapshot = await context.RuntimeServices.GameStageState
                            .CaptureSnapshotAsync(innerToken)
                            .ConfigureAwait(false);
                        return snapshot?.IsPlacingMonkey == true;
                    },
                    cancellationToken).ConfigureAwait(false);

                return;
            }
            catch (ScriptExecutionException ex) when (ScriptInstructionHandlerSupport.IsWaitTimeout(ex))
            {
            }
        }
    }

    private static void MarkPlaced(
        ScriptInstructionExecutionContext context,
        ScriptInstructionDocument instruction,
        string selectionCode,
        WpfPoint placementCoordinate)
    {
        var monkeyDocument = context.TaskFlow.MonkeyObjectsByBindingId.GetValueOrDefault(instruction.MonkeyBindingId);
        var runtimeState = context.State.UpsertMonkeyState(
            instruction.MonkeyBindingId,
            string.IsNullOrWhiteSpace(instruction.MonkeyObjectId)
                ? monkeyDocument?.ObjectId ?? string.Empty
                : instruction.MonkeyObjectId,
            selectionCode,
            monkeyDocument?.PlacementOrder ?? 0);
        runtimeState.ResetExpectedUpgradeLevels();
        runtimeState.LastKnownCoordinate = placementCoordinate;
    }
}
