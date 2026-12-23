internal enum EdgeUse { Route, GoalAction, Recovery, Manual }

// Oracle is the usual settled screen. Other landings require a fresh observation.
internal sealed record PageEdge(string From, GameControl Control, string Oracle,
    EdgeUse Use, string[] OtherLandings)
{
    public string? PopupId { get; init; }
    public string[] Interruptions { get; init; } = [];
    public string[] Via { get; init; } = [];
    public bool ReturnsToOrigin { get; init; }

    public PageEdge FromOrigin(string? origin) =>
        ReturnsToOrigin && origin is not null && OtherLandings.Contains(origin)
            ? this with { Oracle = origin, OtherLandings = [Oracle, .. OtherLandings.Where(id => id != origin)] }
            : this;
}

internal sealed record PageEvent(string From, string Trigger, string To);

internal sealed class NavigationGraph
{
    public static NavigationGraph Solo { get; } = new();
    private readonly Dictionary<(string, string), PageEdge> edges = [];
    public IEnumerable<PageEdge> Edges => edges.Values;
    private readonly List<PageEdge> popupActions = [];
    public IReadOnlyList<PageEdge> PopupActions => popupActions;
    public List<(string Page, string Trigger, string Popup)> PopupEvents { get; } = [];
    public List<PageEvent> Events { get; } = [];

    private NavigationGraph()
    {
        DefineEntry();
        DefineMultiplayer();
        DefineMapSelection();
        DefineBattle();
        DefineResults();
        DefinePrompts();
        DefineEvents();
    }

    private void DefineEntry()
    {
        ViaLoading(Edge("welcome", "start", "home"));
        Edge("home", "monkeys", "monkey_inventory", EdgeUse.GoalAction);
        Edge("monkey_inventory", "back", "home");
        Edge("monkey_inventory", "category", "monkey_inventory", EdgeUse.GoalAction);
        Edge("monkey_inventory", "tower", "monkey_upgrades", EdgeUse.GoalAction);
        Edge("monkey_upgrades", "back", "monkey_inventory");
        Opens(Edge("monkey_upgrades", "unlockUpgrade", "monkey_upgrades", EdgeUse.Manual), "insufficient_xp");
        Edge("home", "play", "maps");
        Edge("home", "messages", "mail", EdgeUse.GoalAction);
        Edge("mail", "back", "home");
        Edge("home", "race", "event_race", EdgeUse.GoalAction);
        Edge("event_race", "back", "home");
        Edge("home", "collection", "collection_event", EdgeUse.GoalAction);
        Edge("collection_event", "play", "maps", EdgeUse.GoalAction);
        Edge("collection_event", "back", "home");
        Edge("collection_event", "collect", "collection_cards", EdgeUse.GoalAction);
        Edge("collection_cards", "card", "collection_cards", EdgeUse.GoalAction);
        Edge("collection_cards", "continue", "collection_event");
        ViaLoading(Edge("event_race", "start", "battle", EdgeUse.GoalAction) with { Interruptions = ["race_intro"] });
        Edge("home", "tv", "bloons_tube", EdgeUse.GoalAction);
        Edge("bloons_tube", "close", "home");
        Opens(Edge("home", "exit", "home", EdgeUse.Manual), "exit_game_confirm");
    }

    private void DefineMultiplayer()
    {
        Edge("home", "coop", "social", EdgeUse.GoalAction);
        Edge("social", "back", "home");
        Edge("social", "create", "coop_lobby", EdgeUse.Manual);
        Edge("social", "join", "coop_join", EdgeUse.GoalAction);
        Edge("coop_join", "back", "social");
        Edge("coop_join", "code", "coop_join", EdgeUse.Manual);
        Edge("coop_join", "start", "coop_lobby", EdgeUse.Manual, "coop_join");
        Edge("coop_lobby", "back", "social", EdgeUse.Manual);
        Edge("coop_lobby", "changeHero", "heroes", EdgeUse.Manual);
        Edge("coop_lobby", "changeMap", "coop_maps", EdgeUse.Manual);
        ViaLoading(Edge("coop_lobby", "ready", "battle", EdgeUse.Manual, "coop_lobby") with
            { Interruptions = ["coop_intro"] });
        foreach (var control in GamePages.GraphNodes.OfType<CoopLobbyPage>().Single().Controls
            .Where(c => c.Clickable && c.Id is not ("back" or "changeHero" or "changeMap" or "ready")))
            Edge("coop_lobby", control.Id, "coop_lobby", EdgeUse.Manual);
        Edge("coop_maps", "back", "coop_lobby", EdgeUse.Manual, "coop_maps");
        Edge("coop_maps", "map", "coop_lobby", EdgeUse.Manual);
        foreach (var control in GamePages.GraphNodes.OfType<CoopMapsPage>().Single().Controls
            .Where(c => c.Id is not ("back" or "map")))
            Edge("coop_maps", control.Id, "coop_maps", EdgeUse.Manual);
    }

