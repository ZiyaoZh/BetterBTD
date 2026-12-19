internal enum NavigationDestination { Home, Maps, Play, Page }
internal sealed record NavigationGoal(NavigationDestination Destination, string? Map = null,
    MapTier? Tier = null, Difficulty? Difficulty = null, ModeButton? Mode = null,
    NavigationDestination? AfterResult = null, bool Overwrite = false, string? Screen = null);
internal sealed record NavigationStep(ObservedControl Target, PageEdge? Edge = null)
{
    public string Label => Target.Label;
    public Area Bounds => Target.Bounds;
}
internal sealed record NavigationDecision(NavigationStep? Step = null, string? Completed = null,
    string? Waiting = null, bool WaitForPlayer = false);

internal sealed class NavigationPlanner(NavigationGoal goal)
{
    private readonly NavigationGraph graph = NavigationGraph.Solo;
    private bool mapSelected;
    private bool launching;
    private bool waitForResult = goal.Destination != NavigationDestination.Play && goal.AfterResult != null;
    private bool returningAfterResult;
    private long? firstBattleFrame;
    private readonly HashSet<string> visitedMapGrids = [];
    private bool alignMapList = true;
    private string? previousScreen;
    private string? origin;
    private string? pendingGrid;
    private string? lastGrid;

    public bool IsWaitingForResult => waitForResult;
    public void FrameUnconfirmed() => firstBattleFrame = null;

    public NavigationDecision Next(Detection screen, long now)
    {
        if (screen.Popup is { } popup)
            return HandlePopup(screen, popup);
        if (screen.Page?.FixedAction is { } fixedAction)
        {
            firstBattleFrame = null;
            if (screen.Page is RewardPage reward)
            {
                if (screen.Find(reward.Ok) is { CanClick: true } ok)
                    return new(new(ok));
                if (screen.Find(reward.SkipAll) is { CanClick: true } skip)
                    return new(new(skip));
            }
            return Bind(screen, fixedAction);
        }
        if (screen.Id != previousScreen && screen.Id != "loading")
        {
            origin = previousScreen;
            previousScreen = screen.Id;
        }
        var page = screen.Page;
        if (goal.Screen == screen.Id)
            return new(Completed: $"已到达{screen.Name}");
        if (screen.Id == "loading" || page is null)
            return new(Waiting: "等待可识别的游戏页面");
        if (page is not BattlePage)
            firstBattleFrame = null;
        bool result = page is VictoryStatsPage or VictoryRewardsPage or GameOverStatsPage or DefeatPage or MapReviewPage;
        if (launching && (page is BattlePage || result))
        {
            if (!result && now - (firstBattleFrame ??= now) < 1400)
                return new(Waiting: "确认单人对局已入场");
            if (goal.AfterResult is null)
                return new(Completed: $"已进入 {goal.Map} · {goal.Mode!.Label}");
            launching = false;
            waitForResult = true;
        }
        if (waitForResult)
        {
            if (!result && page is not (HomePage or MapsPage))
                return new(Waiting: "等待单人对局结算");
            waitForResult = false;
            returningAfterResult = true;
        }
        var destination = returningAfterResult ? goal.AfterResult!.Value : goal.Destination;
        if (page is HomePage or MapsPage)
        {
            mapSelected = false;
            launching = false;
        }
        if (destination == NavigationDestination.Play)
        {
            if (page is MapsPage maps)
                return SelectMap(screen, maps);
            if (mapSelected && page is DifficultyPage difficulty)
                return Action(screen, difficulty.Options.Single(option => option.Option == goal.Difficulty).Id);
            if (mapSelected && page is ModePage mode && mode.Difficulty == goal.Difficulty)
                return Action(screen, goal.Mode!.Id);
        }
        var target = goal.Screen ?? (destination == NavigationDestination.Home ? "home" : "maps");
        if (screen.Id == target)
            return new(Completed: $"已到达{screen.Name}");
        var edge = graph.Route(screen, target, goal.Screen is not null, origin);
        if (page is MapsPage search && (edge is null || edge.Control == search.Back) && SearchOpen(screen, search))
            return CloseSearch(screen, search);
        if (edge is null && page is BattlePage battle)
        {
            foreach (var control in new[] { battle.CancelPlacement, battle.ReturnToTowers })
                if (screen.Find(control)?.CanClick == true)
                    return Action(screen, control.Id);
        }
        return edge is null ? new(Waiting: $"等待通往 {target} 的可用控件") : Bind(screen, edge);
    }

