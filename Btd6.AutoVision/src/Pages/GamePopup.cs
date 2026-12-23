internal class GamePopup(string id, params GameControl[] controls) : ControlContainer(id)
{
    protected override IReadOnlyList<GameControl> DefineControls() => [new DialogMessage(), .. controls];
}

internal static class GamePopups
{
    public static GamePopup NetworkError { get; } = Notice("network_error", "OK");
    public static GamePopup CoopExit { get; } = Confirmation("coop_exit_confirm", "退出对局");
    public static GamePopup Exit { get; } = Confirmation("exit_game_confirm", "退出游戏");
    public static GamePopup MapLocked { get; } = Notice("map_locked_notice", "OK");
    public static GamePopup Overwrite { get; } = Confirmation("overwrite_save", "确认覆盖");
    public static GamePopup Restart { get; } = Confirmation("restart", "重新开始");
    public static GamePopup RetryRace { get; } = Confirmation("race_retry_confirm", "OK");
    public static GamePopup DlcOffer { get; } = Notice("dlc_offer", "关闭特卖");
    public static GamePopup RaceResults { get; } = Notice("race_results", "OK");
    public static GamePopup BossRushResults { get; } = Notice("boss_rush_results", "宣称");
    public static GamePopup BossResults { get; } = Notice("boss_results", "宣称");
    public static GamePopup Continue { get; } = Confirmation("continue_confirm", "继续");
    public static GamePopup InsufficientFunds { get; } = Notice("monkey_money_insufficient", "取消");
    public static BattleMapConfirmationPopup MapConfirmation { get; } = new();
    public static IReadOnlyList<GamePopup> Battle { get; } =
    [
        new("coop_reconnecting"), Confirmation("coop_rejoin_confirm", "重新加入"),
        Confirmation("coop_abandon_confirm", "放弃重连"),
        Notice("coop_intro", "确定"), MapConfirmation, Notice("hero_unlock", "OK"), Notice("battle_tutorial", "OK"), Notice("sandbox_intro", "确定"), Notice("chimps_intro", "确定"),
        Notice("deflation_intro", "确定"), Notice("impoppable_intro", "确定"), Notice("half_cash_intro", "确定"),
        Notice("freeplay_intro", "确定"), Notice("golden_bloon_intro", "OK"),
        Notice("monkey_teams_intro", "OK"), Notice("race_intro", "OK"),
        new("apopalypse_intro", new Button("start", "开始天启")),
        new("player_level_up", new Button("advance", "推进升级提示")),
        new("monkey_unlock", new Button("unlock", "解锁"))
    ];

    private static GamePopup Notice(string id, string label) => new(id, new Button("dismiss", label));
    private static GamePopup Confirmation(string id, string label) =>
        new(id, new Button("cancel", "取消"), new Button("confirm", label));
}
