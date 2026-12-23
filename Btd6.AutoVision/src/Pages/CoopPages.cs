internal sealed class CoopMapsPage() : GamePage("coop_maps")
{
    protected override IReadOnlyList<GameControl> DefineControls() =>
        [GamePages.Maps.Back, new CoopMapCard(), GamePages.Maps.SearchQuery,
            GamePages.Maps.CloseSearch, GamePages.Maps.NextPage, .. GamePages.Maps.Tiers,
            new Button("previousPage", "上一页"), new Button("search", "搜索"),
            new Button("goldenBloonFilter", "金气球挑战筛选"),
            new Button("collectionFilter", "收集活动筛选"), new Button("monkeyTeamsFilter", "猴子小队挑战筛选")];
}

internal sealed record CoopMapInfo(string Tier, bool CollectionBonus);

internal sealed class CoopMapCard() : GameControl("map", "地图卡", true)
{
    public override string Kind => "card";
    public override Type ValueType => typeof(CoopMapInfo);
    public override bool Repeated => true;
    public override bool Matches(VisualControl visual) => visual.Map is not null;
    protected override string InstanceId(VisualControl visual) => visual.Label;
    protected override object? ReadValue(VisualControl visual) =>
        visual.Map is { } map ? new CoopMapInfo(map.Tier, map.CollectionBonus) : null;
}

internal sealed class CoopLobbyPage() : GamePage("coop_lobby")
{
    internal static readonly string[][] Modes =
    [
        ["standard", "primaryOnly", "deflation"],
        ["standard", "militaryOnly", "apopalypse", "reverse"],
        ["standard", "magicOnly", "doubleHpMoabs", "halfCash", "alternateRounds", "impoppable", "chimps"]
    ];

    protected override IReadOnlyList<GameControl> DefineControls() =>
        [new Button("back", "返回"), new Button("changeHero", "更换英雄"), new Button("public", "公开"),
            new Button("ready", "准备"), new Toggle("codeVisible", "显示代码"), new Button("copyCode", "复制代码"),
            new StateButton("difficulty", "难度"), new StateButton("mode", "游戏模式"),
            .. GamePages.DifficultyPicker.Options,
            .. GamePages.Modes.SelectMany(m => m.Options).Where(m => m.Id != "sandbox")
                .DistinctBy(m => m.Id).Select(m => new Button(m.Id, m.Label)),
            new TextLabel("partition", "地图划分"), new TextLabel("currentMap", "当前地图"),
            new Button("previousPartition", "上一划分"), new Button("nextPartition", "下一划分"),
            new Button("changeMap", "更换地图"),
            .. Enumerable.Range(1, 4).Select(i => new TextLabel($"slot{i}", $"栏位{i}")),
            .. Enumerable.Range(2, 3).Select(i => new Button($"invite{i}", $"邀请{i}")),
            .. Enumerable.Range(3, 2).SelectMany(i => new Button[]
                { new($"closeSlot{i}", $"关闭栏位{i}"), new($"enableSlot{i}", $"启用栏位{i}") })];
}
