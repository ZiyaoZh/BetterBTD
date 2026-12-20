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

        if (!isHeroPlacement && context.Options.Deployment is { Cooperative: true } run)
        {
            await PlaceCooperativelyAsync(context, run, placementHotkey, selectionCode, requestedCoordinate,
                cancellationToken).ConfigureAwait(false);
            return;
        }

        await ScriptInstructionHandlerSupport.CancelPlacementModeIfActiveAsync(context, cancellationToken).ConfigureAwait(false);

        await ScriptExecutionOperations.RetryAsync(
            context,
            new ScriptRetryOptions
            {
                MaxAttempts = 3,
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
        await ScriptInstructionHandlerSupport.WaitForPlacementModeActiveAsync(
            context,
            placementHotkey,
            selectionCode,
            attempt,
            PlacementModeActivationTimeoutMilliseconds,
            placementAttemptIntervalMilliseconds,
            cancellationToken).ConfigureAwait(false);

        var placementCoordinates = placementFailureAdjustmentEnabled
            ? ScriptInstructionHandlerSupport.BuildPlacementSearchCoordinates(requestedCoordinate)
            : [requestedCoordinate];

        var experience = placementFailureAdjustmentEnabled ? context.Experience : null;
        if (experience is not null)
        {
            placementCoordinates = experience.OrderPositions(context.Step.Index, requestedCoordinate, placementCoordinates);
        }

        foreach (var placementCoordinate in placementCoordinates)
        {
            await ScriptExecutionOperations.CheckpointAsync(
                context,
                "PlaceMonkeyClick",
                $"Trying placement click at {ScriptInstructionHandlerSupport.FormatPoint(placementCoordinate)}.",
                cancellationToken).ConfigureAwait(false);

            ScriptExecutionOperations.ClickMouseAtScriptCoordinate(
                context,
                placementCoordinate,
                cancellationToken,
                clickCount: 1,
                precision: ScriptClickPrecision.Exact);

            if (await WaitForPlacementModeExitAfterClickAsync(context, placementAdjustmentAttemptIntervalMilliseconds, cancellationToken).ConfigureAwait(false))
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

        await ScriptInstructionHandlerSupport.CancelPlacementModeIfActiveAsync(context, cancellationToken).ConfigureAwait(false);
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
        CancellationToken cancellationToken)
    {
        GameStageStateSnapshot? postClickSnapshot = null;
        try
        {
            await ScriptExecutionOperations.WaitUntilAsync(
                context,
                new ScriptWaitOptions
                {
                    TimeoutMilliseconds = 1000,
                    PollIntervalMilliseconds = Math.Min(75, Math.Max(10, placementAdjustmentAttemptIntervalMilliseconds)),
                    Description = "placement mode exit"
                },
                async innerToken =>
                {
                    postClickSnapshot = await context.RuntimeServices.GameStageState
                        .CaptureSnapshotAsync(innerToken)
                        .ConfigureAwait(false);
                    return postClickSnapshot?.IsPlacingMonkey == false;
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (ScriptExecutionException ex) when (ScriptInstructionHandlerSupport.IsWaitTimeout(ex))
        {
        }

        return postClickSnapshot?.IsPlacingMonkey == false;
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

    private static async Task PlaceCooperativelyAsync(ScriptInstructionExecutionContext context,
        DeploymentRun run, HotkeyBinding hotkey, string selection, WpfPoint point, CancellationToken token)
    {
        var instruction = context.Step.Instruction;
        var minimum = run.MinimumGold(instruction.MonkeyBindingId);
        long sequence = 0;
        var since = DateTimeOffset.UtcNow;
        var last = since;
        int? balance = null;
        int samples = 0;
        var exits = 0;
        DateTimeOffset? expires = null;

        ScriptExecutionException Unknown() => ScriptInstructionHandlerSupport.CreateExecutionException(
            context, "PlacementUncertain", "Cannot confirm cooperative placement.");

        async Task Poll(string phase, int timeout, Func<GameStageStateSnapshot, bool> accept)
        {
            run.PlacementPhase = phase;
            since = DateTimeOffset.UtcNow;
            samples = 0;
            await ScriptExecutionOperations.WaitUntilAsync(context, new ScriptWaitOptions
            {
                Description = phase, TimeoutMilliseconds = timeout, PollIntervalMilliseconds = 100
            }, async ct =>
            {
                var frame = await context.RuntimeServices.GameStageState.CaptureSnapshotAsync(ct).ConfigureAwait(false);
                var now = DateTimeOffset.UtcNow;
                if (phase == "PlacementAdjustment" && frame is not { IsInLevel: true, IsPlacingMonkey: not null })
                {
                    // No purchase is pending between candidates. Wait out overlays without sending input.
                    samples = 0;
                    since = now;
                    return false;
                }
                // HUD controls briefly disappear while the cancel/pause button animates.
                if (frame is { IsInLevel: not false, IsPlacingMonkey: null } &&
                    now - since < TimeSpan.FromMilliseconds(350) && samples == 0) return false;
                if (frame == null || frame.IsInLevel != true || frame.IsPlacingMonkey == null ||
                    frame.SourceFrameSequence <= 0 || frame.CapturedAt > now.AddMilliseconds(50) ||
                    now - frame.CapturedAt > TimeSpan.FromSeconds(1) || frame.ValidUntil <= now)
                    throw Unknown();
                if (frame.SourceFrameSequence == sequence || frame.CapturedAt <= since.AddMilliseconds(50)) return false;
                if (frame.SourceFrameSequence < sequence || frame.CapturedAt <= last ||
                    (samples > 0 && frame.CapturedAt - last > TimeSpan.FromSeconds(1))) throw Unknown();
                sequence = frame.SourceFrameSequence;
                last = frame.CapturedAt;
                expires = frame.ValidUntil;
                samples++;
                return accept(frame);
            }, token).ConfigureAwait(false);
            // A pause at WaitSatisfied must not authorize input based on an old frame.
            if (DateTimeOffset.UtcNow >= expires || DateTimeOffset.UtcNow - last > TimeSpan.FromMilliseconds(500))
                throw Unknown();
        }

        await Poll("PlacementFunds", 60000, frame =>
        {
            if (frame.IsPlacingMonkey != false) throw Unknown();
            return frame.Gold >= minimum;
        }).ConfigureAwait(false);
        ScriptExecutionOperations.MoveMouseToScriptCoordinate(context, point, token);
        ScriptExecutionOperations.PressHotkey(context, hotkey, token);
        await Poll("PlacementActivation", 5000, frame =>
        {
            if (frame.IsPlacingMonkey != true || !(frame.Gold >= minimum)) return false;
            balance = frame.Gold;
            return true;
        }).ConfigureAwait(false);

        // Only move on after a full no-purchase observation at the preceding point.
        foreach (var candidate in CooperativeCandidates(point))
        {
            if (candidate != point)
            {
                var lastPress = DateTimeOffset.MinValue;
                await Poll("PlacementAdjustment", 15000, frame =>
                {
                    if (!(frame.Gold >= balance)) throw Unknown();
                    if (frame.IsPlacingMonkey == false)
                    {
                        if (DateTimeOffset.UtcNow - last <= TimeSpan.FromMilliseconds(500) &&
                            last - lastPress >= TimeSpan.FromSeconds(1))
                        {
                            ScriptExecutionOperations.PressHotkey(context, hotkey, token);
                            lastPress = DateTimeOffset.UtcNow;
                        }
                        return false;
                    }
                    if (last <= lastPress) return false;
                    balance = frame.Gold;
                    return true;
                }).ConfigureAwait(false);
            }

            ScriptExecutionOperations.ClickMouseAtScriptCoordinate(context, candidate, token,
                clickCount: 1, precision: ScriptClickPrecision.Exact);
            // Cash can update before the co-op HUD exits placement. Once there is any
            // evidence of a purchase, later income must never authorize another click.
            var purchasePossible = false;
            try
            {
                await Poll("PlacementOutcome", 6000, frame =>
                {
                    if (frame.IsPlacingMonkey == false)
                    {
                        purchasePossible = true;
                        return ++exits >= 2;
                    }

                    exits = 0;
                    purchasePossible |= !(frame.Gold >= balance);
                    return !purchasePossible && samples >= 5 && last - since >= TimeSpan.FromSeconds(2);
                }).ConfigureAwait(false);
            }
            catch (ScriptExecutionException ex) when (purchasePossible && ScriptInstructionHandlerSupport.IsWaitTimeout(ex))
            {
                throw Unknown();
            }
            if (exits >= 2)
            {
                MarkPlaced(context, instruction, selection, candidate);
                return;
            }
        }

        ScriptExecutionOperations.PressKey(context, KeyId.Escape, token);
        await Poll("PlacementCleanup", 3000, frame =>
        {
            if (!(frame.Gold >= balance)) throw Unknown();
            if (frame.IsPlacingMonkey == false) return ++exits >= 2;
            if (exits != 0) throw Unknown();
            return false;
        }).ConfigureAwait(false);
        run.Yield(instruction.MonkeyBindingId);
    }

    private static IEnumerable<WpfPoint> CooperativeCandidates(WpfPoint point)
    {
        yield return point;
        foreach (var (dx, dy) in new[] { (4, 0), (0, 4), (-4, 0), (0, -4) })
        {
            var candidate = new WpfPoint(point.X + dx, point.Y + dy);
            if (candidate.X is >= 0 and < 1920 && candidate.Y is >= 0 and < 1080)
                yield return candidate;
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