    private void DefineMapSelection()
    {
        Edge("home", "heroes", "heroes", EdgeUse.GoalAction);
        foreach (var page in GamePages.GraphNodes.OfType<SelectionPage>())
            Edge(page.Id, page.ChangeHero.Id, "heroes", EdgeUse.GoalAction);
        Return(Edge("heroes", "back", "home", EdgeUse.Route, "maps", "difficulty", "easy", "medium", "hard", "coop_lobby"));
        foreach (var control in new[] { "heroCard", "selectHero", "skinCard" })
            Edge("heroes", control, "heroes", EdgeUse.GoalAction);
        Edge("maps", "back", "home", EdgeUse.Route, "maps", "collection_event");
        Edge("maps", "search", "maps", EdgeUse.GoalAction);
        Edge("maps", "closeSearch", "maps", EdgeUse.Route);
        Edge("maps", "searchQuery", "maps", EdgeUse.Manual);
        Edge("maps", "collectionFilter", "maps", EdgeUse.GoalAction);
        Edge("maps", "goldenBloonFilter", "maps", EdgeUse.GoalAction);
        Edge("maps", "monkeyTeamsFilter", "maps", EdgeUse.GoalAction);
        Opens(Edge("maps", "map", "difficulty", EdgeUse.GoalAction), "map_locked_notice");
        foreach (var control in GamePages.Maps.Tiers.Cast<GameControl>().Append(GamePages.Maps.NextPage)
            .Append(GamePages.Maps.Controls.Single(c => c.Id == "previousPage")))
            Edge("maps", control.Id, "maps", EdgeUse.GoalAction);
        Edge("difficulty", "back", "maps");
        foreach (var option in GamePages.DifficultyPicker.Options)
            Edge("difficulty", option.Id, option.Id, EdgeUse.GoalAction);
        ViaLoading(Edge("difficulty", "continueSave", "battle", EdgeUse.GoalAction));
        foreach (var mode in GamePages.Modes)
        {
            Edge(mode.Id, "back", "difficulty");
            foreach (var option in mode.Options)
            {
                var entry = Edge(mode.Id, option.Id, "battle", EdgeUse.GoalAction);
                string? intro = option.Id switch
                {
                    "sandbox" => "sandbox_intro", "chimps" => "chimps_intro", "deflation" => "deflation_intro",
                    "apopalypse" => "apopalypse_intro", "impoppable" => "impoppable_intro",
                    "halfCash" => "half_cash_intro", _ => null
                };
                ViaLoading(entry with { Interruptions = intro is null ? ["overwrite_save", "golden_bloon_intro", "battle_tutorial", "monkey_teams_intro"] :
                    ["overwrite_save", intro, "golden_bloon_intro", "battle_tutorial", "monkey_teams_intro"] });
            }
        }
    }

    private void DefineBattle()
    {
        Edge("battle", "pause", "pause");
        Edge("battle", "returnToTowers", "battle");
        Edge("battle", "cancelPlacement", "battle");
        foreach (var control in new[] { "roundControl", "nextRound", "powers", "regularTowers", "balloonPanel" })
            Edge("battle", control, "battle", EdgeUse.GoalAction);
        foreach (var control in new[] { "instaPanel", "instaCard", "towerCard", "placedTower", "placeTower",
            "topPath", "middlePath", "bottomPath", "targeting", "sell" })
            Edge("battle", control, "battle", EdgeUse.Manual);
        Opens(Edge("battle", "obstacle", "battle", EdgeUse.Manual), "battle_map_confirm");
        ViaLoading(Edge("pause", "home", "home") with { Interruptions = [GamePopups.CoopExit.Id] });
        Edge("pause", "resume", "battle", EdgeUse.GoalAction);
        Edge("pause", "retryRace", "battle", EdgeUse.Manual);
        Opens(Edge("pause", "restart", "pause", EdgeUse.Manual), "restart");
    }

    private void DefineResults()
    {
        Edge("victory_stats", "next", "victory");
        Edge("freeplay_stats", "next", "defeat");
        Edge("victory", "home", "home");
        Opens(Edge("victory", "freeplay", "battle", EdgeUse.GoalAction), "freeplay_intro");
        Edge("victory", "review", "review", EdgeUse.GoalAction);
        Opens(Edge("victory", "retryRace", "battle", EdgeUse.Manual, "victory"), "race_retry_confirm");
        ViaLoading(Edge("defeat", "home", "home"));
        Edge("defeat", "review", "review", EdgeUse.GoalAction);
        Opens(Edge("defeat", "restart", "defeat", EdgeUse.Manual), "restart");
        // A free retry returns straight to battle, otherwise confirmation can interrupt.
        Opens(Edge("defeat", "retryRace", "defeat", EdgeUse.Manual, "battle"), "race_retry_confirm");
        Opens(Edge("defeat", "continue", "defeat", EdgeUse.Manual), "continue_confirm", "monkey_money_insufficient");
        Return(Edge("review", "returnToResult", "victory", EdgeUse.Route, "defeat"));
    }

