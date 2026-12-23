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

        (WpfPoint Origin, WpfPoint Point)? pending = null;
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

                var requestedCoordinate = await ScriptInstructionHandlerSupport.ResolvePlacementAsync(
                    context, instruction, token).ConfigureAwait(false);
                if (isHeroPlacement || !placementDetectionEnabled || context.Options.Deployment?.Cooperative != true)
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

                pending = await PlaceMonkeyWithDetectionAsync(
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
                return true;
            },
            static success => success,
            cancellationToken).ConfigureAwait(false);

        // A verification failure must not restart the candidate search.
        if (pending is { } placement)
        {
            await VerifyCooperativePlacementAsync(context, placementHotkey, placement.Point,
                placementAttemptIntervalMilliseconds, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            MarkPlaced(context, instruction, selectionCode, placement.Origin, placement.Point);
            await ScriptExecutionOperations.CheckpointAsync(context, "PlaceMonkeyPlaced",
                $"Verified '{selectionCode}' at {placement.Point}.", cancellationToken).ConfigureAwait(false);
        }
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

        var round = await WaitForHeroPlacementModeActiveAsync(
            context,
            placementHotkey,
            selectionCode,
            attempt,
            placementAttemptIntervalMilliseconds,
            cancellationToken).ConfigureAwait(false);

        if (round is >= 0)
            requestedCoordinate = ScriptInstructionHandlerSupport.CoordinateForRound(instruction, round.Value);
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
            MarkPlaced(context, instruction, selectionCode, requestedCoordinate, requestedCoordinate);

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
        MarkPlaced(context, instruction, selectionCode, requestedCoordinate, requestedCoordinate);

        await ScriptExecutionOperations.CheckpointAsync(
            context,
            "PlaceMonkeyPlaced",
            $"Placed '{selectionCode}' at {ScriptInstructionHandlerSupport.FormatPoint(requestedCoordinate)} without placement detection.",
            cancellationToken).ConfigureAwait(false);

        return true;
    }

    private static async Task<(WpfPoint Origin, WpfPoint Point)?> PlaceMonkeyWithDetectionAsync(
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
        Task<int?> SelectAsync(Func<int?, CancellationToken, bool>? click = null) =>
            ScriptInstructionHandlerSupport.WaitForPlacementModeActiveAsync(
                context, placementHotkey, selectionCode, attempt, PlacementModeActivationTimeoutMilliseconds,
                placementAttemptIntervalMilliseconds, cancellationToken, click);

        if (cooperative is null)
        {
            // Waiting for enough cash can span multiple rounds before the counter disappears.
            var round = await SelectAsync().ConfigureAwait(false);
            if (round is >= 0)
                requestedCoordinate = ScriptInstructionHandlerSupport.CoordinateForRound(instruction, round.Value);
        }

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
        var searchOrigin = requestedCoordinate;
        foreach (var candidate in placementCoordinates)
        {
            var offset = candidate - searchOrigin;
            var placementCoordinate = requestedCoordinate + offset;
            Task BeforeClickAsync(CancellationToken token) => ScriptExecutionOperations.CheckpointAsync(
                context, "PlaceMonkeyClick",
                $"Trying placement click at {ScriptInstructionHandlerSupport.FormatPoint(placementCoordinate)}.", token);
            if (cooperative is not null)
            {
                cooperative.PlacementPhase = adjusting ? "PlacementAdjustment" : "PlacementActivation";
                await BeforeClickAsync(cancellationToken).ConfigureAwait(false);
                var click = context.RuntimeServices.Input.PreparePlacementClick(placementCoordinate, cancellationToken);
                await SelectAsync((round, token) =>
                {
                    // The preview can hide the round across several attempts. Keep the last
                    // resolved origin and apply only this candidate's offset until it is visible again.
                    if (instruction.AdditionalCoordinates is { Length: > 0 } && round is int visibleRound)
                    {
                        var current = ScriptInstructionHandlerSupport.CoordinateForRound(instruction, visibleRound);
                        if (current != requestedCoordinate)
                        {
                            requestedCoordinate = current;
                            placementCoordinate = current + offset;
                            click = context.RuntimeServices.Input.PreparePlacementClick(placementCoordinate, token);
                        }
                    }
                    click(token);
                    return true;
                }).ConfigureAwait(false);
                cooperative.PlacementPhase = "PlacementOutcome";
                adjusting = true;
            }
            else
            {
                if (adjusting && instruction.AdditionalCoordinates is { Length: > 0 })
                {
                    var snapshot = await context.RuntimeServices.GameStageState.CaptureSnapshotAsync(cancellationToken).ConfigureAwait(false);
                    if (snapshot?.PlacementRound is int round)
                        requestedCoordinate = ScriptInstructionHandlerSupport.CoordinateForRound(instruction, round);
                    placementCoordinate = requestedCoordinate + offset;
                }
                adjusting = true;
                await BeforeClickAsync(cancellationToken).ConfigureAwait(false);
                ScriptExecutionOperations.ClickMouseAtScriptCoordinate(
                    context, placementCoordinate, cancellationToken, clickCount: 1, precision: ScriptClickPrecision.Exact);
            }

            if (await WaitForPlacementModeExitAfterClickAsync(context, placementAdjustmentAttemptIntervalMilliseconds,
                    cancellationToken, cooperative is not null, cooperative is null ? null : DateTimeOffset.UtcNow).ConfigureAwait(false))
            {
                if (cooperative is not null) return (requestedCoordinate, placementCoordinate);
                MarkPlaced(context, instruction, selectionCode, requestedCoordinate, placementCoordinate);
                experience?.RecordPosition(context.Step.Index, requestedCoordinate, placementCoordinate);

                await ScriptExecutionOperations.CheckpointAsync(
                    context,
                    "PlaceMonkeyPlaced",
                    $"Placed '{selectionCode}' at {ScriptInstructionHandlerSupport.FormatPoint(placementCoordinate)}.",
                    cancellationToken).ConfigureAwait(false);

                return null;
            }
        }

        await ScriptInstructionHandlerSupport.CancelPlacementModeIfActiveAsync(context, cancellationToken).ConfigureAwait(false);
        if (cooperative is not null && (placementFailureAdjustmentEnabled || attempt == PlacementAttempts))
        {
            cooperative.Yield(instruction.MonkeyBindingId);
            return null;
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

    private static async Task VerifyCooperativePlacementAsync(
        ScriptInstructionExecutionContext context, HotkeyBinding hotkey, WpfPoint point,
        int selectionInterval, CancellationToken token)
    {
        var stage = context.RuntimeServices.GameStageState;
        long sequence = 0;
        var after = DateTimeOffset.UtcNow;
        DateTimeOffset? previewDeadline = null;
        var observedAt = after;
        async Task<bool?> ReadPlacementAsync(CancellationToken ct, bool allowDelayedExit = false)
        {
            var frame = await stage.CaptureSnapshotAsync(ct).ConfigureAwait(false);
            if (frame is not { IsInLevel: true, IsPlacingMonkey: bool placing } ||
                frame.CapturedAt <= after || frame.ValidUntil <= DateTimeOffset.UtcNow ||
                frame.SourceFrameSequence <= sequence) return null;
            sequence = frame.SourceFrameSequence;
            observedAt = frame.CapturedAt;
            // A purchase may still be pending during the normal click response window.
            if (allowDelayedExit && placing && frame.CapturedAt - after < TimeSpan.FromSeconds(1)) return null;
            return placing;
        }

        var probes = 0;
        Action<CancellationToken>? click = null;
        var escaped = false;
        async Task EscapeAsync(CancellationToken ct)
        {
            ScriptExecutionOperations.PressKey(context, KeyId.Escape, ct);
            escaped = true;
            after = DateTimeOffset.UtcNow;
            await ScriptExecutionOperations.WaitUntilAsync(context, new ScriptWaitOptions
            {
                TimeoutMilliseconds = 3000, PollIntervalMilliseconds = 75, StableSuccessCount = 2,
                Description = $"cooperative placement exit after Escape at {point}"
            }, async inner => await ReadPlacementAsync(inner).ConfigureAwait(false) == false, ct).ConfigureAwait(false);
        }

        try
        {
            await ScriptExecutionOperations.WaitUntilAsync(context, new ScriptWaitOptions
            {
                TimeoutMilliseconds = PlacementModeActivationTimeoutMilliseconds,
                PollIntervalMilliseconds = selectionInterval,
                Description = $"cooperative placement verification at {point}"
            }, async ct =>
            {
                var active = await ReadPlacementAsync(ct).ConfigureAwait(false);
                if (active is null) return false;
                if (!active.Value)
                {
                    // A purchase can leave too little cash to select the same tower again.
                    if (observedAt >= previewDeadline)
                    {
                        ScriptExecutionRuntimeDiagnostics.Info(ScriptExecutionRuntimeLogCategory.Action,
                            $"No placement preview after 1 second at {point}. Accepting the previous placement.");
                        return true;
                    }
                    click = context.RuntimeServices.Input.PreparePlacementClick(point, ct);
                    ScriptExecutionOperations.PressHotkey(context, hotkey, ct);
                    after = DateTimeOffset.UtcNow;
                    previewDeadline ??= after.AddSeconds(1);
                    return false;
                }
                if (click is null) return false;

                click(ct);
                click = null;
                previewDeadline = null;
                after = DateTimeOffset.UtcNow;
                probes++;
                bool? previous = null;
                await ScriptExecutionOperations.WaitUntilAsync(context, new ScriptWaitOptions
                {
                    TimeoutMilliseconds = 3000, PollIntervalMilliseconds = 75,
                    Description = $"cooperative placement probe {probes} at {point}"
                }, async inner =>
                {
                    var current = await ReadPlacementAsync(inner, allowDelayedExit: true).ConfigureAwait(false);
                    var stable = current.HasValue && current == previous;
                    previous = current;
                    return stable;
                }, ct).ConfigureAwait(false);
                if (previous != true)
                {
                    ScriptExecutionRuntimeDiagnostics.Info(ScriptExecutionRuntimeLogCategory.Action,
                        $"Probe {probes} exited placement mode at {point}. Repeating at the same point.");
                    return false;
                }

                await EscapeAsync(ct).ConfigureAwait(false);
                return true;
            }, token).ConfigureAwait(false);
        }
        catch (ScriptExecutionException ex) when (ScriptInstructionHandlerSupport.IsWaitTimeout(ex))
        {
            ScriptExecutionRuntimeDiagnostics.Warning(ScriptExecutionRuntimeLogCategory.Action,
                $"Placement verification stopped at {point} after {probes} probes: {ex.Message}");
            if (!escaped && await ReadPlacementAsync(token).ConfigureAwait(false) == true)
                await EscapeAsync(token).ConfigureAwait(false);
            throw;
        }
    }

    internal static async Task<bool> WaitForPlacementModeExitAfterClickAsync(
        ScriptInstructionExecutionContext context,
        int placementAdjustmentAttemptIntervalMilliseconds,
        CancellationToken cancellationToken,
        bool cooperative = false,
        DateTimeOffset? afterClick = null)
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
                    if (afterClick.HasValue && (postClickSnapshot.CapturedAt <= afterClick ||
                        postClickSnapshot.ValidUntil <= DateTimeOffset.UtcNow)) return false;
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

    private static async Task<int?> WaitForHeroPlacementModeActiveAsync(
        ScriptInstructionExecutionContext context,
        HotkeyBinding placementHotkey,
        string selectionCode,
        int attempt,
        int placementAttemptIntervalMilliseconds,
        CancellationToken cancellationToken)
    {
        int? lastRound = null;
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
                        lastRound = snapshot?.PlacementRound ?? lastRound;
                        return snapshot?.IsPlacingMonkey == true;
                    },
                    cancellationToken).ConfigureAwait(false);

                return lastRound;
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
        WpfPoint requestedCoordinate,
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
        runtimeState.SetPlacement(instruction, requestedCoordinate, placementCoordinate);
        runtimeState.HasVerifiedPlacement = context.Options.Deployment?.Cooperative == true &&
            instruction.PlacementDetectionEnabled != false && !ScriptEditorInstructionService.IsHeroSelectionCode(selectionCode);
    }
}
