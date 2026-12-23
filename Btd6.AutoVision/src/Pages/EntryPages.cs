internal sealed class HomePage() : GamePage("home")
{
    protected override IReadOnlyList<GamePopup> DeclaredPopups => [GamePopups.Exit];

    public Button Play { get; } = new("play", "开始");
    public Button Heroes { get; } = new("heroes", "英雄");
    protected override IReadOnlyList<GameControl> DefineControls() =>
        [Play, Heroes, new Button("settings", "设置"), new Button("achievements", "成就"),
            new Button("monkeys", "猴子"), new Button("coop", "进行多人游戏"),
            new Button("inventory", "瞬发＋能力"), new Button("knowledge", "知识"),
            new Button("quests", "任务"), new Button("exit", "退出游戏"), new Button("shop", "商店"),
            new Button("trophyStore", "奖杯商店"), new Button("legends", "传奇"),
            new Button("monkeyMoneyShop", "猴币商店"), new Button("tv", "电视"),
            new Button("messages", "消息"), new Button("profile", "个人资料"),
            new Button("collection", "收集活动"), new Button("odyssey", "征程"), new Button("race", "竞速"), new Button("boss", "BOSS 活动")];
}
