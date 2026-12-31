using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.Json;
using Btd6.AutoVision;
using BetterBTD.Services.Settings;
using BetterBTD.Services.Tasks.AutoTasks;
using Xunit;

namespace BetterBTD.Tests.Vision;

public sealed class FeaturedInstaRecognitionTests
{
    private static string FixturePath(string fileName) =>
        Path.Combine(AppContext.BaseDirectory, "Vision", "Fixtures", fileName);

    [Fact]
    public void RecognizesAllFourFeaturedInstasAndSelectionState()
    {
        var reader = new VisionReader();
        using var bitmap = new Bitmap(FixturePath("collection-featured-selected.jpg"));
        var snapshot = reader.Read(bitmap);

        Assert.Equal("recognized", snapshot.Status);
        Assert.Equal("collection_event", snapshot.PageId);
        Assert.Contains(snapshot.Controls, c => c.Id == "collect" && c.CanClick);

        var cards = snapshot.Controls.Where(c => c.Id == "featuredInsta").ToArray();
        Assert.Equal(4, cards.Length);

        var byTower = cards.ToDictionary(c => c.InstanceId!, c => c.Value.GetBoolean(), StringComparer.OrdinalIgnoreCase);
        Assert.False(byTower["GlueGunner"]);
        Assert.True(byTower["HeliPilot"]);
        Assert.False(byTower["MonkeyAce"]);
        Assert.False(byTower["Alchemist"]);
    }

    [Fact]
    public void DoesNotFalseMatchOnBlackedOutCollectionFixture()
    {
        var reader = new VisionReader();
        using var bitmap = new Bitmap(FixturePath("collection-collect.jpg"));
        var snapshot = reader.Read(bitmap);

        Assert.Equal("recognized", snapshot.Status);
        Assert.Equal("collection_event", snapshot.PageId);
        Assert.DoesNotContain(snapshot.Controls, c => c.Id == "featuredInsta");
    }

    [Fact]
    public void PrioritySelectionPicksHigherPriorityUnselectedCardAndSkipsWhenAlreadySelected()
    {
        var controls = new[]
        {
            new VisionControl("featuredInsta", "GlueGunner", new Rectangle(1393, 362, 83, 84), "available", true, JsonSerializer.SerializeToElement(false)),
            new VisionControl("featuredInsta", "HeliPilot", new Rectangle(1518, 362, 83, 84), "available", true, JsonSerializer.SerializeToElement(true)),
            new VisionControl("featuredInsta", "MonkeyAce", new Rectangle(1393, 475, 83, 84), "available", true, JsonSerializer.SerializeToElement(false)),
            new VisionControl("featuredInsta", "Alchemist", new Rectangle(1518, 475, 83, 84), "available", true, JsonSerializer.SerializeToElement(false)),
        };

        // Disabled -> do not click
        Assert.False(GameUiActionExecutor.TrySelectFeaturedInstaToClick(
            controls, false, ["Alchemist", "HeliPilot"], out _, out _));

        // Higher priority (Alchemist) is unselected -> click Alchemist
        Assert.True(GameUiActionExecutor.TrySelectFeaturedInstaToClick(
            controls, true, ["SuperMonkey", "Alchemist", "HeliPilot"], out var target, out var actionId));
        Assert.Equal("Alchemist", target?.InstanceId);
        Assert.Equal("featuredInsta.Alchemist", actionId);

        // Highest priority match (HeliPilot) is already selected -> return false to proceed to Collect
        Assert.False(GameUiActionExecutor.TrySelectFeaturedInstaToClick(
            controls, true, ["SuperMonkey", "HeliPilot", "Alchemist"], out _, out _));

        // None of the 4 cards match priority list -> return false to proceed randomly
        Assert.False(GameUiActionExecutor.TrySelectFeaturedInstaToClick(
            controls, true, ["SuperMonkey", "BananaFarm"], out _, out _));
    }

    [Fact]
    public void NormalizesFeaturedInstaPriorityList()
    {
        var normalized = ConfigurationService.NormalizeFeaturedInstaPriority(
            ["supermonkey", "BananaFarm", "SuperMonkey", "NotATower", "", "mermonkey"]);
        Assert.Equal(["SuperMonkey", "BananaFarm", "MerMonkey"], normalized);
    }
}
