using System.Drawing;
using System.Text.Json;
using BetterBTD.Core.AutoTasks.Runtime;
using BetterBTD.Core.RobotControl;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.RobotControl;
using Btd6.AutoVision;

namespace BetterBTD.Tests.RobotControl;

public sealed class RobotClickControlTests
{
    private static readonly VisionControl Card = new("map", "Logs", new Rectangle(100, 200, 80, 60),
        "available", true, default);

    private static GameUiSnapshot Screen(params VisionControl[] controls) =>
        new() { Vision = new("recognized", "maps", null, controls) };

    [Fact]
    public void DiscoveryAndDispatchUseTheSameClickability()
    {
        Assert.True(RobotActionRegistry.Instance.TryGetAction("click_control", out _));
        foreach (var unavailable in new[]
        {
            Card with { Availability = "locked" },
            Card with { CanClick = false },
            Card with { Bounds = Rectangle.Empty },
            Card with { Bounds = new Rectangle(1920, 0, 30, 30) }
        })
        {
            var screen = Screen(unavailable);
            var json = JsonSerializer.SerializeToElement(RobotGameStateSnapshot.From(screen), JsonSerializerOptions.Web);
            Assert.False(json.GetProperty("controls")[0].GetProperty("canClick").GetBoolean());
            Assert.Equal(RobotActionErrorCodes.InvalidGameState,
                RobotClickControlAction.Resolve(screen, Request(), out _).Code);
        }
        var loading = new GameUiSnapshot { Vision = new("transitioning", "maps", null, [Card]) };
        Assert.Empty(RobotGameStateSnapshot.From(loading).Controls);
    }

    [Fact]
    public void CashRequiresSamePlayerAndButtonOnFreshPanelAfterMouseSettles()
    {
        var gift = Card with { Id = "giveCash", InstanceId = "P2" };
        var request = new RobotActionRequest { Parameters = new Dictionary<string, object?>
            { ["controlId"] = "giveCash", ["instanceId"] = "P2" } };
        GameUiSnapshot Panel(VisionControl button, int age = 0) => new()
        {
            Vision = new("recognized", "battle", null, [Card with { Id = "closeCoopPanel" }, button]),
            CapturedAt = DateTimeOffset.UtcNow.AddMilliseconds(-age),
            ValidUntil = DateTimeOffset.UtcNow.AddSeconds(1)
        };
        RobotClickControlAction.Resolve(Panel(gift), request, out var expected);
        Assert.NotNull(expected);
        bool Allowed(VisionControl button, int age = 0) =>
            RobotClickControlAction.CanGiveCash(Panel(button, age), request, expected);
        Assert.True(Allowed(gift));
        Assert.False(Allowed(gift, 300));
        Assert.False(Allowed(gift with { Id = "removePlayer" }));
        Assert.False(Allowed(gift with { InstanceId = "P3" }));
        Assert.False(Allowed(gift with { Bounds = new Rectangle(100, 300, 80, 60) }));
    }

    private static RobotActionRequest Request(string? instance = null, string popup = "")
    {
        var parameters = new Dictionary<string, object?>
        {
            ["controlId"] = JsonSerializer.SerializeToElement("map"), ["popupId"] = popup, ["pageId"] = "maps"
        };
        if (instance != null)
            parameters["instanceId"] = instance;
        return new() { Parameters = parameters };
    }

    [Fact]
    public void AmbiguousOrStaleTargetsAreRejected()
    {
        var screen = Screen(Card, Card with { InstanceId = "Resort" });
        Assert.Equal(RobotActionErrorCodes.InvalidParameter, RobotClickControlAction.Resolve(screen, Request(), out _).Code);
        Assert.False(RobotClickControlAction.Resolve(screen, Request("Logs", "confirm"), out _).CanExecute);
        Assert.False(RobotClickControlAction.Resolve(screen, Request("Missing"), out _).CanExecute);
        Assert.True(RobotClickControlAction.Resolve(screen, Request("Logs"), out var target).CanExecute);
        Assert.Equal("Logs", target?.InstanceId);
    }

    [Fact]
    public async Task ReobserveSkipsCachedAndPreClickFrames()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var clickedAt = DateTimeOffset.UtcNow;
        var frames = new Frames(new() { SourceFrameSequence = 4 },
            new() { SourceFrameSequence = 5, CapturedAt = clickedAt.AddSeconds(-1) },
            new() { SourceFrameSequence = 6, CapturedAt = clickedAt.AddMilliseconds(1) });
        var result = await RobotClickControlAction.ObserveAfterClickAsync(frames, 4, clickedAt, timeout.Token);
        Assert.Equal(6, result.SourceFrameSequence);
        await timeout.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            RobotClickControlAction.ObserveAfterClickAsync(frames, 6, clickedAt, timeout.Token));
    }

    [Theory]
    [InlineData("Expert", true, true)]
    [InlineData("Advanced", true, false)]
    [InlineData("Expert", false, false)]
    public void CollectionClickRequiresMatchingCoopCard(string tier, bool collectionBonus, bool expected)
    {
        var card = Card with { Value = JsonSerializer.SerializeToElement(new { tier, collectionBonus }) };
        var screen = new GameUiSnapshot { Vision = new("recognized", "coop_maps", null, [card]) };
        var request = new RobotActionRequest { Parameters = new Dictionary<string, object?>
            { ["controlId"] = "map", ["instanceId"] = "Logs", ["collectionTier"] = "Expert" } };
        Assert.Equal(expected, RobotClickControlAction.Resolve(screen, request, out _).CanExecute);
        Assert.False(RobotClickControlAction.Resolve(Screen(card), request, out _).CanExecute);
    }

    [Fact]
    public async Task CooperativeNoticesRequireStableIsolatedControlsAndReobserve()
    {
        int sequence = 0;
        GameUiSnapshot Frame(string? popup, string button = "dismiss", bool extra = false) => new()
        {
            SourceFrameSequence = ++sequence,
            CapturedAt = DateTimeOffset.UtcNow.AddSeconds(3),
            ValidUntil = DateTimeOffset.UtcNow.AddSeconds(4),
            Vision = new("recognized", "battle", popup, extra ? [Card, Card with { Id = button }] : [Card with { Id = button }])
        };
        Assert.Null(RobotScriptAction.BattleNotice(Frame("continue_confirm")));
        Assert.Null(RobotScriptAction.BattleNotice(Frame("hero_unlock", extra: true)));
        Assert.Null(RobotScriptAction.BattleNotice(Frame("player_level_up")));
        var frames = new Frames(Frame("battle_tutorial"), Frame("monkey_teams_intro"), Frame("monkey_teams_intro"),
            Frame("monkey_teams_intro"), Frame("player_level_up", "advance"), Frame("player_level_up", "advance"), Frame(null), Frame(null));
        var clicks = new List<string>();
        await RobotScriptAction.HandleBattleNoticesAsync(frames, c => clicks.Add(c.Id), CancellationToken.None);
        Assert.Equal(["dismiss", "advance"], clicks);
    }

    private sealed class Frames(params GameUiSnapshot[] frames) : IGameUiStateService
    {
        private readonly Queue<GameUiSnapshot> _frames = new(frames);
        public Task<GameUiSnapshot> CaptureSnapshotAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(_frames.Dequeue());
        public void ResetStabilizationState() => _frames.Clear();
    }
}
