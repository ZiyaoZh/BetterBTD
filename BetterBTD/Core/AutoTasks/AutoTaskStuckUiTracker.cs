using BetterBTD.Models.AutoTasks;

namespace BetterBTD.Core.AutoTasks;

internal sealed class AutoTaskStuckUiTracker
{
    private readonly TimeSpan _timeout;
    private Observation? _baseline;

    public AutoTaskStuckUiTracker(TimeSpan timeout)
    {
        _timeout = timeout < TimeSpan.Zero ? TimeSpan.Zero : timeout;
    }

    public bool Observe(
        GameUiSnapshot snapshot,
        AutoTaskPhase phase,
        int completedStageCount,
        int scanProgress = 0,
        bool allowInLevelExemption = true)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        if (allowInLevelExemption && snapshot.State == GameUiStateId.InLevel)
        {
            Reset();
            return false;
        }

        var current = new Observation(
            snapshot.State,
            phase,
            completedStageCount,
            scanProgress,
            GetObservedControlsHash(snapshot),
            snapshot.CapturedAt);

        if (_baseline is null || !IsSameInterface(_baseline.Value, current) ||
            current.CapturedAt < _baseline.Value.CapturedAt)
        {
            _baseline = current;
            return false;
        }

        return current.CapturedAt - _baseline.Value.CapturedAt >= _timeout;
    }

    private static int? GetObservedControlsHash(GameUiSnapshot snapshot)
    {
        if (snapshot.Vision is not { } vision) return null;

        var hash = new HashCode();
        hash.Add(vision.PageId);
        hash.Add(vision.PopupId);
        foreach (var control in vision.Controls)
        {
            hash.Add(control.Id);
            hash.Add(control.InstanceId);
            hash.Add(control.Availability);
            hash.Add(control.Value.ToString());
        }
        return hash.ToHashCode();
    }

    public void Reset()
    {
        _baseline = null;
    }

    private bool IsSameInterface(Observation baseline, Observation current)
    {
        return baseline.State == current.State &&
               baseline.Phase == current.Phase &&
               baseline.CompletedStageCount == current.CompletedStageCount &&
               baseline.ScanProgress == current.ScanProgress &&
               baseline.ObservedControlsHash == current.ObservedControlsHash;
    }

    private readonly record struct Observation(
        GameUiStateId State,
        AutoTaskPhase Phase,
        int CompletedStageCount,
        int ScanProgress,
        int? ObservedControlsHash,
        DateTimeOffset CapturedAt);
}
