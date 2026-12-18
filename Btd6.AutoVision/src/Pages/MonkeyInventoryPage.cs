internal sealed class MonkeyUpgradesPage() : BasicPage("monkey_upgrades", new Button("back", "返回"),
    new StateButton("unlockUpgrade", "解锁升级"), new TextLabel("unlocked", "已解锁"))
{
    protected override IReadOnlyList<GamePopup> DeclaredPopups { get; } =
        [new GamePopup("insufficient_xp", new Button("dismiss", "关闭"))];
}

internal sealed class MonkeySlot(string id, string prefix) : Button(id, prefix)
{
    public override bool Repeated => true;
    public override bool Matches(VisualControl visual) => visual.Label.StartsWith(Label, StringComparison.Ordinal);
    protected override string InstanceId(VisualControl visual) => visual.Label[Label.Length..];
    public override Type ValueType => typeof(string);
    protected override object? ReadValue(VisualControl visual) => visual.State is "锁定" ? null : visual.State;
}

internal sealed class MonkeyInventoryPage() : BasicPage("monkey_inventory", new Button("back", "返回"),
    new MonkeySlot("category", "猴子分类"), new MonkeySlot("tower", "猴子卡片"))
{
    private static readonly int[] Tabs = [388, 556, 724, 892];
    private static readonly VisualControl Back = new("返回", new(33, 15, 84, 84), null);

    // Sample in 1280 x 720 client coordinates. Output controls use 1920 x 1080.
    public static Detection? Read(Bitmap image)
    {
        Color Pixel(int x, int y) => image.GetPixel(x * image.Width / 1280, y * image.Height / 720);
        int Count(int x, int y, int radius, Func<Color, bool> match)
        {
            int count = 0;
            for (int j = y - radius; j <= y + radius; j += 2)
                for (int i = x - radius; i <= x + radius; i += 2)
                    if (match(Pixel(i, j))) count++;
            return count;
        }

        static bool White(Color c) => c.R > 220 && c.G > 220 && c.B > 220;
        static bool Gold(Color c) => c.R > 193 && c.G > 138 && c.B < 65;
        static bool Green(Color c) => c.G > 150 && c.G > c.R + 65 && c.B < 85;
        static bool Panel(Color c) => c.B > 185 && c.B > c.G + 30 && c.G > c.R + 30;
        // Dimmed page arrows plus the green ribbon and blue message panel.
        if (Pixel(295, 41) is { R: > 85 and < 170, B: < 50 } &&
            Pixel(985, 41) is { R: > 85 and < 170, B: < 50 } &&
            Green(Pixel(435, 265)) && Green(Pixel(840, 265)) &&
            Panel(Pixel(380, 420)) && Panel(Pixel(900, 420)))
            return new("monkey_upgrades", "XP 不足", [new("关闭", new(900, 900, 120, 60), null)], "insufficient_xp");

        if (Pixel(38, 22).B < 150 || Count(50, 38, 22, c => c.B > 186 && c.G > 120 && c.R < 95) <= 120)
            return null;
        List<VisualControl> controls = [Back];
        if (Count(295, 41, 14, Gold) > 50 && Count(985, 41, 14, Gold) > 50)
        {
            // Use the right edge, clear of the price, cursor and tower art.
            Area button = new(210, 705, 264, 60);
            if (Count(308, 490, 12, Green) > 65)
                controls.Add(new("解锁升级", button, "regular"));
            else if (Count(308, 484, 10, c => c.B > 95 && c.B > c.G * 2 && c.R < 75) > 55 &&
                Count(332, 490, 8, White) > 6)
                controls.Add(new("解锁升级", button, "paragon"));
            else if (Count(228, 490, 15, White) > 12 &&
                (Count(228, 490, 15, c => c.G > c.R + 25 && c.G > c.B + 20 && c.B < 95) > 25 ||
                 Count(228, 490, 15, c => c.R > c.G + 20 && c.B > c.G + 35 && c.G < 55) > 25))
                controls.Add(new("已解锁", button, "true"));
            return new("monkey_upgrades", "猴子升级", controls.ToArray());
        }

        int tab = Array.FindIndex(Tabs, x => Count(x, 601, 8, White) > 12 && Count(x - 51, 650, 8, White) > 10);
        if (tab < 0 || !Gold(Pixel(182, 298)) || !Gold(Pixel(1098, 298))) return null;
        for (int i = 0; i < Tabs.Length; i++)
            controls.Add(new($"猴子分类{i}", new(Tabs[i] * 3 / 2 - 60, 915, 120, 120), i == tab ? "true" : "false"));
        int total = tab == 3 ? 6 : 7;
        for (int i = 0; i < total; i++)
        {
            int columns = i < 4 ? 4 : total - 4;
            int x = 640 + (2 * (i % 4) - columns + 1) * 104;
            int y = i < 4 ? 192 : 416;
            bool locked = Count(x, y + 10, 17, Gold) > 125;
            controls.Add(new($"猴子卡片{i}", new(x * 3 / 2 - 120, y * 3 / 2 - 135, 240, 270), locked ? "锁定" : null));
        }
        return new("monkey_inventory", "猴子仓库", controls.ToArray());
    }
}
