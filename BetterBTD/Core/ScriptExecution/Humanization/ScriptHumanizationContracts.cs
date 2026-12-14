using BetterBTD.Models.ScriptExecution;
using WpfPoint = System.Windows.Point;

namespace BetterBTD.Core.ScriptExecution.Humanization;

public enum ScriptDelayKind
{
    InstructionInterval,
    OperationDelay,
    PollInterval,
    RetryDelay,
    ExplicitWait,
    SensitiveDelay
}

public enum ScriptClickPrecision
{
    Exact,
    Area
}

public readonly record struct CursorTrajectoryStep(WpfPoint ScreenCoordinate, int DelayMilliseconds);

public interface IScriptHumanizationPolicy
{
    ScriptExecutionHumanizationProfile Profile { get; }

    bool IsEnabled { get; }

    int SampleDelayMilliseconds(int baseMilliseconds, ScriptDelayKind kind);

    int SampleMouseMoveSettleMilliseconds(int baseMilliseconds);

    int SampleClickHoldMilliseconds(int baseMilliseconds);

    int SampleDoubleClickIntervalMilliseconds(int baseMilliseconds);

    int SampleKeyPressHoldMilliseconds(int baseMilliseconds);

    int SampleCombinationSettleMilliseconds(int baseMilliseconds);

    WpfPoint ApplyClickOffset(WpfPoint scriptCoordinate, ScriptClickPrecision precision);

    IReadOnlyList<CursorTrajectoryStep> BuildCursorTrajectory(
        WpfPoint startScreenCoordinate,
        WpfPoint targetScreenCoordinate);
}
