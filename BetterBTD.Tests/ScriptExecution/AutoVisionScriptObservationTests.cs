using System.Drawing;
using System.Text.Json;
using BetterBTD.Services.Start.Capture;
using BetterBTD.Services.Tasks.CaptureAnalysis;
using Btd6.AutoVision;

namespace BetterBTD.Tests.ScriptExecution;

public sealed class AutoVisionScriptObservationTests
{
    private static readonly DateTimeOffset CapturedAt = DateTimeOffset.UnixEpoch;

    [Theory]
    [InlineData(1, "startRound", 0)]
    [InlineData(6, "startRound", 5)]
    [InlineData(37, "startRound", 36)]
    [InlineData(37, "normalSpeed", 37)]
    [InlineData(37, "fastSpeed", 37)]
    [InlineData(37, "unknown", null)]
    [InlineData(37, null, null)]
    [InlineData(null, "startRound", null)]
    public void PlacementRound_CombinesCounterAndPlayButtonWithoutChangingDisplayedRound(
        int? displayed, string? action, int? expected)
    {
        var vision = new VisionSnapshot("recognized", "battle", null,
        [
            Control("round", 1300, new { current = displayed, total = 100 }),
            Control("roundControl", 1450, action)
        ]);

        var stage = GameStageStateService.FromVision(vision, CapturedAt);
        Assert.Equal(displayed, stage.Round);
        Assert.Equal(expected, stage.PlacementRound);
    }

    [Theory]
    [InlineData(244, true)]
    [InlineData(1465, false)]
    public void BattleProjectsOnlyTheObservedPanelAndPreservesUnreadPaths(int x, bool left)
    {
        var vision = new VisionSnapshot("recognized", "battle", null,
        [
            Control("cash", 30, 81663),
            Control("round", 1300, new { current = 84, total = 100 }),
            Control("pause", 1550),
            Control("towerInfo", x),
            Control("topPath", x, 3),
            Control("middlePath", x, 0)
        ]);
        var stage = GameStageStateService.FromVision(vision, CapturedAt);

        Assert.Equal(CapturedAt, stage.CapturedAt);
        Assert.True(stage.IsInLevel);
        Assert.Equal(81663, stage.Gold);
        Assert.Equal(84, stage.Round);
        Assert.False(stage.IsPlacingMonkey);
        var visible = left ? stage.LeftUpgradePanel : stage.RightUpgradePanel;
        var hidden = left ? stage.RightUpgradePanel : stage.LeftUpgradePanel;
        Assert.True(visible.IsVisible);
        Assert.Equal(3, visible.TopPathLevel);
        Assert.Equal(0, visible.MiddlePathLevel);
        Assert.Null(visible.BottomPathLevel);
        Assert.False(hidden.IsVisible);
        Assert.Null(hidden.TopPathLevel);
    }

    [Fact]
    public void HeroLevelIdentifiesHeroPanelWithoutChangingGeneralPanelVisibility()
    {
        var vision = new VisionSnapshot("recognized", "battle", null,
            [Control("pause", 1550), Control("towerInfo", 244), Control("heroLevel", 244, 3)]);
        var stage = GameStageStateService.FromVision(vision, CapturedAt);
        Assert.True(stage.LeftUpgradePanel.IsVisible);
        Assert.True(stage.LeftUpgradePanel.IsHeroPanel);
        Assert.False(stage.RightUpgradePanel.IsHeroPanel);
    }

    [Fact]
    public void MissingPlacementIndicatorNeedsAPositiveOrdinaryHudObservation()
    {
        var partial = new VisionSnapshot("recognized", "battle", null, [Control("cash", 30, 15)]);
        var placing = partial with { Controls = [Control("cancelPlacement", 1500)] };
        Assert.Null(GameStageStateService.FromVision(partial, CapturedAt).IsPlacingMonkey);
        Assert.True(GameStageStateService.FromVision(placing, CapturedAt).IsPlacingMonkey);
    }

    [Theory]
    [InlineData("recognized", "battle", "freeplay_intro", false)]
    [InlineData("loading", "loading", null, false)]
    [InlineData("transitioning", null, null, null)]
    [InlineData("unknown", null, null, null)]
    public void InactiveBattleControlsNeverSignalSuccessfulPlacement(
        string status, string? page, string? popup, bool? inLevel)
    {
        var vision = new VisionSnapshot(status, page, popup, [Control("cash", 30, 123)]);
        var stage = GameStageStateService.FromVision(vision, CapturedAt);
        Assert.Equal(inLevel, stage.IsInLevel);
        Assert.Null(stage.IsPlacingMonkey);
        Assert.Null(stage.Gold);
        Assert.Null(stage.Round);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ObstacleConfirmationProjectsBoundsCenterAndClickability(bool canClick)
    {
        var confirm = new VisionControl(
            "confirm",
            null,
            new Rectangle(891, 607, 100, 100),
            canClick ? "available" : "disabled",
            canClick,
            JsonSerializer.SerializeToElement<object?>(null));
        var vision = new VisionSnapshot("recognized", "battle", "battle_map_confirm", [confirm]);

        var snapshot = GameStageStateService.FromObstacleConfirmationVision(vision, sequence: 42, CapturedAt);

        Assert.NotNull(snapshot);
        Assert.Equal(941, snapshot.ConfirmCoordinate.X);
        Assert.Equal(657, snapshot.ConfirmCoordinate.Y);
        Assert.Equal(canClick, snapshot.CanClick);
        Assert.Equal(42, snapshot.SourceFrameSequence);
        Assert.Equal(CapturedAt, snapshot.CapturedAt);
    }

    [Fact]
    public void DiagnosticLabelIncludesMapInstanceAndObservedProgress()
    {
        var map = Control("map", 300, new { border = "Black" }) with { InstanceId = "Logs" };
        var text = CaptureTestStageStateDisplayService.DescribeControl(map);
        Assert.Contains("Logs", text);
        Assert.Contains("Black", text);
    }

    private static VisionControl Control(string id, int x, object? value = null) =>
        new(id, null, new Rectangle(x, 10, 50, 50), "available", true,
            JsonSerializer.SerializeToElement(value));
}