    private NavigationDecision HandlePopup(Detection screen, GamePopup popup)
    {
        firstBattleFrame = null;
        if (popup == GamePopups.NetworkError)
            return new(Waiting: $"请处理{screen.Name}", WaitForPlayer: true);
        if (screen.Page is null)
            return new(Waiting: $"请处理{screen.Name}（所属页面待确认）", WaitForPlayer: true);
        var actions = graph.PopupActions.Where(edge => edge.From == screen.Id && edge.PopupId == popup.Id);
        if (popup == GamePopups.Overwrite && launching)
        {
            if (!goal.Overwrite)
                throw new InvalidOperationException("目标地图已有存档，覆盖需要 --overwrite。");
            return Bind(screen, actions.Single(edge => edge.Control.Id == "confirm"));
        }
        var recovery = actions.SingleOrDefault(edge => edge.Use == EdgeUse.Recovery);
        return recovery is null ? new(Waiting: $"请处理{screen.Name}", WaitForPlayer: true) : Bind(screen, recovery);
    }

    private NavigationDecision SelectMap(Detection screen, MapsPage page)
    {
        if (screen.Find(page.Card, goal.Map) is not null)
            return Action(screen, page.Card.Id, goal.Map);
        if (SearchOpen(screen, page))
            return CloseSearch(screen, page);
        var cards = page.Observe(screen).Where(c => c.Definition == page.Card).ToArray();
        if (cards.FirstOrDefault()?.Value is not MapProgress progress)
            return new(Waiting: "等待读取地图卡");
        if (!string.Equals(progress.Tier, goal.Tier.ToString(), StringComparison.OrdinalIgnoreCase))
            return Action(screen, page.Tiers.Single(tier => tier.Option == goal.Tier).Id);
        // Changing categories returns to the first page, including when navigation starts mid-list.
        if (alignMapList)
        {
            var other = goal.Tier == MapTier.Beginner ? MapTier.Intermediate : MapTier.Beginner;
            return Action(screen, page.Tiers.Single(tier => tier.Option == other).Id);
        }
        string grid = string.Join("|", cards.Select(card => card.InstanceId));
        if (grid != lastGrid && visitedMapGrids.Contains(grid))
            throw new InvalidOperationException($"已浏览目标分类，未找到 {goal.Map}。");
        pendingGrid = grid;
        return Action(screen, page.NextPage.Id);
    }

    private static bool SearchOpen(Detection screen, MapsPage maps) =>
        screen.Find(maps.CloseSearch) is not null || screen.Find(maps.SearchQuery) is not null;

    private NavigationDecision CloseSearch(Detection screen, MapsPage maps)
    {
        if (screen.Find(maps.CloseSearch)?.CanClick == true)
            return Action(screen, maps.CloseSearch.Id);
        // Older layouts close the input with Back before Back can leave the map picker.
        var back = graph.Action(maps.Id, maps.Back.Id);
        return Bind(screen, back with { Oracle = maps.Id, OtherLandings = [back.Oracle] });
    }

    public void Applied(NavigationStep step)
    {
        if (step.Target.Definition is ChoiceButton<MapTier> tier && tier.Option == goal.Tier)
            alignMapList = false;
        if (step.Target.Definition == GamePages.Maps.Card)
        {
            mapSelected = true;
            alignMapList = true;
            visitedMapGrids.Clear();
            lastGrid = null;
        }
        if (step.Target.Definition == GamePages.Maps.NextPage && pendingGrid is not null)
        {
            visitedMapGrids.Add(pendingGrid);
            lastGrid = pendingGrid;
        }
        if (step.Target.Definition is ModeButton)
            launching = true;
    }

    private NavigationDecision Action(Detection current, string control, string? instance = null) =>
        Bind(current, graph.Action(current.Page!.Id, control), instance);

    private NavigationDecision Bind(Detection current, PageEdge edge, string? instance = null)
    {
        edge = edge.FromOrigin(origin);
        return Bind(current, edge.Control, instance, edge);
    }

    private static NavigationDecision Bind(Detection current, GameControl control, string? instance = null,
        PageEdge? edge = null)
    {
        var observed = current.Find(control, instance);
        if (observed?.Availability == ControlAvailability.Locked)
            throw new InvalidOperationException($"{observed.Label} 尚未解锁。");
        return observed?.CanClick == true ? new(new(observed, edge))
            : new(Waiting: $"等待{current.Name}上的{control.Label}");
    }
}
