using BetterBTD.Models.GameElements;
using System.Drawing;
using static BetterBTD.Services.Tasks.AutoTasks.MonkeyXpWarehouse;

namespace BetterBTD.Tests.AutoTasks;

public sealed class MonkeyXpWarehouseTests
{
    [Fact]
    public void CardsMatchCenteredRows()
    {
        Assert.Equal((0, new Point(328, 192)), Position(MonkeyTowerType.DartMonkey));
        Assert.Equal((0, new Point(744, 192)), Position(MonkeyTowerType.BombShooter));
        Assert.Equal((1, new Point(536, 192)), Position(MonkeyTowerType.MonkeySub));
        Assert.Equal((2, new Point(848, 416)), Position(MonkeyTowerType.Skywarden));
        Assert.Equal((3, new Point(744, 416)), Position(MonkeyTowerType.Bloonscrapper));
        Assert.Equal(GameElementCatalog.MonkeyTowers.Count,
            GameElementCatalog.MonkeyTowers.Select(item => Position(item.Type)).Distinct().Count());
    }

    [Theory]
    [InlineData("dart-affordable-zh.jpg", 23818)]
    [InlineData("dart-fifth-zh.jpg", 7613)]
    public void GoldEmblemRequiresComparingBalanceAndCost(string fixture, int balance)
    {
        using var image = new Bitmap(Path.Combine(AppContext.BaseDirectory, "Vision", "Fixtures", fixture));
        Assert.Equal((balance, 22000), Btd6.AutoVision.VisionReader.ReadUpgradeXp(image));
        Assert.Equal(new Point(958, 216), Analyze(image).Next);
    }

    [Fact]
    public void LearnedFifthShowsTowerArtInsideGoldRim()
    {
        using var image = new Bitmap(Path.Combine(AppContext.BaseDirectory, "Vision", "Fixtures", "dart-learned-zh.jpg"));
        Assert.Equal(new Point(958, 363), Analyze(image).Next);
    }

    [Theory]
    [InlineData("dart-upgrades-zh.jpg")]
    public void InsufficientXpWithGreenButtonDoesNotTriggerUnlock(string fixture)
    {
        using var image = new Bitmap(Path.Combine(AppContext.BaseDirectory, "Vision", "Fixtures", fixture));
        Assert.Equal(new Decision(true, false, null, false), Analyze(image));
    }

    [Fact]
    public void UnknownScreenCannotReportCompletionOrTriggerUnlock()
    {
        using Bitmap image = new(1280, 720);
        Assert.False(Analyze(image).Known);
        Assert.Equal(-1, ActiveTab(image));
        using var graphics = Graphics.FromImage(image);
        graphics.FillRectangle(Brushes.DeepSkyBlue, 27, 15, 46, 46);
        using Pen outline = new(Color.White, 5);
        graphics.DrawEllipse(outline, 337, 599, 102, 102);
        graphics.FillEllipse(Brushes.Gold, 303, 185, 50, 35);
        graphics.FillRectangle(Brushes.Black, 324, 191, 8, 18);
        Assert.Equal(0, ActiveTab(image));
        Assert.True(Locked(image, Position(MonkeyTowerType.DartMonkey).Card));
        Assert.False(Locked(image, Position(MonkeyTowerType.BombShooter).Card));
        Assert.False(Analyze(image).Known);
    }

    [Fact]
    public void ReadOnlyFirstUnlearnedNodeAndRequireAllFifteenForCompletion()
    {
        using Bitmap image = new(1280, 720);
        using var graphics = Graphics.FromImage(image);
        graphics.FillRectangle(Brushes.DeepSkyBlue, 27, 15, 46, 46);
        graphics.FillRectangle(Brushes.Gold, 282, 20, 32, 40);
        graphics.FillRectangle(Brushes.Gold, 970, 20, 32, 40);
        Assert.False(Analyze(image).Known);

        foreach (int x in new[] { 415, 550, 686, 822, 958 })
        foreach (int y in new[] { 216, 363, 507 })
            graphics.FillEllipse(Brushes.DeepSkyBlue, x - 50, y - 50, 100, 100);
        Assert.True(Analyze(image).Complete);
        graphics.FillEllipse(Brushes.Red, 908, 166, 100, 100);
        Assert.Equal(new Decision(true, false, null, false), Analyze(image));
        graphics.FillEllipse(Brushes.Lime, 500, 313, 100, 100);
        Assert.Equal(new Decision(true, false, new(550, 363), false), Analyze(image));
        using Pen outline = new(Color.White, 5);
        graphics.DrawEllipse(outline, 495, 308, 110, 110);
        Assert.True(Analyze(image).Selected);
        graphics.FillEllipse(Brushes.Red, 365, 313, 100, 100);
        Assert.Null(Analyze(image).Next);
    }
}
