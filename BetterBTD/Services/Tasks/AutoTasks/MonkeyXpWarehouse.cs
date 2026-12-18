using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.GameElements;
using BetterBTD.Services.Start.Capture;
using BetterBTD.Services.Tasks.CaptureAnalysis;
using BetterBTD.Services.Tasks.Input;
using System.Drawing;

namespace BetterBTD.Services.Tasks.AutoTasks;

internal static class MonkeyXpWarehouse
{
    // Coordinates measured in the 1280x720 game client. Input uses 1920x1080.
    private static readonly int[] Tabs = [388, 556, 724, 892];
    private static readonly int[] Columns = [415, 550, 686, 822, 958];
    private static readonly int[] Rows = [216, 363, 507];
    private static readonly Point Back = new(50, 38);
    private static readonly Point Unlock = new(165, 493);

    public static async Task<string?> FindNextAsync(AutoTaskRuntimeState state, string? previousId, CancellationToken cancellationToken)
    {
        await WaitHomeAsync(cancellationToken);
        for (int attempt = 0; attempt < 3; attempt++)
        {
            await ClickAsync(new(215, 636), cancellationToken);
            var snapshot = await GameUiStateService.Instance.CaptureSnapshotAsync(cancellationToken);
            if (snapshot.State != GameUiStateId.MainMenu || snapshot.Vision?.PopupId is not null) break;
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
            var current = await ReadAsync(ActiveTab, value => value >= 0, cancellationToken);
            if (current != tab)
                await ClickAsync(new(Tabs[tab], 650), cancellationToken);

            var isLocked = await ReadAsync(image => ActiveTab(image) == tab ? Locked(image, card) : (bool?)null,
                value => value.HasValue, cancellationToken);
            if (isLocked == true)
            {
                locked.Add(name);
                continue;
            }

            await ClickAsync(card, cancellationToken);
            var complete = await UpgradeAsync(state, message, cancellationToken);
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

    internal static (int Tab, Point Card) Position(MonkeyTowerType tower)
    {
        var category = GameElementCatalog.MonkeyTowers.Single(item => item.Type == tower).Category;
        var cards = GameElementCatalog.MonkeyTowers.Where(item => item.Category == category).Select(item => item.Type).ToList();
        int index = cards.IndexOf(tower);
        int count = index < 4 ? 4 : cards.Count - 4;
        return ((int)category, new(640 + (2 * (index % 4) - count + 1) * 104, index < 4 ? 192 : 416));
    }

    private static async Task<bool> UpgradeAsync(AutoTaskRuntimeState state, string message, CancellationToken token)
    {
        var insufficient = new HashSet<Point>();
        for (int attempt = 0; attempt <= 15; attempt++)
        {
            if (state.NavigationCheckpoint is { } checkpoint)
                await checkpoint(message, token);
            var decision = await ReadAsync(image => Analyze(image, insufficient), value => value.Known, token);
            if (decision.Next is not Point node)
                return decision.Complete;

            if (!decision.Selected)
                await ClickAsync(node, token);

            var affordable = await ReadAsync(image =>
            {
                if (!IsTree(image) || !Selected(image, node) || Count(image, Unlock, 14, Green) <= 40)
                    return (bool?)null;
                if (State(image, node) == NodeState.Available) return true;
                if (State(image, node) != NodeState.HiddenFifth) return null;
                var xp = Btd6.AutoVision.VisionReader.ReadUpgradeXp(image);
                return xp is { } value ? value.Balance >= value.Cost : null;
            }, ready => ready.HasValue, token);
            if (affordable == false)
            {
                insufficient.Add(node);
                continue;
            }
            await ClickAsync(Unlock, token);
            await ReadAsync(image => IsTree(image) && State(image, node) == NodeState.Learned, learned => learned, token);
        }

        throw new InvalidOperationException(LocalizationService.Instance.T("Tasks.MonkeyXp.Unknown"));
    }

    internal readonly record struct Decision(bool Known, bool Complete, Point? Next, bool Selected);

    internal static Decision Analyze(Bitmap image, HashSet<Point>? insufficient = null)
    {
        if (!IsTree(image)) return default;
        bool complete = true;
        foreach (int y in Rows)
        {
            foreach (int x in Columns)
            {
                Point point = new(x, y);
                var state = State(image, point);
                if (state == NodeState.Learned) continue;
                if (state == NodeState.HiddenFifth && insufficient?.Contains(point) != true)
                    return new(true, false, point, Selected(image, point));
                if (state == NodeState.Available) return new(true, false, point, Selected(image, point));
                if (state == NodeState.Unknown) return default;
                complete = false;
                break;
            }
        }

        return new(true, complete, null, false);
    }

    private enum NodeState { Unknown, Available, Learned, Insufficient, HiddenFifth }

    private static NodeState State(Bitmap image, Point center)
    {
        // Sample the outer band to avoid the tower art and the white selection outline.
        int green = 0, blue = 0, red = 0;
        foreach (var color in Ring(image, center, 44))
        {
            if (Green(color)) green++;
            if (Cyan(color)) blue++;
            if (color.R > 176 && color.G < 110 && color.B < 60) red++;
        }
        // The fifth tier keeps its gold rim after learning. Only the closed-eye
        // emblem in the center is replaced with tower art.
        if (center.X == Columns[^1] && Ring(image, center, 46).Count(Yellow) >= 10)
        {
            int gold = Count(image, center, 34, Yellow);
            return gold > 550 ? NodeState.HiddenFifth : NodeState.Learned;
        }
        if (green >= 12) return NodeState.Available;
        if (red >= 12) return NodeState.Insufficient;
        return blue >= 12 ? NodeState.Learned : NodeState.Unknown;
    }

    private static bool Selected(Bitmap image, Point center) =>
        Ring(image, center, 55).Count(White) >= 14;

    private static IEnumerable<Color> Ring(Bitmap image, Point center, int radius)
    {
        for (int i = 0; i < 48; i++)
        {
            var angle = i * Math.PI / 24;
            yield return image.GetPixel(center.X + (int)Math.Round(Math.Cos(angle) * radius),
                center.Y + (int)Math.Round(Math.Sin(angle) * radius));
        }
    }

    private static bool Cyan(Color c) => c.B > 186 && c.G > 120 && c.R < 95;
    private static bool Green(Color c) => c.G > 148 && c.R < 145 && c.B < 75 && c.G > c.R + 65;
    private static bool White(Color c) => c.R > 225 && c.G > 225 && c.B > 225;
    private static bool Yellow(Color c) => c.R > 193 && c.G > 138 && c.B < 65;
    private static bool HasBack(Bitmap image) => Count(image, Back, 22, Cyan) > 120;
    private static bool IsTree(Bitmap image) => HasBack(image) &&
        Count(image, new(295, 41), 14, Yellow) > 50 && Count(image, new(985, 41), 14, Yellow) > 50;

    internal static int ActiveTab(Bitmap image)
    {
        if (!HasBack(image)) return -1;
        for (int i = 0; i < Tabs.Length; i++)
        {
            if (Count(image, new(Tabs[i], 601), 8, White) > 12 &&
                Count(image, new(Tabs[i] - 51, 650), 8, White) > 10)
                return i;
        }
        return -1;
    }

    internal static bool Locked(Bitmap image, Point center) =>
        Count(image, new(center.X, center.Y + 10), 17, Yellow) > 125;

    private static int Count(Bitmap image, Point center, int radius, Func<Color, bool> predicate)
    {
        int count = 0;
        for (int y = center.Y - radius; y <= center.Y + radius; y += 2)
        for (int x = center.X - radius; x <= center.X + radius; x += 2)
            if (predicate(image.GetPixel(x, y))) count++;
        return count;
    }

    private static async Task<T> ReadAsync<T>(Func<Bitmap, T> analyze, Func<T, bool> expected, CancellationToken token)
    {
        var after = DateTimeOffset.UtcNow;
        long? sequence = null;
        for (int attempt = 0; attempt < 32; attempt++)
        {
            await Task.Delay(120, token);
            if (!GameCaptureService.Instance.TryReadFrame(sequence, out var frame, out var info) || frame is null)
                continue;
            using (frame)
            {
                sequence = info.Sequence;
                if (info.CapturedAt <= after || Math.Abs(frame.Width / (double)frame.Height - 16d / 9) > 0.01)
                    continue;
                var result = AutoVisionFrames.WithBitmap(frame, bitmap =>
                {
                    using var normalized = new Bitmap(bitmap, 1280, 720);
                    return analyze(normalized);
                });
                if (expected(result)) return result;
            }
        }
        throw new InvalidOperationException(LocalizationService.Instance.T("Tasks.MonkeyXp.Unknown"));
    }

    private static async Task ClickAsync(Point point, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var input = ScriptInputSimulationService.Instance;
        input.PrepareTargetWindowForInput();
        input.ClickMouseAtScriptCoordinate(point.X * 1.5, point.Y * 1.5, holdMilliseconds: 110);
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
            await ClickAsync(Back, token);
            if (await ReadAsync(Classify, page => page != Page.Unknown, token) == Page.Inventory) return;
        }
        throw new InvalidOperationException(LocalizationService.Instance.T("Tasks.MonkeyXp.Unknown"));
    }

    private enum Page { Unknown, Inventory, Tree }

    private static Page Classify(Bitmap image) =>
        IsTree(image) ? Page.Tree : ActiveTab(image) >= 0 ? Page.Inventory : Page.Unknown;

    internal static async Task RecoverAsync(CancellationToken token)
    {
        if (!GameCaptureService.Instance.TryReadFrame(null, out var frame, out _) || frame is null) return;
        Page page;
        using (frame)
        {
            if (Math.Abs(frame.Width / (double)frame.Height - 16d / 9) > 0.01) return;
            page = AutoVisionFrames.WithBitmap(frame, bitmap =>
            {
                using var normalized = new Bitmap(bitmap, 1280, 720);
                return Classify(normalized);
            });
        }
        if (page == Page.Unknown) return;
        if (page == Page.Tree)
        {
            await ReadAsync(IsTree, visible => visible, token);
            await LeaveTreeAsync(token);
        }
        await ReadAsync(ActiveTab, tab => tab >= 0, token);
        await ReturnHomeAsync(token);
    }

    private static async Task ReturnHomeAsync(CancellationToken token)
    {
        await ClickAsync(Back, token);
        await WaitHomeAsync(token);
    }

    private static async Task WaitHomeAsync(CancellationToken token)
    {
        for (int i = 0; i < 30; i++)
        {
            var snapshot = await GameUiStateService.Instance.CaptureSnapshotAsync(token);
            if (snapshot.State == GameUiStateId.MainMenu) return;
            await Task.Delay(150, token);
        }
        throw new InvalidOperationException(LocalizationService.Instance.T("Tasks.MonkeyXp.ExpectedHome"));
    }
}
