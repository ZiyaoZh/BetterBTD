namespace Btd6.AutoVision;

public sealed record VisionDecision(VisionControl? Target, string? Completed, string? Waiting, bool WaitForPlayer);

/// <summary>Computes one step for a stable snapshot. The caller owns input and its lease.</summary>
public sealed class VisionNavigator
{
    private readonly NavigationPlanner planner;
    private NavigationStep? pending;

    private VisionNavigator(NavigationGoal goal) => planner = new NavigationPlanner(goal);

    public static VisionNavigator ToPage(string pageId)
    {
        if (GamePages.Find(pageId)?.NavigationRole != NavigationRole.GraphNode)
            throw new ArgumentException("Unknown navigation page.", nameof(pageId));
        return new(new NavigationGoal(NavigationDestination.Page, Screen: pageId));
    }

    public static VisionNavigator ToBattle(string mapName, string mapTier, string difficulty, string mode,
        bool overwriteSave = false)
    {
        if (!Enum.TryParse<MapTier>(mapTier, true, out var tier) || !Enum.IsDefined(tier))
            throw new ArgumentException("Unknown map tier.", nameof(mapTier));
        var modePage = GamePages.Modes.SingleOrDefault(page => page.Id == difficulty)
            ?? throw new ArgumentException("Unknown difficulty.", nameof(difficulty));
        var button = modePage.Options.SingleOrDefault(option => option.Id == mode)
            ?? throw new ArgumentException("Unknown mode for difficulty.", nameof(mode));
        return new(new NavigationGoal(NavigationDestination.Play, mapName, tier, modePage.Difficulty,
            button, Overwrite: overwriteSave));
    }

    public VisionDecision Next(VisionSnapshot snapshot, long timestampMilliseconds)
    {
        pending = null;
        if (snapshot.StableDetection is not { } detection)
        {
            planner.FrameUnconfirmed();
            return new(null, null, "等待稳定画面", false);
        }
        var decision = planner.Next(detection, timestampMilliseconds);
        pending = decision.Step;
        var target = pending is null ? null : snapshot.Controls.First(control =>
            control.Id == pending.Target.Definition.Id && control.InstanceId == pending.Target.InstanceId);
        return new(target, decision.Completed, decision.Waiting, decision.WaitForPlayer);
    }

    /// <summary>Call after successful input delivery, before observing the subsequent frame.</summary>
    public void Applied()
    {
        if (pending is null)
            throw new InvalidOperationException("No pending navigation step.");
        planner.Applied(pending);
        pending = null;
    }
}
