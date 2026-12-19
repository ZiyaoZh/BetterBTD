internal sealed class BattlePage() : GamePage("battle")
{
    private sealed class TeammateControl(string id, string label, bool clickable, string kind = "button")
        : GameControl(id, label, clickable)
    {
        public override string Kind => kind;
        public override bool Repeated => true;
        protected override string? InstanceId(VisualControl visual) => visual.State;
        protected override object? ReadValue(VisualControl visual) => null;
    }

    protected override IReadOnlyList<GamePopup> DeclaredPopups => GamePopups.Battle;

    public Button Pause { get; } = new("pause", "暂停");
    public StateButton ReturnToTowers { get; } = new("returnToTowers", "返回猴子栏");
    public Button CancelPlacement { get; } = new("cancelPlacement", "取消摆放");
    public RoundButton RoundControl { get; } = new();
    protected override IReadOnlyList<GameControl> DefineControls() =>
        [Pause, ReturnToTowers, CancelPlacement, RoundControl,
            new Button("coopPanel", "队友面板"), new Button("closeCoopPanel", "关闭队友面板"),
            new TeammateControl("giveCash", "给队友打钱", true),
            new TeammateControl("playerDisconnected", "已断开连接", false, "label"),
            new TeammateControl("removePlayer", "移除断线队友", false),
            new Button("instaPanel", "瞬发猴面板入口"), new Button("instaCard", "瞬发猴卡"),
            new Button("towerCard", "猴子卡"), new Button("placedTower", "已放置的猴子"),
            new Button("obstacle", "地图机关"), new Button("placeTower", "放置位置"),
            new Counter("lives", BattleNumbers.Lives), new Counter("cash", BattleNumbers.Cash), new RoundCounter(),
            new Button("nextRound", "下一回合"), new Button("powers", "力量"), new Button("upgrade", "升级"), new Button("balloonPanel", "气球面板"),
            new Button("regularTowers", "常规猴子栏"), new Button("sell", "出售"),
            new Button("targeting", "攻击优先级"), new Button("towerInfo", "塔信息"),
            new UpgradeButton("topPath", "上路升级"), new UpgradeButton("middlePath", "中路升级"),
            new UpgradeButton("bottomPath", "下路升级"), new Counter("heroLevel", BattleNumbers.HeroLevel)];

    public Detection? Read(Bitmap bitmap, Detection? template, ProfileDefinition? profile = null)
    {
        if ((template is null || profile?.Key == "placement") &&
            BattleHud.RecognizePlacement(bitmap) is { } placement)
        {
            if (template is not null)
                placement = placement with
                {
                    Controls = [.. placement.Controls, .. template.Controls.Where(c => c.Label == "已选塔位")]
                };
            return BattleHud.AddDetails(bitmap, placement);
        }
        if (profile?.Key == "placement")
            return template;

        var battle = template is null
            ? BattleHud.Recognize(bitmap)
            : BattleHud.AddPanelControls(bitmap, template,
                profile?.Controls.FirstOrDefault(ReturnToTowers.Matches)?.State);
        return battle is null ? null : BattleHud.AddDetails(bitmap, battle);
    }
}
