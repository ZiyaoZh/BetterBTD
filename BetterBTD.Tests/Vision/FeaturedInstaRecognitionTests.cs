using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Btd6.AutoVision;
using BetterBTD.Core.AutoTasks.Runtime;
using BetterBTD.Helpers;
using BetterBTD.Models;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.GameElements;
using BetterBTD.Services.Settings;
using BetterBTD.Services.Tasks.AutoTasks;
using BetterBTD.Services.Tasks.Input;
using BetterBTD.Tests.TestDoubles;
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
    public void RecognizesAllFourFeaturedInstasWithSmallPixelShift()
    {
        var reader = new VisionReader();
        using var source = new Bitmap(FixturePath("collection-featured-selected.jpg"));
        using var shifted = new Bitmap(source);
        using (var g = Graphics.FromImage(shifted))
        {
            // Shift the right-side Featured Insta panel by (+3, +3) px to simulate slight animation/layout offset
            var panelRect = new Rectangle(1340, 320, 320, 290);
            g.DrawImage(source, new Rectangle(panelRect.X + 3, panelRect.Y + 3, panelRect.Width, panelRect.Height), panelRect, GraphicsUnit.Pixel);
        }

        var snapshot = reader.Read(shifted);
        Assert.Equal("recognized", snapshot.Status);
        Assert.Equal("collection_event", snapshot.PageId);

        var cards = snapshot.Controls.Where(c => c.Id == "featuredInsta").ToArray();
        Assert.Equal(4, cards.Length);
        var byTower = cards.ToDictionary(c => c.InstanceId!, c => c.Value.GetBoolean(), StringComparer.OrdinalIgnoreCase);
        Assert.False(byTower["GlueGunner"]);
        Assert.True(byTower["HeliPilot"]);
        Assert.False(byTower["MonkeyAce"]);
        Assert.False(byTower["Alchemist"]);
    }

    [Fact]
    public async Task ExecutorWaitsForAllFourFeaturedInstasBeforeActingAndDoesNotFallbackToLowerPriorityDuringStateFlip()
    {
        var targets = new List<string>();
        var dispatcher = new RecordingInputSimulationCommandDispatcher();
        var input = new ScriptInputSimulationService(new FakeScriptInputSimulationEnvironment(
            new GameWindowInfo((nint)123, "test", new NativeWindowBounds(0, 0, 1920, 1080),
                new NativeWindowBounds(0, 0, 1920, 1080), 1d)), dispatcher);
        var executor = new GameUiActionExecutor(input, () => (true, ["BananaFarm", "HeliPilot"]));
        var state = new AutoTaskRuntimeState(new AutoTaskRequest
        {
            Kind = AutoTaskKind.Collection,
            StageTarget = new StageEntryTarget { Map = GameMapType.Logs, Difficulty = StageDifficulty.Easy, Mode = StageMode.Standard }
        })
        {
            NavigationTargetSelected = (_, c) => targets.Add(c.InstanceId is null ? c.Id : $"{c.Id}:{c.InstanceId}")
        };

        var collect = new VisionControl("collect", null, new Rectangle(834, 627, 250, 94), "available", true, default);
        var farmUnselected = new VisionControl("featuredInsta", "BananaFarm", new Rectangle(1393, 362, 83, 84), "available", true, JsonSerializer.SerializeToElement(false));
        var farmSelected = new VisionControl("featuredInsta", "BananaFarm", new Rectangle(1393, 362, 83, 84), "available", true, JsonSerializer.SerializeToElement(true));
        var heliUnselected = new VisionControl("featuredInsta", "HeliPilot", new Rectangle(1518, 362, 83, 84), "available", true, JsonSerializer.SerializeToElement(false));
        var aceUnselected = new VisionControl("featuredInsta", "MonkeyAce", new Rectangle(1393, 475, 83, 84), "available", true, JsonSerializer.SerializeToElement(false));
        var alchUnselected = new VisionControl("featuredInsta", "Alchemist", new Rectangle(1518, 475, 83, 84), "available", true, JsonSerializer.SerializeToElement(false));

        var t0 = DateTimeOffset.UtcNow.AddSeconds(5);

        // Frame 1: only 3 cards visible (BananaFarm not stabilized yet) -> MUST wait, NOT click HeliPilot or collect
        var f1 = GameUiStateService.Observe(new VisionSnapshot("recognized", "collection_event", null, [collect, heliUnselected, aceUnselected, alchUnselected]), 1, t0);
        await executor.ExecuteAsync(state, f1);
        Assert.Empty(targets);

        // Frame 2: all 4 cards visible, BananaFarm unselected -> clicks BananaFarm
        var f2 = GameUiStateService.Observe(new VisionSnapshot("recognized", "collection_event", null, [collect, farmUnselected, heliUnselected, aceUnselected, alchUnselected]), 2, t0.AddMilliseconds(200));
        await executor.ExecuteAsync(state, f2);
        Assert.Equal(["featuredInsta:BananaFarm"], targets);

        // Frame 3: BananaFarm just changed state so temporal stabilization temporarily drops it (3/4 cards) -> MUST wait, NOT click HeliPilot or collect
        var f3 = GameUiStateService.Observe(new VisionSnapshot("recognized", "collection_event", null, [collect, heliUnselected, aceUnselected, alchUnselected]), 3, t0.AddMilliseconds(500));
        await executor.ExecuteAsync(state, f3);
        Assert.Equal(["featuredInsta:BananaFarm"], targets);

        // Frame 4: all 4 cards stabilized with BananaFarm selected -> clicks collect
        var f4 = GameUiStateService.Observe(new VisionSnapshot("recognized", "collection_event", null, [collect, farmSelected, heliUnselected, aceUnselected, alchUnselected]), 4, t0.AddMilliseconds(700));
        await executor.ExecuteAsync(state, f4);
        Assert.Equal(["featuredInsta:BananaFarm", "collect"], targets);
    }

    [Fact]
    public void CountsRecognizedClickableFeaturedInstas()
    {
        var controls = new[]
        {
            new VisionControl("collect", null, new Rectangle(834, 627, 250, 94), "available", true, default),
            new VisionControl("featuredInsta", "GlueGunner", new Rectangle(1393, 362, 83, 84), "available", true, JsonSerializer.SerializeToElement(false)),
            new VisionControl("featuredInsta", "HeliPilot", new Rectangle(1518, 362, 83, 84), "available", true, JsonSerializer.SerializeToElement(true)),
            new VisionControl("featuredInsta", "MonkeyAce", new Rectangle(1393, 475, 83, 84), "available", true, JsonSerializer.SerializeToElement(false)),
        };

        Assert.Equal(3, GameUiActionExecutor.CountRecognizedFeaturedInstas(controls));
    }

    [Fact]
    public void NormalizesFeaturedInstaPriorityList()
    {
        var normalized = ConfigurationService.NormalizeFeaturedInstaPriority(
            ["supermonkey", "BananaFarm", "SuperMonkey", "NotATower", "", "mermonkey"]);
        Assert.Equal(["SuperMonkey", "BananaFarm", "MerMonkey"], normalized);
    }
}
