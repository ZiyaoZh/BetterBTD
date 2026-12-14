using System.Windows;
using BetterBTD.Models.ScriptExecution;

namespace BetterBTD.Core.ScriptExecution;

internal readonly record struct PlacementOffset(int X, int Y);
internal readonly record struct GoldRange(int LastMiss, int Success);

internal sealed class ScriptExperienceData
{
    public int Version { get; init; } = 1;
    public Dictionary<int, PlacementOffset> Positions { get; init; } = [];
    public Dictionary<string, List<GoldRange>> Upgrades { get; init; } = [];
}

internal sealed class ScriptExperienceSession(ScriptExperienceMode mode, ScriptExperienceData data)
{
    internal const int HistoryLimit = 20;
    public ScriptExperienceData Data => data;
    public bool Dirty { get; private set; }
    public bool Apply => mode == ScriptExperienceMode.Apply;

    public IEnumerable<Point> OrderPositions(int step, Point origin, IEnumerable<Point> candidates)
    {
        if (!Apply || !data.Positions.TryGetValue(step, out var offset))
        {
            return candidates;
        }

        var preferred = new Point(origin.X + offset.X, origin.Y + offset.Y);
        if (!candidates.Contains(preferred))
        {
            return candidates;
        }

        ScriptExecutionRuntimeDiagnostics.Info(ScriptExecutionRuntimeLogCategory.Action,
            $"Trying learned placement offset ({offset.X}, {offset.Y}) for step {step + 1}.");
        return candidates.Where(point => point != preferred).Prepend(preferred);
    }

    public void RecordPosition(int step, Point origin, Point actual)
    {
        // The most recent verified position supersedes any failed preference.
        if (origin == actual)
        {
            Dirty |= data.Positions.Remove(step);
            return;
        }

        data.Positions[step] = new PlacementOffset((int)Math.Round(actual.X - origin.X), (int)Math.Round(actual.Y - origin.Y));
        Dirty = true;
    }

    public void RecordUpgrade(string key, int? lastMiss, int success)
    {
        if (!data.Upgrades.TryGetValue(key, out var history))
        {
            if (lastMiss is not > 0 || lastMiss >= success)
            {
                return;
            }

            history = [];
            data.Upgrades.Add(key, history);
        }

        // A cheap success invalidates older, higher lower bounds. A rich first
        // attempt is only an upper bound and cannot train the price by itself.
        Dirty |= history.RemoveAll(sample => sample.LastMiss >= success) > 0;
        if (lastMiss is > 0 && lastMiss < success)
        {
            Dirty = true;
            history.Add(new GoldRange(lastMiss.Value, success));
            if (history.Count > HistoryLimit)
            {
                history.RemoveAt(0);
            }
        }
    }

    public int? EstimateStart(string key)
    {
        if (!Apply || !data.Upgrades.TryGetValue(key, out var history) || history.Count < 3)
        {
            return null;
        }

        var recent = history.TakeLast(5).ToArray();
        var lower = recent.Select(sample => sample.LastMiss).Order().ElementAt(recent.Length / 2);
        var upper = recent.Min(sample => sample.Success);
        // Require three narrow, consistent brackets and leave a margin for income bursts.
        if (lower >= upper || recent.Count(sample => sample.LastMiss >= upper * 0.85 && sample.LastMiss < upper) < 3)
        {
            return null;
        }

        var start = (int)(lower * 0.95);
        ScriptExecutionRuntimeDiagnostics.Info(ScriptExecutionRuntimeLogCategory.Action,
            $"Learned upgrade {key} | range={lower}..{upper} | resume regular attempts at {start}.");
        return start;
    }
}

// One instance per tower level. Never delay confirmation of an input already sent.
internal sealed class UpgradeRetryPolicy(int? startGold)
{
    private const int MaxObservationIntervalMs = 400;
    private const int NearObservationIntervalMs = 200;
    private int _misses;
    private int _polls;
    private int? _previousGold;
    private bool _fallback;

    public int NextObservationDelay(int? gold, int interval)
    {
        if (gold is null || gold < 0 || interval >= MaxObservationIntervalMs || _fallback)
        {
            _fallback = true;
            return 0;
        }

        if (startGold is int threshold)
        {
            if (gold >= threshold || gold <= _previousGold)
            {
                _fallback = true;
                return 0;
            }

            _previousGold = gold;
            if (++_polls <= 2)
            {
                return Math.Max(interval, gold < threshold * 0.75 ? MaxObservationIntervalMs : NearObservationIntervalMs);
            }

            _polls = 0;
            return 0;
        }

        // Cold start: back off only after repeated unchanged readings.
        if (_polls != 0)
        {
            _polls = 0;
            return 0;
        }

        _misses = gold == _previousGold ? _misses + 1 : 0;
        _previousGold = gold;
        if (_misses < 3)
        {
            return 0;
        }

        _polls = 1;
        return Math.Min(NearObservationIntervalMs, MaxObservationIntervalMs - interval);
    }
}
