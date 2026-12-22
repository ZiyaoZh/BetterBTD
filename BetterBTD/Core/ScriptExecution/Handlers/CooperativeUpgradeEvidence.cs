using BetterBTD.Models.ScriptEditor;
using BetterBTD.Models.ScriptExecution;

namespace BetterBTD.Core.ScriptExecution.Handlers;

internal sealed class CooperativeUpgradeEvidence(UpgradePathType path, int level, int upper)
{
    private long _sequence;
    private DateTimeOffset _lastCapture;

    public static CooperativeUpgradeEvidence? ForUpgrade(ScriptInstructionExecutionContext context, int? observedLevel = null)
    {
        var instruction = context.Step.Instruction;
        if (context.Options.Deployment is not { Cooperative: true } ||
            context.Step.CommandType != ScriptCommandType.UpgradeMonkey || instruction.UpgradeDetectionEnabled == false ||
            !context.State.TryGetMonkeyState(instruction.TargetMonkeyBindingId, out var tower) ||
            !tower.HasVerifiedPlacement || context.SoloUpgradeBounds is not { Count: > 0 } bounds ||
            !Enum.TryParse<UpgradePathType>(instruction.UpgradePath, true, out var route))
            return null;

        var start = observedLevel ?? tower.GetExpectedUpgradeLevel(route);
        return bounds.TryGetValue($"{context.Step.Index}:{route}:{start}", out var limit)
            ? new(route, start, limit) : null;
    }

    public bool HasEvidence(GameStageStateSnapshot? frame, DateTimeOffset after, bool closed)
    {
        if (frame is not { IsInLevel: true, IsPlacingMonkey: false, Gold: int gold } ||
            frame.ValidUntil <= DateTimeOffset.UtcNow || frame.CapturedAt <= after ||
            frame.CapturedAt <= _lastCapture || frame.SourceFrameSequence > 0 && frame.SourceFrameSequence <= _sequence)
            return false;

        _lastCapture = frame.CapturedAt;
        _sequence = frame.SourceFrameSequence;
        if (gold <= (upper < 1000 ? upper + 500 : upper * 1.5)) return false;
        if (closed) return frame is { LeftUpgradePanel.IsVisible: false, RightUpgradePanel.IsVisible: false };

        var side = ScriptInstructionHandlerSupport.ResolveVisibleUpgradePanelSide(frame);
        var panel = frame.LeftUpgradePanel.IsVisible == true ? frame.LeftUpgradePanel : frame.RightUpgradePanel;
        return side.HasValue && panel is { IsVisible: true, IsHeroPanel: false, TopPathLevel: not null,
            MiddlePathLevel: not null, BottomPathLevel: not null } &&
            ScriptInstructionHandlerSupport.GetUpgradeLevel(frame, side.Value, path) == level;
    }
}
