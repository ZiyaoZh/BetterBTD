using Btd6.AutoVision;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.GameElements;
using BetterBTD.Services.Tasks.Input;
using System.Globalization;

namespace BetterBTD.Services.Tasks.AutoTasks;

internal static class MonkeyXpWarehouse
{
    public static async Task<string?> FindNextAsync(AutoTaskRuntimeState state, string? previousId, CancellationToken cancellationToken)
    {
        await WaitHomeAsync(cancellationToken);
        for (int attempt = 0; attempt < 3; attempt++)
        {
            await ClickAsync(322, 954, cancellationToken);
            var page = await ReadAsync(v => IsInventory(v) || IsHome(v), cancellationToken);
            if (IsInventory(page)) break;
        }
        var locked = new List<string>();
        var ids = MonkeyXpCatalog.Ids.OrderByDescending(id => id == previousId);
        foreach (var id in ids)
        {
            var tower = Enum.Parse<MonkeyTowerType>(id);
            var (tab, card) = Position(tower);
            var name = GameElementCatalog.GetMonkeyTowerDisplayName(tower);
            var message = string.Format(LocalizationService.Instance.T("Tasks.MonkeyXp.Check"), name);
            if (state.NavigationCheckpoint is { } checkpoint)
                await checkpoint(message, cancellationToken);
            var towerCard = await FindCardAsync(tab, card, cancellationToken);
            if (towerCard?.Availability == "locked")
            {
                locked.Add(name);
                continue;
            }

            if (towerCard?.CanClick != true) throw Unknown();
            await OpenTreeAsync(tab, card, towerCard, cancellationToken);
            var complete = await UpgradeAsync(state, message, tab, card, cancellationToken);
            await LeaveTreeAsync(cancellationToken);
            if (!complete)
            {
                await ReturnHomeAsync(cancellationToken);
                return id;
            }
        }

        await ReturnHomeAsync(cancellationToken);
        if (locked.Count != 0)
            throw new InvalidOperationException(string.Format(LocalizationService.Instance.T("Tasks.MonkeyXp.Locked"),
                string.Join(", ", locked)));
        return null;
    }

    internal static (string Tab, string Card) Position(MonkeyTowerType tower)
    {
        var category = GameElementCatalog.MonkeyTowers.Single(item => item.Type == tower).Category;
        var cards = GameElementCatalog.MonkeyTowers.Where(item => item.Category == category).Select(item => item.Type).ToList();
        return (((int)category).ToString(CultureInfo.InvariantCulture), cards.IndexOf(tower).ToString(CultureInfo.InvariantCulture));
    }

    private static bool IsInventory(VisionSnapshot vision) => vision is { PageId: "monkey_inventory", PopupId: null };

    private static Task<VisionControl?> FindCardAsync(string tab, string card, CancellationToken token) =>
        FindCardAsync(tab, card, GameUiStateService.Instance.CaptureSnapshotAsync, ClickAsync, token);

    private static async Task<VisionControl?> FindCardAsync(string tab, string card,
        Func<CancellationToken, Task<GameUiSnapshot>> capture, Func<VisionControl, CancellationToken, Task> click,
        CancellationToken token)
    {
        var inventory = await ReadAsync(IsInventory, capture, click, token);
        var category = inventory.Controls.SingleOrDefault(c => c.Id == "category" && c.InstanceId == tab);
        if (category?.CanClick != true) throw Unknown();
        if (category.Value.GetString() != "true")
        {
            await click(category, token);
            inventory = await ReadAsync(v => IsInventory(v) && v.Controls.Any(c =>
                c.Id == "category" && c.InstanceId == tab && c.Value.GetString() == "true"), capture, click, token);
        }

        return inventory.Controls.SingleOrDefault(c => c.Id == "tower" && c.InstanceId == card);
    }

    // An inventory entry animation can swallow the first card click. Retry only
    // while the inventory is still visible, never on an unknown destination.
    private static Task OpenTreeAsync(string tab, string card, VisionControl initialCard, CancellationToken token) =>
        OpenTreeAsync(tab, card, initialCard, GameUiStateService.Instance.CaptureSnapshotAsync, ClickAsync, token);

