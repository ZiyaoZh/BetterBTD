internal static class GamePages
{
    public static RewardPage Reward { get; } = new();
    public static HomePage Home { get; } = new();
    public static MapsPage Maps { get; } = new();
    public static DifficultyPage DifficultyPicker { get; } = new();
    public static BattlePage Battle { get; } = new();
    public static PausePage Pause { get; } = new();
    public static IReadOnlyList<ModePage> Modes { get; } =
    [
        new("easy", Difficulty.Easy, new("primaryOnly", "仅初级"), new("deflation", "放气"), new("sandbox", "沙盒")),
        new("medium", Difficulty.Medium, new("militaryOnly", "仅限军事"), new("apopalypse", "天启"),
            new("reverse", "反向"), new("sandbox", "沙盒")),
        new("hard", Difficulty.Hard, new("magicOnly", "只限魔法猴"), new("doubleHpMoabs", "双倍生命 MOAB"),
            new("halfCash", "现金减半"), new("alternateRounds", "替代气球回合"), new("impoppable", "极难"),
            new("chimps", "点击模式"), new("sandbox", "沙盒"))
    ];

    public static IReadOnlyList<GamePage> All { get; } =
        [new BasicPage("welcome", new Button("start", "开始")), new BasicPage("loading"),
            new BasicPage("mail", new Button("back", "返回"), new Button("redeem", "兑换代码")),
            new BasicPage("collection_cards", new Counter("cardCount", "卡片数量"), new CollectionCard(),
                new Button("continue", "继续")),
            new BasicPage("collection_event", new Button("back", "返回"), new Button("collect", "收集"), new Button("play", "开始"), new FeaturedInstaCard()),
            new BasicPage("event_race", new Button("back", "返回"), new Button("start", "竞速！"),
                new Button("leaderboard", "积分榜"), new Button("racePass", "赛事通行证"),
                new TextLabel("entryStatus", "竞速入场状态")),
            new BasicPage("bloons_tube", new Button("close", "关闭")), Home,
            new BasicPage("social", new Button("back", "返回"), new Button("create", "创建比赛"), new Button("join", "加入比赛")),
            new BasicPage("coop_join", new Button("back", "返回"), new TextField("code", "比赛代码", "输入代码"),
                new Button("start", "开始"), new Button("local", "本地网络")),
            new CoopLobbyPage(), new CoopMapsPage(), new MonkeyInventoryPage(), new MonkeyUpgradesPage(), new HeroesPage(), Maps, DifficultyPicker, .. Modes, Battle, Pause,
            new VictoryStatsPage(), new VictoryRewardsPage(), new GameOverStatsPage(), new DefeatPage(),
            new MapReviewPage(), Reward];
    public static IReadOnlyList<GamePage> GraphNodes { get; } =
        All.Where(page => page.NavigationRole == NavigationRole.GraphNode).ToArray();
    private static readonly IReadOnlyDictionary<string, GamePage> ById =
        All.ToDictionary(page => page.Id, StringComparer.Ordinal);

    public static IReadOnlyDictionary<string, GamePopup> Popups { get; } =
        All.SelectMany(page => page.Popups).Append(GamePopups.NetworkError).Distinct().ToDictionary(popup => popup.Id);

    public static GamePage? Find(string id) => ById.GetValueOrDefault(id);
}
