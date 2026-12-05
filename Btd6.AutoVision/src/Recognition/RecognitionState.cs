internal sealed class RecognitionState
{
    private const long HudGraceMilliseconds = 750;
    private readonly Dictionary<string, (VisualControl Control, long SeenAt)> confirmedHud = new();
    private string? previousId;
    private string? previousPopup;
    private GamePage? lastStablePage;
    private long lastStableAt;
    private VisualControl[] previousControls = [];
    private int matches;
    private long? changedAt;

    public (string Status, Detection? Detection) Observe(Detection? observation, long now)
    {
        if (observation?.Id == "loading")
        {
            Reset();
            changedAt = now;
            return ("正在加载", observation);
        }
        if ((observation is null || previousId != observation.Id) && now - lastStableAt >= 900)
            lastStablePage = null;
        if (observation is { Id: null, Popup: { } popup } && lastStablePage?.Popups.Contains(popup) == true)
            observation = observation with { Id = lastStablePage.Id };
        var controls = previousControls;
        previousControls = observation?.Controls ?? [];
        if (observation is not null && previousId == observation.Id && previousPopup == observation.PopupId)
        {
            matches = Math.Min(matches + 1, 2);
            if (matches == 2)
            {
                lastStablePage = observation.Page;
                lastStableAt = now;
                changedAt = null;
                return ("已识别", observation with { Controls = StabilizeControls(observation.Controls, controls, now) });
            }
        }
        else
        {
            confirmedHud.Clear();
            previousId = observation?.Id;
            previousPopup = observation?.PopupId;
            matches = observation is null ? 0 : 1;
        }
        changedAt ??= now;
        return (now - changedAt < 900 ? "画面切换中" : "未识别", null);
    }

    private VisualControl[] StabilizeControls(VisualControl[] current, VisualControl[] previous, long now)
    {
        // Between rounds the HUD is mostly static. A single disagreement or missed
        // frame should not flash a wrong value or clear a previously confirmed one.
        bool waiting = current.Any(control => control.Label == "开始回合");
        bool sameLayout = waiting && current.Where(IsHudLayoutAnchor).SequenceEqual(previous.Where(IsHudLayoutAnchor));
        if (!sameLayout)
            confirmedHud.Clear();

        List<VisualControl> visible = [];
        foreach (var control in current)
        {
            if (!BattleNumbers.IsValue(control))
            {
                if (previous.Contains(control))
                    visible.Add(control);
                continue;
            }

            if (!sameLayout)
            {
                if (previous.Any(value => value.Label == control.Label))
                    visible.Add(control);
                continue;
            }

            if (confirmedHud.TryGetValue(control.Label, out var confirmed) && confirmed.Control.State == control.State ||
                previous.Any(value => value.Label == control.Label && value.State == control.State))
                confirmedHud[control.Label] = (control, now);
        }

        foreach (var (control, seenAt) in confirmedHud.Values)
        {
            if (now - seenAt <= HudGraceMilliseconds)
                visible.Add(control);
        }
        return [.. visible];
    }

    private static bool IsHudLayoutAnchor(VisualControl control) =>
        control.Label is "开始回合" or "暂停" or "上路升级" or "英雄等级";

    public void Reset()
    {
        previousId = null;
        previousPopup = null;
        lastStablePage = null;
        confirmedHud.Clear();
        previousControls = [];
        matches = 0;
        changedAt = null;
    }
}