    internal static async Task OpenTreeAsync(string tab, string card, VisionControl initialCard,
        Func<CancellationToken, Task<GameUiSnapshot>> capture, Func<VisionControl, CancellationToken, Task> click,
        CancellationToken token)
    {
        var target = initialCard;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (!target.CanClick) throw Unknown();
            await click(target, token);
            var page = await ReadAsync(v => IsInventory(v) || v is { PageId: "monkey_upgrades" }, capture, click, token);
            if (page.PageId == "monkey_upgrades") return;
            target = await FindCardAsync(tab, card, capture, click, token) ?? throw Unknown();
        }
        await ReadAsync(v => v is { PageId: "monkey_upgrades" }, capture, click, token);
    }

    internal enum UpgradeAction { Wait, Unlock, Dismiss, Reopen, Complete }

    internal static UpgradeAction Decide(VisionSnapshot vision, bool afterUnlock = false)
    {
        if (vision is not { Status: "recognized", PageId: "monkey_upgrades" }) return UpgradeAction.Wait;
        if (vision.PopupId is not null)
            return vision.PopupId == "insufficient_xp" && vision.Controls.Any(c => c.Id == "dismiss" && c.CanClick)
                ? UpgradeAction.Dismiss : UpgradeAction.Wait;
        if (vision.Controls.Any(c => c.Id == "unlockUpgrade" && c.CanClick)) return UpgradeAction.Unlock;
        if (!vision.Controls.Any(c => c.Id == "unlocked")) return UpgradeAction.Wait;
        // The last purchase may still be selected even when other upgrades remain.
        return afterUnlock ? UpgradeAction.Reopen : UpgradeAction.Complete;
    }

    private static async Task<bool> UpgradeAsync(AutoTaskRuntimeState state, string message, string tab, string card,
        CancellationToken token)
    {
        bool afterUnlock = false;
        // Allow one reopen per purchase plus retries for clicks swallowed by animations.
        for (int attempt = 0; attempt < 36; attempt++)
        {
            if (state.NavigationCheckpoint is { } checkpoint)
                await checkpoint(message, token);
            var vision = await ReadAsync(v => Decide(v) != UpgradeAction.Wait, token);
            switch (Decide(vision, afterUnlock))
            {
                case UpgradeAction.Complete:
                    return true;
                case UpgradeAction.Reopen:
                    await LeaveTreeAsync(token);
                    var target = await FindCardAsync(tab, card, token);
                    if (target?.CanClick != true) throw Unknown();
                    await OpenTreeAsync(tab, card, target, token);
                    afterUnlock = false;
                    break;
                case UpgradeAction.Dismiss:
                    await ClickAsync(vision.Controls.Single(c => c.Id == "dismiss"), token);
                    await ReadAsync(v => v is { PageId: "monkey_upgrades", PopupId: null }, token);
                    return false;
                case UpgradeAction.Unlock:
                    await ClickAsync(vision.Controls.Single(c => c.Id == "unlockUpgrade"), token);
                    afterUnlock = true;
                    break;
            }
        }
        throw Unknown();
    }

    private static InvalidOperationException Unknown() => new(LocalizationService.Instance.T("Tasks.MonkeyXp.Unknown"));

    private static Task<VisionSnapshot> ReadAsync(Func<VisionSnapshot, bool> expected, CancellationToken token) =>
        ReadAsync(expected, GameUiStateService.Instance.CaptureSnapshotAsync, ClickAsync, token);

    internal static async Task<VisionSnapshot> ReadAsync(Func<VisionSnapshot, bool> expected,
        Func<CancellationToken, Task<GameUiSnapshot>> capture, Func<VisionControl, CancellationToken, Task> click,
        CancellationToken token, string errorKey = "Tasks.MonkeyXp.Unknown")
    {
        // The warehouse visit runs inside one strategy decision, outside the runner's popup loop.
        var after = DateTimeOffset.UtcNow;
        int dismissals = 0;
        for (int attempt = 0; attempt < 32; attempt++)
        {
            await Task.Delay(120, token);
            var snapshot = await capture(token);
            if (snapshot.CapturedAt <= after || snapshot.Vision is not { Status: "recognized" } vision)
                continue;
            if (vision.PopupId == "dlc_offer")
            {
                if (vision.Controls is [{ Id: "dismiss", CanClick: true, Bounds: { Width: > 0, Height: > 0 } } close])
                {
                    if (++dismissals > 3) throw Unknown();
                    await click(close, token);
                    after = DateTimeOffset.UtcNow;
                    attempt = -1;
                }
                continue;
            }
            if (expected(vision)) return vision;
        }
        throw new InvalidOperationException(LocalizationService.Instance.T(errorKey));
    }

    private static Task ClickAsync(VisionControl control, CancellationToken token) =>
        ClickAsync(control.Bounds.Left + control.Bounds.Width / 2, control.Bounds.Top + control.Bounds.Height / 2, token);

    private static async Task ClickAsync(int x, int y, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var input = ScriptInputSimulationService.Instance;
        input.PrepareTargetWindowForInput();
        input.ClickMouseAtScriptCoordinate(x, y, holdMilliseconds: 110);
        await Task.Delay(180, token);
        input.MoveMouseToScriptCoordinate(1650, 870);
        await Task.Delay(650, token);
    }

    // An unlock animation can swallow the first Back click. Retry only while
    // the upgrade tree is still visible, never on an unknown destination.
    private static async Task LeaveTreeAsync(CancellationToken token)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            var page = await ReadAsync(v => IsInventory(v) || v is { PageId: "monkey_upgrades", PopupId: null }, token);
            if (IsInventory(page)) return;
            await ClickAsync(page.Controls.Single(c => c.Id == "back" && c.CanClick), token);
        }
        await ReadAsync(IsInventory, token);
    }

    private static async Task ReturnHomeAsync(CancellationToken token)
    {
        var inventory = await ReadAsync(IsInventory, token);
        await ClickAsync(inventory.Controls.Single(c => c.Id == "back" && c.CanClick), token);
        await WaitHomeAsync(token);
    }

    private static bool IsHome(VisionSnapshot vision) => vision is { PageId: "home", PopupId: null };

    private static Task WaitHomeAsync(CancellationToken token) =>
        ReadAsync(IsHome, GameUiStateService.Instance.CaptureSnapshotAsync, ClickAsync, token, "Tasks.MonkeyXp.ExpectedHome");
}
