using BetterBTD.Models.ScriptEditor;
using BetterBTD.Models.ScriptExecution;
using WpfPoint = System.Windows.Point;

namespace BetterBTD.Core.ScriptExecution.Handlers;

// Only for a detected placement that appeared to succeed. A detected failure
// already has its own search/yield path and must never enter this one.
internal sealed class CooperativePlacementRecovery(
    ScriptInstructionExecutionContext context, ScriptMonkeyRuntimeState tower, WpfPoint point, int? upper)
{
    private long _sequence;
    private DateTimeOffset _lastCapture;

    public static CooperativePlacementRecovery? ForUpgrade(ScriptInstructionExecutionContext context, WpfPoint point)
    {
        var instruction = context.Step.Instruction;
        if (context.SoloUpgradeBounds is not { Count: > 0 } bounds ||
            !Enum.TryParse<UpgradePathType>(instruction.UpgradePath, true, out var path) ||
            !bounds.TryGetValue($"{context.Step.Index}:{path}:0", out var upper))
            return null;

        return Create(context, point, upper);
    }

    public static CooperativePlacementRecovery? ForRepeatedHero(
        ScriptInstructionExecutionContext context, WpfPoint point) => Create(context, point, null);

    private static CooperativePlacementRecovery? Create(
        ScriptInstructionExecutionContext context, WpfPoint point, int? upper)
    {
        var instruction = context.Step.Instruction;
        if (context.Options.Deployment is not { Cooperative: true } ||
            context.Step.CommandType != ScriptCommandType.UpgradeMonkey || instruction.UpgradeDetectionEnabled == false ||
            !context.State.TryGetMonkeyState(instruction.TargetMonkeyBindingId, out var tower) ||
            tower.ProvisionalPlacement != point || tower.ExpectedUpgradeLevels != ScriptUpgradeLevelState.Empty)
            return null;

        return new(context, tower, point, upper);
    }

    public bool HasEvidence(GameStageStateSnapshot? frame, DateTimeOffset after, bool closed)
    {
        if (tower.ProvisionalPlacement != point ||
            frame is not { IsInLevel: true, IsPlacingMonkey: false, Gold: int gold } ||
            frame.ValidUntil <= DateTimeOffset.UtcNow || frame.CapturedAt <= after ||
            frame.CapturedAt <= _lastCapture || frame.SourceFrameSequence > 0 && frame.SourceFrameSequence <= _sequence)
            return false;

        _lastCapture = frame.CapturedAt;
        _sequence = frame.SourceFrameSequence;
        if (upper is null) return closed && IsClosed(frame);
        if (gold <= upper.Value * 1.5) return false;
        if (closed) return IsClosed(frame);

        var panel = frame.LeftUpgradePanel.IsVisible == true ? frame.LeftUpgradePanel : frame.RightUpgradePanel;
        return panel is { IsVisible: true, IsHeroPanel: false, TopPathLevel: 0, MiddlePathLevel: 0, BottomPathLevel: 0 };
    }

    private static bool IsClosed(GameStageStateSnapshot frame) =>
        frame is { LeftUpgradePanel.IsVisible: false, RightUpgradePanel.IsVisible: false };

    public async Task<bool> TryOnceAsync(CancellationToken token)
    {
        if (tower.ProvisionalPlacement != point) return false;
        var reason = upper is null ? "Repeated hero selection" : $"Repeated failure above solo range (upper={upper})";
        await ScriptExecutionOperations.CheckpointAsync(context, "UpgradeMonkeyVerifyPlacement",
            $"{reason}. Checking '{tower.BindingId}' at {point}.",
            token).ConfigureAwait(false);
        var click = context.RuntimeServices.Input.PreparePlacementClick(point, token);
        var settled = DateTimeOffset.UtcNow;
        var stage = context.RuntimeServices.GameStageState;
        GameStageStateSnapshot? current;
        do
        {
            current = await stage.CaptureSnapshotAsync(token).ConfigureAwait(false);
            if (current is null || current.CapturedAt > settled) break;
            await ScriptExecutionOperations.DelayAsync(context, 50, "UpgradeMonkeyVerifyFrame", token).ConfigureAwait(false);
        } while (DateTimeOffset.UtcNow - settled < TimeSpan.FromSeconds(1));
        if (!HasEvidence(current, settled, closed: true)) return false;

        // Consume before input. Never offset around an occupied footprint, replay
        // earlier steps, reset levels or count this as a second placement step.
        tower.ProvisionalPlacement = null;
        var hotkey = ScriptExecutionKeyBindingResolver.ResolvePlacementHotkey(tower.SelectionCode);
        ScriptExecutionOperations.PressHotkey(context, hotkey, token);
        var pressed = DateTimeOffset.UtcNow;
        try
        {
            await ScriptExecutionOperations.WaitUntilAsync(context, new ScriptWaitOptions
            {
                TimeoutMilliseconds = 3000, PollIntervalMilliseconds = 100, Description = "cooperative replacement preview"
            }, async ct =>
            {
                var preview = await stage.CaptureSnapshotAsync(ct).ConfigureAwait(false);
                if (preview is not { IsInLevel: true, IsPlacingMonkey: true } || preview.CapturedAt <= pressed ||
                    preview.ValidUntil <= DateTimeOffset.UtcNow ||
                    preview.LeftUpgradePanel.IsVisible == true || preview.RightUpgradePanel.IsVisible == true) return false;
                click(ct);
                return true;
            }, token).ConfigureAwait(false);

            if (await PlaceMonkeyInstructionHandler.WaitForPlacementModeExitAfterClickAsync(
                    context, 75, token, cooperative: true, afterClick: DateTimeOffset.UtcNow).ConfigureAwait(false)) return true;
        }
        catch (ScriptExecutionException ex) when (ScriptInstructionHandlerSupport.IsWaitTimeout(ex))
        {
            // A missing preview authorizes no click. Verify safe exit before returning to selection.
            ScriptExecutionRuntimeDiagnostics.Warning(ScriptExecutionRuntimeLogCategory.Action,
                $"No confirmed replacement preview for '{tower.BindingId}'.");
        }

        await ScriptInstructionHandlerSupport.CancelPlacementModeIfActiveAsync(context, token).ConfigureAwait(false);
        var cancelled = DateTimeOffset.UtcNow;
        await ScriptExecutionOperations.WaitUntilAsync(context, new ScriptWaitOptions
        {
            TimeoutMilliseconds = 3000, PollIntervalMilliseconds = 100, Description = "cooperative replacement cancelled"
        }, async ct =>
        {
            var frame = await stage.CaptureSnapshotAsync(ct).ConfigureAwait(false);
            return frame is { IsInLevel: true, IsPlacingMonkey: false } && IsClosed(frame) &&
                frame.CapturedAt > cancelled && !(frame.ValidUntil <= DateTimeOffset.UtcNow);
        }, token).ConfigureAwait(false);
        return false;
    }
}
