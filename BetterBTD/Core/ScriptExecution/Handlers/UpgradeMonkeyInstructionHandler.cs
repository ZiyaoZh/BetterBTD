using BetterBTD.Core.Config;
using BetterBTD.Models.ScriptEditor;
using BetterBTD.Models.ScriptExecution;
using WpfPoint = System.Windows.Point;

namespace BetterBTD.Core.ScriptExecution.Handlers;

public sealed class UpgradeMonkeyInstructionHandler : ScriptInstructionHandlerBase
{
    internal const int UpgradePanelDetectionTimeoutMilliseconds = 10 * 60 * 1000;
    internal const int DefaultUpgradeOperationIntervalMilliseconds = 200;

    public override ScriptCommandType CommandType => ScriptCommandType.UpgradeMonkey;

    public override async Task HandleAsync(ScriptInstructionExecutionContext context, CancellationToken cancellationToken)
    {
        var instruction = context.Step.Instruction;
        if (string.IsNullOrWhiteSpace(instruction.TargetMonkeyBindingId))
        {
            throw ScriptInstructionHandlerSupport.CreateExecutionException(
                context,
                "UpgradeMonkeyTarget",
                "Upgrade instruction is missing the target monkey binding ID.",
                messageKey: "Editor.Runtime.Error.MissingUpgradeTarget");
        }

        if (!context.State.TryGetMonkeyState(instruction.TargetMonkeyBindingId, out var monkeyState))
        {
            throw ScriptInstructionHandlerSupport.CreateExecutionException(
                context,
                "UpgradeMonkeyTarget",
                $"Target monkey binding '{instruction.TargetMonkeyBindingId}' does not exist in runtime state.",
                messageKey: "Editor.Runtime.Error.TargetNotFound",
                messageArguments: [instruction.TargetMonkeyBindingId]);
        }

        var isHeroTarget = ScriptInstructionHandlerSupport.IsHeroObjectKey(monkeyState.ObjectId) ||
                           ScriptInstructionHandlerSupport.IsHeroObjectKey(instruction.TargetMonkeyObjectId);
        var upgradePath = ResolveUpgradePath(context, instruction, isHeroTarget);
        var upgradeHotkey = ScriptExecutionKeyBindingResolver.ResolveUpgradeHotkey(upgradePath);
        var upgradeCount = Math.Max(1, instruction.UpgradeCount);
        var targetLevel = monkeyState.GetExpectedUpgradeLevel(upgradePath) + upgradeCount;
        var upgradeDetectionEnabled = context.Deployment?.RecheckingUpgrade == true ||
            instruction.UpgradeDetectionEnabled != false;
        var upgradeOperationIntervalMilliseconds = ScriptInstructionHandlerSupport.ResolveOperationIntervalMilliseconds(
            context.Options,
            instruction.UpgradeOperationIntervalMilliseconds,
            DefaultUpgradeOperationIntervalMilliseconds);
        var shouldSelectMonkey = context.Deployment?.RecheckingUpgrade == true ||
            ScriptInstructionHandlerSupport.ShouldSelectMonkeyForPanelInteraction(context);
        var shouldCloseMonkeyPanel = ScriptInstructionHandlerSupport.ShouldCloseMonkeyPanelAfterInstruction(context);

        if (isHeroTarget)
        {
            if (shouldSelectMonkey)
            {
                var heroHotkey = ScriptExecutionKeyBindingResolver.ResolveHeroHotkey();

                await ScriptExecutionOperations.CheckpointAsync(
                    context,
                    "UpgradeMonkeyHeroSelect",
                    $"Selecting hero '{monkeyState.ObjectId}' with hotkey '{heroHotkey.DisplayName}'.",
                    cancellationToken).ConfigureAwait(false);

                ScriptExecutionOperations.PressHotkey(context, heroHotkey, cancellationToken);
            }

            await ScriptInstructionHandlerSupport.PressHotkeyRepeatedAsync(
                context,
                upgradeHotkey,
                upgradeCount,
                "UpgradeMonkeyHeroPress",
                $"Upgrading hero '{monkeyState.ObjectId}' without runtime verification.",
                upgradeOperationIntervalMilliseconds,
                cancellationToken).ConfigureAwait(false);
        }
        else
        {
            if (targetLevel > 5)
            {
                throw ScriptInstructionHandlerSupport.CreateExecutionException(
                    context,
                    "UpgradeMonkeyLevelCap",
                    $"Cannot upgrade '{instruction.UpgradePath}' to target level {targetLevel} because level 5 is the maximum.",
                    messageKey: "Editor.Runtime.Error.UpgradeLevelCap",
                    messageArguments: [instruction.UpgradePath, targetLevel]);
            }

            await ScriptInstructionHandlerSupport.RefreshCoordinateAsync(context, monkeyState, cancellationToken).ConfigureAwait(false);
            if (monkeyState.LastKnownCoordinate is null)
            {
                throw ScriptInstructionHandlerSupport.CreateExecutionException(
                    context,
                    "UpgradeMonkeyCoordinate",
                    $"Target monkey '{monkeyState.ObjectId}' does not have a known runtime coordinate.",
                    messageKey: "Editor.Runtime.Error.TargetCoordinateUnknown",
                    messageArguments: [monkeyState.ObjectId]);
            }

            await UpgradeTowerAsync(
                context,
                instruction,
                monkeyState,
                monkeyState.LastKnownCoordinate.Value,
                upgradePath,
                upgradeHotkey,
                upgradeCount,
                targetLevel,
                shouldSelectMonkey,
                upgradeDetectionEnabled,
                upgradeOperationIntervalMilliseconds,
                cancellationToken).ConfigureAwait(false);
        }

        monkeyState.ProvisionalPlacement = null;
        if (shouldCloseMonkeyPanel)
        {
            await ScriptInstructionHandlerSupport
                .CloseUpgradePanelAsync(context, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private static UpgradePathType ResolveUpgradePath(
        ScriptInstructionExecutionContext context,
        ScriptInstructionDocument instruction,
        bool isHeroTarget)
    {
        if (Enum.TryParse<UpgradePathType>(instruction.UpgradePath, true, out var upgradePath))
        {
            return upgradePath;
        }

        if (isHeroTarget && string.IsNullOrWhiteSpace(instruction.UpgradePath))
        {
            return UpgradePathType.Top;
        }

        throw ScriptInstructionHandlerSupport.CreateExecutionException(
            context,
            "UpgradeMonkeyPath",
            $"Unsupported upgrade path '{instruction.UpgradePath}'.",
            messageKey: "Editor.Runtime.Error.UnsupportedUpgradePath",
            messageArguments: [instruction.UpgradePath]);
    }

    private static async Task UpgradeTowerAsync(
        ScriptInstructionExecutionContext context,
        ScriptInstructionDocument instruction,
        ScriptMonkeyRuntimeState monkeyState,
        WpfPoint targetCoordinate,
        UpgradePathType upgradePath,
        HotkeyBinding upgradeHotkey,
        int upgradeCount,
        int targetLevel,
        bool shouldSelectMonkey,
        bool upgradeDetectionEnabled,
        int upgradeOperationIntervalMilliseconds,
        CancellationToken cancellationToken)
    {
        if (!upgradeDetectionEnabled)
        {
            if (shouldSelectMonkey)
            {
                await ScriptExecutionOperations.CheckpointAsync(
                    context,
                    "UpgradeMonkeySelect",
                    $"Selecting '{monkeyState.ObjectId}' at {ScriptInstructionHandlerSupport.FormatPoint(targetCoordinate)} without upgrade detection.",
                    cancellationToken).ConfigureAwait(false);

                ScriptExecutionOperations.ClickMouseAtScriptCoordinate(context, targetCoordinate, cancellationToken, clickCount: 1);

                await ScriptExecutionOperations.DelayAsync(
                    context,
                    upgradeOperationIntervalMilliseconds,
                    "UpgradeMonkeySelectDelay",
                    cancellationToken).ConfigureAwait(false);
            }

            await ScriptInstructionHandlerSupport.PressHotkeyRepeatedAsync(
                context,
                upgradeHotkey,
                upgradeCount,
                "UpgradeMonkeyPress",
                $"Upgrading '{monkeyState.ObjectId}' without runtime verification.",
                upgradeOperationIntervalMilliseconds,
                cancellationToken).ConfigureAwait(false);

            monkeyState.SetExpectedUpgradeLevel(upgradePath, targetLevel);
            return;
        }

        var panelSnapshot = await ScriptInstructionHandlerSupport.PrepareMonkeyPanelInteractionAsync(
            context,
            targetCoordinate,
            shouldSelectMonkey,
            true,
            upgradeOperationIntervalMilliseconds,
            cancellationToken).ConfigureAwait(false)
            ?? throw ScriptInstructionHandlerSupport.CreateExecutionException(
                context,
                "UpgradeMonkeyPanel",
                "Failed to detect the upgrade panel for the selected monkey.",
                messageKey: "Editor.Runtime.Error.UpgradePanelNotDetected");

        var (currentLevel, gold, _) = await ReadUpgradeLevelAsync(
            context, instruction, panelSnapshot, targetCoordinate, upgradePath, cancellationToken,
            allowHeroRecovery: true).ConfigureAwait(false);
        if (currentLevel >= targetLevel)
        {
            await ScriptExecutionOperations.CheckpointAsync(
                context,
                "UpgradeMonkeySatisfied",
                currentLevel == targetLevel
                    ? $"'{instruction.UpgradePath}' is already at target level {targetLevel} for '{monkeyState.ObjectId}'."
                    : $"'{instruction.UpgradePath}' is already above target level {targetLevel} for '{monkeyState.ObjectId}' (current level {currentLevel}).",
                cancellationToken).ConfigureAwait(false);
            monkeyState.SetExpectedUpgradeLevel(upgradePath, targetLevel);
            return;
        }

        var experience = context.Experience;
        string UpgradeKey(int level) => $"{context.Step.Index}:{upgradePath}:{level}";
        UpgradeRetryPolicy? CreatePolicy(int level) => experience?.Apply == true
            ? new UpgradeRetryPolicy(experience.EstimateStart(UpgradeKey(level)))
            : null;

        var policy = CreatePolicy(currentLevel);
        int? lastMiss = null;
        const int pressesBeforeReselect = 5;
        if (currentLevel > 0) monkeyState.ProvisionalPlacement = null;
        var recovery = CooperativePlacementRecovery.ForUpgrade(context, targetCoordinate);
        var richMisses = 0;
        var unchangedPresses = 0;
        var deployment = context.Options.Deployment;
        var cooperative = deployment?.Cooperative == true;
        while (currentLevel < targetLevel)
        {
            var pressedAt = DateTimeOffset.MinValue;
            var observationDelay = policy?.NextObservationDelay(gold, upgradeOperationIntervalMilliseconds) ?? 0;
            if (observationDelay > 0)
            {
                await ScriptExecutionOperations.DelayAsync(
                    context, observationDelay, "UpgradeMonkeyObserveGold", cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await ScriptExecutionOperations.CheckpointAsync(
                    context,
                    "UpgradeMonkeyPress",
                    $"Upgrading '{monkeyState.ObjectId}' {instruction.UpgradePath}: current level {currentLevel}, target level {targetLevel}. Sending '{upgradeHotkey.DisplayName}'.",
                    cancellationToken).ConfigureAwait(false);

                ScriptExecutionOperations.PressHotkey(context, upgradeHotkey, cancellationToken);
                pressedAt = DateTimeOffset.UtcNow;

                await ScriptExecutionOperations.DelayAsync(
                    context,
                    upgradeOperationIntervalMilliseconds,
                    "UpgradeMonkeyPressInterval",
                    cancellationToken).ConfigureAwait(false);
            }

            panelSnapshot = await context.RuntimeServices.GameStageState
                .CaptureSnapshotAsync(cancellationToken)
                .ConfigureAwait(false);

            var lostPanel = ScriptInstructionHandlerSupport.ResolveVisibleUpgradePanelSide(panelSnapshot) is null;
            if (lostPanel)
            {
                // Reopening a panel breaks the link between the press and the observed tower.
                experience = null;
                policy = null;
                lastMiss = null;
                // A single missed frame can occur during co-op synchronization. Clicking an
                // already open tower would close its panel, so observe before reselecting.
                panelSnapshot = await ScriptInstructionHandlerSupport.WaitForUpgradePanelVisibleWithoutClickingAsync(
                    context,
                    ScriptInstructionHandlerSupport.MonkeyPanelReuseGraceTimeoutMilliseconds,
                    ScriptInstructionHandlerSupport.MonkeyPanelReuseGracePollIntervalMilliseconds,
                    "upgrade panel recovery",
                    cancellationToken).ConfigureAwait(false)
                    ?? await ScriptInstructionHandlerSupport.WaitForUpgradePanelVisibleAsync(
                        context,
                        targetCoordinate,
                        UpgradePanelDetectionTimeoutMilliseconds,
                        upgradeOperationIntervalMilliseconds,
                        cancellationToken).ConfigureAwait(false);
            }

            var (nextLevel, nextGold, reselected) = await ReadUpgradeLevelAsync(
                context, instruction, panelSnapshot, targetCoordinate, upgradePath, cancellationToken).ConfigureAwait(false);
            if (deployment is { Cooperative: true })
            {
                // A successful hotkey verifies this selection. Later presses may simply
                // be waiting for more cash, even across adjacent upgrade instructions.
                if (!lostPanel && !reselected && observationDelay == 0 && nextLevel > currentLevel)
                    deployment.CurrentPanelUpgradeConfirmed = true;

                if (deployment.CurrentPanelUpgradeConfirmed || lostPanel || reselected || nextLevel != currentLevel)
                    unchangedPresses = 0;
                else if (observationDelay == 0)
                    unchangedPresses++;
            }

            if (recovery is not null)
            {
                if (nextLevel > 0) monkeyState.ProvisionalPlacement = null;
                richMisses = unchangedPresses > 0 && recovery.HasEvidence(panelSnapshot, pressedAt, closed: false)
                    ? richMisses + 1 : 0;
            }

            if (cooperative && unchangedPresses >= pressesBeforeReselect &&
                panelSnapshot is { IsInLevel: true, IsPlacingMonkey: false } &&
                !(panelSnapshot.ValidUntil <= DateTimeOffset.UtcNow))
            {
                // A readable panel can belong to a nearby teammate's tower. Break the
                // selection and confirm closure before targeting the runtime point again.
                var closedAfter = await CloseAndVerifyPanelAsync(context, cancellationToken).ConfigureAwait(false);
                // Two full unsuccessful batches, separated by the normal verified reselection.
                if (recovery is not null && richMisses >= 2 * pressesBeforeReselect)
                {
                    await recovery.TryOnceAsync(cancellationToken).ConfigureAwait(false);
                    recovery = null;
                }
                panelSnapshot = await ScriptInstructionHandlerSupport.WaitForUpgradePanelVisibleAsync(
                    context, targetCoordinate, UpgradePanelDetectionTimeoutMilliseconds,
                    upgradeOperationIntervalMilliseconds, cancellationToken).ConfigureAwait(false);
                (nextLevel, nextGold, _) = await ReadUpgradeLevelAsync(
                    context, instruction, panelSnapshot, targetCoordinate, upgradePath, cancellationToken).ConfigureAwait(false);
                if (recovery is not null)
                {
                    if (nextLevel > 0) monkeyState.ProvisionalPlacement = null;
                    if (!recovery.HasEvidence(panelSnapshot, closedAfter, closed: false)) richMisses = 0;
                }
                unchangedPresses = 0;
                reselected = true;
            }
            if (reselected)
            {
                experience = null;
                policy = null;
                lastMiss = null;
            }
            if (gold is null || nextGold is null || nextGold < 0)
            {
                lastMiss = null;
            }

            if (experience is not null && observationDelay == 0 && gold is > 0 && nextGold is >= 0)
            {
                if (nextLevel == currentLevel + 1 && nextGold < gold)
                {
                    experience.RecordUpgrade(UpgradeKey(currentLevel), lastMiss, gold.Value);
                }
                else if (nextLevel == currentLevel)
                {
                    lastMiss = nextGold >= gold ? gold : null;
                }
            }

            if (nextLevel != currentLevel)
            {
                lastMiss = null;
                policy = nextLevel < targetLevel ? CreatePolicy(nextLevel) : null;
            }

            (currentLevel, gold) = (nextLevel, nextGold);
        }

        await ScriptExecutionOperations.CheckpointAsync(
            context,
            "UpgradeMonkeySucceeded",
            $"'{instruction.UpgradePath}' reached level {targetLevel} for '{monkeyState.ObjectId}'.",
            cancellationToken).ConfigureAwait(false);
        monkeyState.SetExpectedUpgradeLevel(upgradePath, targetLevel);
    }

    private static async Task<DateTimeOffset> CloseAndVerifyPanelAsync(
        ScriptInstructionExecutionContext context, CancellationToken cancellationToken)
    {
        await ScriptInstructionHandlerSupport.CloseUpgradePanelAsync(context, cancellationToken).ConfigureAwait(false);
        var closedAfter = DateTimeOffset.UtcNow;
        await ScriptExecutionOperations.WaitUntilAsync(context, new ScriptWaitOptions
        {
            TimeoutMilliseconds = 10000, PollIntervalMilliseconds = 100,
            Description = "multiplayer panel closed before reselection"
        }, async token =>
        {
            var frame = await context.RuntimeServices.GameStageState.CaptureSnapshotAsync(token).ConfigureAwait(false);
            return frame is { IsInLevel: true, IsPlacingMonkey: false,
                       LeftUpgradePanel.IsVisible: false, RightUpgradePanel.IsVisible: false } &&
                   frame.CapturedAt > closedAfter && !(frame.ValidUntil <= DateTimeOffset.UtcNow);
        }, cancellationToken).ConfigureAwait(false);
        return closedAfter;
    }

    private static async Task<(int Level, int? Gold, bool Reselected)> ReadUpgradeLevelAsync(
        ScriptInstructionExecutionContext context,
        ScriptInstructionDocument instruction,
        GameStageStateSnapshot? panelSnapshot,
        WpfPoint targetCoordinate,
        UpgradePathType upgradePath,
        CancellationToken cancellationToken,
        bool allowHeroRecovery = false)
    {
        const int maxRetries = 10;
        const int retryIntervalMilliseconds = 100;
        const int maxReselections = 2;
        var cooperative = context.Options.Deployment is { Cooperative: true };
        var reselections = 0;
        var sawHero = false;
        var previousSelection = DateTimeOffset.MinValue;

        for (var attempt = 0; ; attempt++)
        {
            var panelSide = ScriptInstructionHandlerSupport.ResolveVisibleUpgradePanelSide(panelSnapshot);
            var panel = panelSide == UpgradePanelSide.Right ? panelSnapshot?.RightUpgradePanel : panelSnapshot?.LeftUpgradePanel;
            var ready = panelSnapshot is { IsPlacingMonkey: not true, IsInLevel: not false } &&
                        panelSnapshot.CapturedAt > previousSelection;
            if (ready && panelSnapshot is not null && panelSide.HasValue && panel?.IsHeroPanel == false &&
                ScriptInstructionHandlerSupport.GetUpgradeLevel(panelSnapshot, panelSide.Value, upgradePath) is int level)
            {
                if (context.Deployment is { RecheckingUpgrade: true } retry &&
                    (panel is not { TopPathLevel: int t, MiddlePathLevel: int m, BottomPathLevel: int b } ||
                     !retry.MatchesRetryLevels(new(t, m, b))))
                    throw new InvalidOperationException("Cannot verify resumed tower levels.");
                if (panel is { TopPathLevel: int top, MiddlePathLevel: int middle, BottomPathLevel: int bottom })
                    context.Deployment?.Observe(context.Step.Instruction.TargetMonkeyBindingId, new(top, middle, bottom));
                return (level, panelSnapshot.IsInLevel == true ? panelSnapshot.Gold : null, reselections > 0);
            }

            if (attempt == maxRetries)
            {
                // Co-op placement may still be synchronizing when the first click selects a nearby hero.
                // Never toggle a normal panel just because one route is temporarily unreadable.
                var wrongPanel = panel is { IsVisible: true } &&
                    (panel.IsHeroPanel || panel is { TopPathLevel: null, MiddlePathLevel: null, BottomPathLevel: null });
                // The first reselect may only dismiss the hero panel. A missing observation is not a closed panel.
                var closedAfterReselect = reselections > 0 &&
                    panelSnapshot is { LeftUpgradePanel.IsVisible: false, RightUpgradePanel.IsVisible: false };
                var heroVisible = cooperative && allowHeroRecovery && ready && panelSnapshot is { IsInLevel: true, IsPlacingMonkey: false } &&
                    !(panelSnapshot.ValidUntil <= DateTimeOffset.UtcNow) && panel is { IsVisible: true, IsHeroPanel: true };
                if (cooperative && ready && panelSnapshot is { IsInLevel: true, IsPlacingMonkey: false } &&
                    reselections < maxReselections && (wrongPanel || closedAfterReselect))
                {
                    sawHero |= heroVisible;
                    await ScriptExecutionOperations.CheckpointAsync(
                        context, "UpgradeMonkeySelectRetry",
                        $"No tower paths detected. Selecting {ScriptInstructionHandlerSupport.FormatPoint(targetCoordinate)} again.",
                        cancellationToken).ConfigureAwait(false);
                    ScriptExecutionOperations.ClickMouseAtScriptCoordinate(context, targetCoordinate, cancellationToken, clickCount: 1);
                    if (context.Options.Deployment is { } run) run.CurrentPanelUpgradeConfirmed = false;
                    previousSelection = panelSnapshot.CapturedAt;
                    reselections++;
                    attempt = 0;
                }
                else if (reselections == maxReselections && sawHero && heroVisible &&
                         CooperativePlacementRecovery.ForRepeatedHero(context, targetCoordinate) is { } recovery)
                {
                    // A reselect may have merely closed the hero panel. Only a second
                    // positive hero observation after exhausting both clicks permits a preview.
                    await CloseAndVerifyPanelAsync(context, cancellationToken).ConfigureAwait(false);
                    if (!await recovery.TryOnceAsync(cancellationToken).ConfigureAwait(false))
                        throw ScriptInstructionHandlerSupport.CreateExecutionException(
                            context, "UpgradeMonkeyPanel", "Failed to detect the upgrade panel for the selected monkey.",
                            messageKey: "Editor.Runtime.Error.UpgradePanelNotDetected");

                    panelSnapshot = await ScriptInstructionHandlerSupport.WaitForUpgradePanelVisibleAsync(
                        context, targetCoordinate, 5000, DefaultUpgradeOperationIntervalMilliseconds,
                        cancellationToken).ConfigureAwait(false);
                    allowHeroRecovery = false;
                    attempt = -1;
                    continue;
                }
                else
                {
                    if (!panelSide.HasValue)
                    {
                        throw ScriptInstructionHandlerSupport.CreateExecutionException(
                            context,
                            "UpgradeMonkeyPanel",
                            "Failed to detect the upgrade panel for the selected monkey.",
                            messageKey: "Editor.Runtime.Error.UpgradePanelNotDetected");
                    }

                    throw ScriptInstructionHandlerSupport.CreateExecutionException(
                        context,
                        "UpgradeMonkeyPanel",
                        $"Failed to read the current '{instruction.UpgradePath}' path level.",
                        messageKey: "Editor.Runtime.Error.UpgradeLevelUnreadable",
                        messageArguments: [instruction.UpgradePath]);
                }
            }

            await ScriptExecutionOperations.DelayAsync(
                context, retryIntervalMilliseconds, "UpgradeMonkeyLevelReadRetry", cancellationToken).ConfigureAwait(false);
            panelSnapshot = await context.RuntimeServices.GameStageState
                .CaptureSnapshotAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}
