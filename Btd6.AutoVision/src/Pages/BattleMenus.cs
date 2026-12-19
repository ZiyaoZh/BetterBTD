internal sealed class PausePage() : GamePage("pause")
{
    protected override IReadOnlyList<GamePopup> DeclaredPopups => [GamePopups.Restart, GamePopups.CoopExit];

    public Button Home { get; } = new("home", "主页");
    public Toggle AutoStart { get; } = new("autoStart", "自动开始");
    protected override IReadOnlyList<GameControl> DefineControls() =>
        [Home, AutoStart, new Button("resume", "继续"), new Button("restart", "重新开始"),
            new StateButton("retryRace", "再比一次"),
            new Button("hotkeys", "热键"), new Button("advanced", "高级"), new Button("store", "商店"),
            new Slider("musicVolume", "音乐"), new Slider("soundVolume", "音效"),
            new Slider("heroVolume", "英雄音量"), new Toggle("gameHints", "游戏提示"),
            new Toggle("petSounds", "宠物声音"), new Toggle("disableFineTuning", "禁用微调模式"),
            new RadioButton("dragAndDrop", "拖放"), new RadioButton("dropAndLock", "放下和锁定"),
            new Button("previousTrack", "上一首"), new Button("nextTrack", "下一首"),
            new Toggle("loop", "循环播放"), new Toggle("shuffle", "随机播放")];

    public Dictionary<string, string?> ReadSettings(Bitmap bitmap) => PauseSettings.Read(bitmap);
}

internal sealed class VictoryStatsPage() : GamePage("victory_stats")
{
    public Button Next { get; } = new("next", "下一步");
    protected override IReadOnlyList<GameControl> DefineControls() => [Next];
}

internal sealed class VictoryRewardsPage() : GamePage("victory")
{
    protected override IReadOnlyList<GamePopup> DeclaredPopups => [GamePopups.RetryRace];

    public Button Home { get; } = new("home", "主页");
    protected override IReadOnlyList<GameControl> DefineControls() =>
        [Home, new Button("review", "浏览地图"), new Button("freeplay", "自由游戏"),
            new Button("leaderboard", "积分榜"), new StateButton("retryRace", "再比一次"),
            new TextLabel("bestTime", "最佳时间"), new TextLabel("raceTime", "本次用时"),
            new TextLabel("rewardStatus", "竞速奖励")];
}

internal sealed class MapReviewPage() : GamePage("review")
{
    public Button ReturnToResult { get; } = new("returnToResult", "返回结算");
    protected override IReadOnlyList<GameControl> DefineControls() => [ReturnToResult];
}

internal sealed class GameOverStatsPage() : GamePage("freeplay_stats")
{
    public Button Next { get; } = new("next", "下一步");
    protected override IReadOnlyList<GameControl> DefineControls() => [Next];
}

internal sealed class DefeatPage() : GamePage("defeat")
{
    protected override IReadOnlyList<GamePopup> DeclaredPopups => [GamePopups.Restart, GamePopups.Continue, GamePopups.RetryRace, GamePopups.InsufficientFunds];

    public Button Home { get; } = new("home", "主页");

    protected override IReadOnlyList<GameControl> DefineControls() =>
        [Home, new Button("restart", "重新开始"), new Button("review", "浏览地图"),
            new Button("continue", "继续"), new StateButton("retryRace", "再比一次"),
            new Button("racePass", "赛事通行证"), new Button("monkeyMoneyShop", "猴币商店")];
}
