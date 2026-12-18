using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.GameElements;
using BetterBTD.Services.Tasks.AutoTasks;
using Btd6.AutoVision;
using System.Drawing;
using static BetterBTD.Services.Tasks.AutoTasks.MonkeyXpWarehouse;

namespace BetterBTD.Tests.AutoTasks;

public sealed class MonkeyXpWarehouseTests
{
    [Fact]
    public void CardsMatchInventorySlots()
    {
        Assert.Equal(("0", "0"), Position(MonkeyTowerType.DartMonkey));
        Assert.Equal(("0", "2"), Position(MonkeyTowerType.BombShooter));
        Assert.Equal(("1", "1"), Position(MonkeyTowerType.MonkeySub));
        Assert.Equal(("2", "6"), Position(MonkeyTowerType.Skywarden));
        Assert.Equal(("3", "5"), Position(MonkeyTowerType.Bloonscrapper));
        Assert.Equal(GameElementCatalog.MonkeyTowers.Count,
            GameElementCatalog.MonkeyTowers.Select(item => Position(item.Type)).Distinct().Count());
    }

    [Theory]
    [InlineData("monkey-inventory", "monkey_inventory", "Wait")]
    [InlineData("monkey-bomb", "monkey_upgrades", "Unlock")]
    [InlineData("monkey-paragon", "monkey_upgrades", "Unlock")]
    [InlineData("monkey-insufficient", "monkey_upgrades", "Dismiss")]
    [InlineData("monkey-learned", "monkey_upgrades", "Complete")]
    [InlineData("monkey-paragon-learned", "monkey_upgrades", "Complete")]
    [InlineData("monkey-paragon-learned", "monkey_upgrades", "Reopen", true)]
    [InlineData("dart-upgrades-zh", "monkey_upgrades", "Unlock")]
    [InlineData("dart-fifth-zh", "monkey_upgrades", "Unlock")]
    [InlineData("dart-affordable-zh", "monkey_upgrades", "Unlock")]
    [InlineData("dart-learned-zh", "monkey_upgrades", "Reopen", true)]
    public void UsesOnlyUpgradePanelAndPopup(string file, string page, string action, bool afterUnlock = false)
    {
        using var image = new Bitmap(Path.Combine(AppContext.BaseDirectory, "Vision", "Fixtures", file + ".jpg"));
        var vision = new VisionReader().Read(image);
        var snapshot = GameUiStateService.Observe(vision, 1, DateTimeOffset.UtcNow);
        Assert.NotEqual(GameUiStateId.Unknown, snapshot.State);
        Assert.Equal(page, vision.PageId);
        Assert.Equal(action, Decide(vision, afterUnlock).ToString());
        if (page == "monkey_inventory")
        {
            Assert.Contains(vision.Controls, c => c.Id == "tower" && c.InstanceId == "2" && c.CanClick &&
                c.Bounds.Contains(1116, 288));
            Assert.Contains(vision.Controls, c => c.Id == "tower" && c.InstanceId == "6" && !c.CanClick);
        }
        else if (action == "Unlock")
        {
            Assert.Contains(vision.Controls, c => c.Id == "unlockUpgrade" && c.Bounds.Contains(342, 735));
            Assert.Equal(UpgradeAction.Wait, Decide(vision with { PopupId = "unexpected" }));
            Assert.Equal(UpgradeAction.Wait, Decide(vision with { Status = "transitioning" }));
        }
    }

    [Fact]
    public async Task OfferDuringInventoryVisitClosesOnceAndRequiresFreshInventory()
    {
        using var image = new Bitmap(Path.Combine(AppContext.BaseDirectory, "Vision", "Fixtures", "dlc-offer-zh.jpg"));
        var reader = new VisionReader();
        reader.Observe(image, 0);
        var offer = reader.Observe(image, 120);
        Assert.Equal("dlc_offer", offer.PopupId);
        Assert.Equal(UpgradeAction.Wait, Decide(offer));
        var inventory = new VisionSnapshot("recognized", "monkey_inventory", null, []);
        var clicks = new List<VisionControl>();
        int frame = 0;
        Task<GameUiSnapshot> Capture(CancellationToken token)
        {
            var vision = ++frame switch
            {
                1 => offer with { Status = "transitioning" },
                2 => offer with { Controls = [] },
                3 or 4 => offer,
                _ => inventory
            };
            var at = frame is 4 or 5 ? DateTimeOffset.MinValue : DateTimeOffset.UtcNow;
            return Task.FromResult(GameUiStateService.Observe(vision, frame, at));
        }

        var result = await ReadAsync(v => v.PageId == "monkey_inventory", Capture, (button, _) =>
        {
            Assert.Equal(3, frame);
            clicks.Add(button);
            return Task.CompletedTask;
        }, CancellationToken.None);

        Assert.Same(inventory, result);
        Assert.Equal(6, frame);
        var close = Assert.Single(clicks);
        Assert.Equal("dismiss", close.Id);
        Assert.True(close.Bounds.Contains(230, 176));
    }

    [Fact]
    public async Task OpenTreeRetriesWhenInventoryStaysVisible()
    {
        using var image = new Bitmap(Path.Combine(AppContext.BaseDirectory, "Vision", "Fixtures", "monkey-inventory.jpg"));
        var inventory = new VisionReader().Read(image);
        var upgrades = new VisionSnapshot("recognized", "monkey_upgrades", null, []);
        var card = Assert.Single(inventory.Controls, c => c.Id == "tower" && c.InstanceId == "0");
        var clicks = new List<VisionControl>();
        int frame = 0;

        await OpenTreeAsync("0", "0", card, _ =>
        {
            var vision = clicks.Count < 2 ? inventory : upgrades;
            return Task.FromResult(GameUiStateService.Observe(vision, ++frame, DateTimeOffset.UtcNow));
        }, (button, _) =>
        {
            clicks.Add(button);
            return Task.CompletedTask;
        }, CancellationToken.None);

        Assert.Equal(2, clicks.Count);
        Assert.All(clicks, clicked =>
        {
            Assert.Equal("tower", clicked.Id);
            Assert.Equal("0", clicked.InstanceId);
        });
    }

    [Fact]
    public void MissingButtonDoesNotMeanComplete()
    {
        Assert.Equal(UpgradeAction.Wait, Decide(new("recognized", "monkey_upgrades", null, [])));
        Assert.Equal(UpgradeAction.Wait, Decide(new("recognized", "monkey_upgrades", "insufficient_xp", [])));
    }
}
