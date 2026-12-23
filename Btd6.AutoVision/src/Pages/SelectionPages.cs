internal enum MapTier { Beginner, Intermediate, Advanced, Expert }

internal abstract class SelectionPage(string id) : GamePage(id)
{
    public Button Back { get; } = new("back", "返回");
    public Button ChangeHero { get; } = new("changeHero", "更换英雄");
}

internal sealed class MapsPage() : SelectionPage("maps")
{
    protected override IReadOnlyList<GamePopup> DeclaredPopups => [GamePopups.MapLocked];

    public TextField SearchQuery { get; } = new("searchQuery", "地图名称输入框", "搜索输入框");
    public MapCard Card { get; } = new();
    public Button CloseSearch { get; } = new("closeSearch", "关闭搜索");
    public Button NextPage { get; } = new("nextPage", "下一页");
    public IReadOnlyList<ChoiceButton<MapTier>> Tiers { get; } =
        [new("beginner", "新手", MapTier.Beginner), new("intermediate", "中级", MapTier.Intermediate),
            new("advanced", "高级", MapTier.Advanced), new("expert", "专家", MapTier.Expert)];
    protected override IReadOnlyList<GameControl> DefineControls() =>
        [Back, ChangeHero, Card, CloseSearch, NextPage, .. Tiers,
            new Button("previousPage", "上一页"), new Button("search", "搜索"),
            SearchQuery, new Button("goldenBloonFilter", "金气球挑战筛选"),
            new Button("collectionFilter", "收集活动筛选"), new Button("monkeyTeamsFilter", "猴子小队挑战筛选"),
            new Button("friends", "好友"), new Button("community", "社区内容"),
            new Toggle("doubleCash", "双倍现金模式"), new Toggle("fastTrack", "快速路径模式"),
            new Toggle("mods", "模组开关"), new Toggle("talent", "天赋开关")];

    public bool NeedsSearchButton(ProfileDefinition profile) => profile.Key == "maps";

    public (string Screen, VisualControl[] Cards)? ReadCards(MapSelection reader, Bitmap bitmap,
        ProfileDefinition? profile = null)
    {
        if (profile is null)
            return reader.Locate(bitmap);
        if (profile.Key is "maps_fresh" or "map_search_fresh" or "maps_58_1" or "map_search_58_1")
            return reader.Locate(bitmap, currentLayout: true, searchOpen: profile.Key.StartsWith("map_search", StringComparison.Ordinal));
        return null;
    }

    public bool IsPlaceholder(VisualControl visual) => visual.Label.StartsWith("地图 ", StringComparison.Ordinal);

    public Detection AddDetails(Bitmap bitmap, Detection detection) => MapSelection.AddDetails(bitmap, detection);
}

internal enum Difficulty { Easy, Medium, Hard }

internal sealed class DifficultyPage() : SelectionPage("difficulty")
{
    public IReadOnlyList<ChoiceButton<Difficulty>> Options { get; } =
        [new("easy", "简单", Difficulty.Easy), new("medium", "中级", Difficulty.Medium),
            new("hard", "困难", Difficulty.Hard)];
    protected override IReadOnlyList<GameControl> DefineControls() =>
        [Back, ChangeHero, .. Options, new Button("continueSave", "继续存档")];
}

internal sealed class ModePage(string id, Difficulty difficulty, params ModeButton[] specialModes)
    : SelectionPage(id)
{
    protected override IReadOnlyList<GamePopup> DeclaredPopups => [GamePopups.Overwrite];

    public Difficulty Difficulty { get; } = difficulty;
    public IReadOnlyList<ModeButton> Options { get; } = [new("standard", "标准"), .. specialModes];
    protected override IReadOnlyList<GameControl> DefineControls() => [Back, ChangeHero, .. Options];

    public override bool MatchesProfile(ProfileDefinition profile, byte[] frame, Bitmap bitmap) =>
        ModeSelection.HasStandard(frame);

    public VisualControl[] ReadModes(Bitmap bitmap, ProfileDefinition profile) =>
        profile.Modes is { } indicators ? ModeSelection.Locate(bitmap, profile.Controls, indicators) : [];
}