    private void DefinePrompts()
    {
        foreach (var page in GamePages.GraphNodes)
        foreach (var popup in page.Popups)
        foreach (var control in popup.Controls.Where(c => c.Clickable))
        {
            var use = (popup.Id, control.Id) switch
            {
                ("overwrite_save", "confirm") => EdgeUse.GoalAction,
                ("exit_game_confirm" or "coop_exit_confirm" or "coop_rejoin_confirm" or "coop_abandon_confirm", _) or (_, "confirm" or "unlock") => EdgeUse.Manual,
                (_, "dismiss" or "cancel" or "advance" or "start") => EdgeUse.Recovery,
                _ => EdgeUse.Manual
            };
            // Confirming exit closes the game and has no in-game page landing.
            if (popup == GamePopups.Exit && control.Id == "confirm")
                continue;
            var target = (popup.Id, control.Id) switch
            {
                ("coop_exit_confirm", "confirm") or ("coop_abandon_confirm", "confirm") => "home",
                (_, "confirm") => "battle",
                _ => page.Id
            };
            popupActions.Add(new(page.Id, control, target, use, [])
            {
                PopupId = popup.Id,
                Interruptions = (popup.Id, control.Id) switch
                {
                    ("coop_rejoin_confirm", "cancel") => ["coop_abandon_confirm"],
                    ("coop_abandon_confirm", "cancel") => ["coop_rejoin_confirm"],
                    ("player_level_up", _) => ["monkey_unlock", "hero_unlock"],
                    _ => []
                }
            });
        }
    }

    private void DefineEvents()
    {
        PopupEvents.Add(("battle", "重连失败", "coop_rejoin_confirm"));
        PopupEvents.Add(("battle", "多人连接中断", "coop_reconnecting"));
        PopupEvents.Add(("battle", "合作对局开始", "coop_intro"));
        PopupEvents.Add(("battle", "英雄解锁", "hero_unlock"));
        PopupEvents.Add(("battle", "对局教学", "battle_tutorial"));
        PopupEvents.Add(("battle", "经验达到升级条件", "player_level_up"));
        PopupEvents.Add(("battle", "达到猴子解锁等级", "monkey_unlock"));
        Event("battle", "生命耗尽", "defeat");
        Event("battle", "自由游戏结束", "freeplay_stats");
        Event("battle", "完成目标回合", "victory_stats");
        Event("battle", "竞速完赛", "victory");
        Event("loading", "加载结束", "home");
        Event("home", "收集活动奖励", "collection_event");
        Event("loading", "加载结束", "battle");
    }

    private PageEdge Edge(string from, string controlId, string oracle, EdgeUse use = EdgeUse.Route,
        params string[] otherLandings)
    {
        var control = Page(from).Controls.Single(c => c.Id == controlId && c.Clickable);
        foreach (string id in otherLandings.Prepend(oracle))
            Page(id);
        var edge = new PageEdge(from, control, oracle, use, otherLandings);
        edges.Add((from, controlId), edge);
        return edge;
    }

    private void ViaLoading(PageEdge edge) =>
        edges[(edge.From, edge.Control.Id)] = edge with { Via = [Page("loading").Id] };

    private void Opens(PageEdge edge, params string[] popups) =>
        edges[(edge.From, edge.Control.Id)] = edge with { Interruptions = popups };

    private void Return(PageEdge edge) =>
        edges[(edge.From, edge.Control.Id)] = edge with { ReturnsToOrigin = true };

    private void Event(string from, string trigger, string to)
    {
        Page(from);
        Page(to);
        Events.Add(new(from, trigger, to));
    }

    private static GamePage Page(string id) => GamePages.GraphNodes.FirstOrDefault(page => page.Id == id) ?? throw new InvalidDataException($"未知页面 {id}");

    public PageEdge Action(string from, string control) => edges[(from, control)];

    // Only the first edge must be clickable in this frame. Later frames are replanned.
    public PageEdge? Route(Detection current, string target, bool explicitPage = false, string? origin = null)
    {
        if (current.PopupId is not null || current.Id is null)
            return null;
        var queue = new Queue<(string Screen, PageEdge? First)>();
        var seen = new HashSet<string> { current.Id };
        queue.Enqueue((current.Id, null));
        while (queue.TryDequeue(out var node))
        {
            foreach (var edge in Edges.Where(e => e.From == node.Screen))
            {
                // Starting a run, selecting an instance or handling a confirmation needs a specific goal.
                if (edge.Use != EdgeUse.Route && !(explicitPage && edge.Use == EdgeUse.GoalAction &&
                    edge.Control is not (MapCard or ModeButton) &&
                    edge.Control.Id != "continueSave"))
                    continue;
                // A shared page that returns to its origin cannot be a shortcut to another page.
                if (edge.Oracle == "heroes" && target != "heroes")
                    continue;
                if (node.First is null && current.Find(edge.Control)?.CanClick != true)
                    continue;
                var next = node.First is null ? edge.FromOrigin(origin) : edge;
                if (!seen.Add(next.Oracle))
                    continue;
                var first = node.First ?? next;
                if (next.Oracle == target)
                    return first;
                queue.Enqueue((next.Oracle, first));
            }
        }
        return null;
    }
}
