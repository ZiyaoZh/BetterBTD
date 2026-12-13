internal static class BattleHud
{
    private static readonly Area GearIcon = new(1572, 18, 50, 40);
    private static readonly Area PauseButton = new(1566, 4, 66, 68);
    // A right-side upgrade panel shifts the gear left while the other buttons stay put.
    private const int UpgradePanelWidth = 394;
    private const int LeftHudShift = 390;
    private const int RightPanelOffset = 1221;
    private static readonly string[] PathLabels = ["上路升级", "中路升级", "下路升级"];
    private static readonly Area ShiftedGearIcon = GearIcon with { X = GearIcon.X - UpgradePanelWidth };
    private static readonly Area ShiftedPauseButton = PauseButton with { X = PauseButton.X - UpgradePanelWidth };
    private static readonly Area SidebarHeader = new(1678, 22, 38, 40);
    private static readonly Area UpgradeButton = new(1670, 10, 202, 68);
    private static readonly Area CancelPlacementButton = new(1562, 82, 68, 70);
    private static readonly Area CancelPlacementGlyph = new(1581, 102, 36, 36);
    private static readonly Area CancelPlacementBackground = new(1569, 94, 56, 49);
    private static readonly Area PanelButton = new(1654, 960, 110, 110);
    private static readonly Area PanelIcon = new(1662, 974, 92, 86);
    private static readonly Area PowerSlash = new(1682, 998, 48, 38);
    private static readonly Area LightningTail = new(1694, 1036, 14, 10);
    private static readonly Area RoundButton = new(1776, 960, 110, 110);
    private static readonly Area RoundIcon = new(1790, 974, 80, 76);
    private static readonly Area LeftArrow = new(1802, 1004, 8, 20);
    private static readonly Area ArrowGap = new(1830, 1002, 6, 22);
    private static readonly Area SpeedGlow = new(1832, 1004, 4, 14);

    public static Detection? RecognizePlacement(Bitmap bitmap)
    {
        // During placement the cancel button takes the place of the usual pause control.
        if (Fraction(bitmap, CancelPlacementBackground, Orange) < 0.48 ||
            Fraction(bitmap, CancelPlacementGlyph, White) < 0.56 ||
            Fraction(bitmap, SidebarHeader, Green) < 0.55 ||
            ReadRoundButton(bitmap) is not { } round)
            return null;

        return new Detection("battle", "单人对局",
            [new VisualControl("取消摆放", CancelPlacementButton, null), round]);
    }

    public static Detection? Recognize(Bitmap bitmap)
    {
        if (ReadPauseButton(bitmap) is not { } pause ||
            ReadRoundButton(bitmap) is not { } round)
            return null;

        if (Fraction(bitmap, SidebarHeader, Green) >= 0.55)
        {
            VisualControl[] controls = ReadPanelButton(bitmap) is { } panel
                ? [pause, panel, round]
                : [pause, round];
            return new Detection("battle", "单人对局", controls);
        }
        if (HasNextRound(bitmap))
            return Standard(pause, new VisualControl("下一回合", PanelButton, null), round);
        if (Fraction(bitmap, SidebarHeader, Gold) >= 0.55 && Fraction(bitmap, PanelIcon, Cyan) >= 0.45)
            return new Detection("battle", "单人对局",
                [pause, new VisualControl("返回猴子栏", PanelButton, "力量"), round]);
        // The sandbox send panel has a green send button above the red heart toggle.
        if (Fraction(bitmap, PanelIcon, Cyan) >= 0.45 &&
            Fraction(bitmap, new Area(1811, 31, 36, 42), Green) >= 0.40 &&
            Fraction(bitmap, new Area(1750, 226, 34, 27), Red) >= 0.52)
            return Standard(pause, new VisualControl("常规猴子栏", PanelButton, null), round);
        return null;
    }

    private static VisualControl? ReadPanelButton(Bitmap bitmap)
    {
        if (HasNextRound(bitmap))
            return new VisualControl("下一回合", PanelButton, null);
        if (Fraction(bitmap, PanelIcon, Gold) >= 0.45)
        {
            if (Fraction(bitmap, PowerSlash, Red) >= 0.16)
                return new VisualControl("力量", PanelButton, "禁用");
            // The sandbox balloon has a rounded bottom and a centered knot.
            if (Fraction(bitmap, LightningTail, White) >= 0.48)
                return new VisualControl("力量", PanelButton, null);
            if (Fraction(bitmap, PanelIcon, White) >= 0.15)
                return new VisualControl("气球面板", PanelButton, null);
        }
        return null;
    }

    public static Detection AddPanelControls(Bitmap bitmap, Detection panel, string? returnPanel)
    {
        var controls = panel.Controls.ToList();
        if (returnPanel is not null &&
            controls.All(control => control.Label != "返回猴子栏") &&
            Fraction(bitmap, PanelIcon, Cyan) >= 0.45)
            controls.Add(new VisualControl("返回猴子栏", PanelButton, returnPanel));

        var pause = ReadPauseButton(bitmap, allowObscuredGear: true);
        if (pause is null || ReadRoundButton(bitmap) is not { } round)
            return panel with { Controls = [.. controls] };
        return panel with
        {
            Controls = [.. controls.Where(control => control.Label is not ("暂停" or "游戏速度" or "开始回合")),
                pause, round]
        };
    }

    public static Detection AddDetails(Bitmap bitmap, Detection battle)
    {
        bool shiftedLeftHud = HasHeart(bitmap, LeftHudShift);
        int leftShift = shiftedLeftHud ? LeftHudShift : 0;
        var pause = ReadPauseButton(bitmap);
        bool normalGear = pause?.Bounds == PauseButton;
        bool shiftedGear = pause?.Bounds == ShiftedPauseButton;
        var controls = battle.Controls.ToList();
        if (HasNextRound(bitmap))
        {
            controls.RemoveAll(c => c.Label is "力量" or "气球面板" or "下一回合");
            controls.Add(new VisualControl("下一回合", PanelButton, null));
        }
        bool hasLives = shiftedLeftHud || HasHeart(bitmap, 0);
        bool hasCash = Fraction(bitmap, new Area(272 + leftShift, 10, 68, 56), Gold) >= 0.44;
        BattleNumbers.Append(bitmap, controls, leftShift, shiftedGear ? UpgradePanelWidth : 0,
            hasLives, hasCash, normalGear || shiftedGear);
        if (controls.All(c => c.Label is not ("取消摆放" or "气球面板" or "返回猴子栏" or "常规猴子栏")) &&
            Fraction(bitmap, SidebarHeader, Green) >= 0.55)
            controls.Add(new VisualControl("升级", UpgradeButton, null));

        if (shiftedLeftHud)
            ReadTowerPanel(bitmap, controls, 0);
        else if (shiftedGear)
            ReadTowerPanel(bitmap, controls, RightPanelOffset);
        return battle with { Controls = [.. controls] };
    }

    private static bool HasHeart(Bitmap bitmap, int shift) =>
        Fraction(bitmap, new Area(79 + shift, 18, 44, 27), Orange) >= 0.55 &&
        (Fraction(bitmap, new Area(69 + shift, 8, 12, 40), Cyan) >= 0.26 ||
            Fraction(bitmap, new Area(68 + shift, 26, 6, 17), HeartOutline) >= 0.24);

    private static void ReadTowerPanel(Bitmap bitmap, List<VisualControl> controls, int x)
    {
        var info = new Area(x + 45, 135, 51, 51);
        var sell = new Area(x + 241, 870, 169, 76);
        var nextTarget = new Area(x + 344, 349, 39, 52);
        // The shifted HUD and info icon locate the panel even when selling is disabled.
        if (Fraction(bitmap, new Area(x + 54, 140, 34, 34), Cyan) < 0.40)
            return;

        controls.Add(new("塔信息", info, null));
        var sellFace = new Area(x + 249, 891, 147, 42);
        if (Fraction(bitmap, sellFace, Orange) >= 0.50)
            controls.Add(new("出售", sell, null));
        else if (Fraction(bitmap, sellFace, c => c.R is >= 105 and <= 165 &&
            c.G is >= 10 and <= 75 && c.B < 35 && c.R >= c.G + 60) >= 0.50)
            controls.Add(new("出售", sell, "禁用"));
        if (Fraction(bitmap, nextTarget, White) >= 0.24)
            controls.Add(new("攻击优先级", nextTarget, null));
        // Heroes show a blue level badge where normal towers have their first upgrade row.
        if (Fraction(bitmap, new Area(x + 45, 430, 13, 28), Cyan) >= 0.20 &&
            BattleNumbers.ReadHeroLevel(bitmap, x) is { } heroLevel)
        {
            controls.Add(heroLevel);
            return;
        }
        for (int path = 0; path < PathLabels.Length; path++)
        {
            int level = ReadPath(bitmap, x, 440 + path * 149, out bool closed);
            if (level >= 0)
                controls.Add(new(PathLabels[path], new Area(x + 244, 421 + path * 149, 162, 137),
                    closed ? "锁定" : level.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }
    }

    private static int ReadPath(Bitmap bitmap, int x, int y, out bool closed)
    {
        // A closed path covers the sockets with a brown row and a gold padlock.
        closed = Fraction(bitmap, new Area(x + 136, y + 46, 54, 34), Gold) >= 0.28 &&
            Fraction(bitmap, new Area(x + 46, y + 15, 65, 90), ClosedPath) >= 0.88;
        if (closed)
            return 0;

        int level = 0;
        for (int slot = 0; slot < 5; slot++)
        {
            var socket = new Area(x + 47, y + 100 - slot * 25 - 5, 11, 10);
            if (Fraction(bitmap, socket, LitSocket) >= 0.56)
            {
                if (slot != level)
                    return -1;
                level++;
            }
            else if (Fraction(bitmap, socket, EmptySocket) < 0.60)
                return -1;
        }
        return level;
    }

    private static VisualControl? ReadPauseButton(Bitmap bitmap, bool allowObscuredGear = false)
    {
        if (HasGear(bitmap, GearIcon))
            return new VisualControl("暂停", PauseButton, null);
        if (HasGear(bitmap, ShiftedGearIcon))
            return new VisualControl("暂停", ShiftedPauseButton, null);
        if (HasNextRound(bitmap) || Fraction(bitmap, SidebarHeader, Green) >= 0.55)
        {
            if (HasCooldown(bitmap, GearIcon))
                return new VisualControl("暂停", PauseButton, null);
            if (HasCooldown(bitmap, ShiftedGearIcon))
                return new VisualControl("暂停", ShiftedPauseButton, null);
        }
        // A recognized panel can confirm the layout even if the cursor covers the white gear.
        if (allowObscuredGear && Fraction(bitmap, GearIcon, Cyan) >= 0.40)
            return new VisualControl("暂停", PauseButton, null);
        return null;
    }

    private static bool HasNextRound(Bitmap bitmap) =>
        Fraction(bitmap, PanelIcon, c => c.R > 200 && c.G is > 40 and < 155 && c.B < 55) >= 0.48 &&
        Fraction(bitmap, new Area(1678, 985, 28, 32), White) >= 0.72 &&
        Fraction(bitmap, new Area(1727, 1029, 10, 10), White) >= 0.72;

    private static bool HasCooldown(Bitmap bitmap, Area gear)
    {
        // The last slice of the clockwise overlay remains just left of twelve o'clock.
        var top = new Area(gear.X + 17, gear.Y + 1, 9, 12);
        return Fraction(bitmap, gear, Cyan) >= 0.12 && Fraction(bitmap, top,
            c => c.R is >= 175 and <= 225 && c.G is >= 95 and <= 145 && c.B is >= 112 and <= 152) >= 0.04;
    }

    private static bool HasGear(Bitmap bitmap, Area icon) =>
        Fraction(bitmap, icon, Cyan) >= 0.40 && Fraction(bitmap, icon, White) >= 0.12;

    private static Detection Standard(VisualControl pause, VisualControl panel, VisualControl round) =>
        new("battle", "单人对局", [pause, panel, round]);

    private static VisualControl? ReadRoundButton(Bitmap bitmap)
    {
        if (Fraction(bitmap, RoundIcon, Green) < 0.50)
            return null;
        // The single play triangle spans the center. Two arrows leave a green gap.
        if (Fraction(bitmap, ArrowGap, White) >= 0.68 && Fraction(bitmap, LeftArrow, Green) >= 0.60)
            return new VisualControl("开始回合", RoundButton, null);
        if (Fraction(bitmap, LeftArrow, White) < 0.60 || Fraction(bitmap, ArrowGap, Green) < 0.60)
            return null;
        // Fast-forward adds a yellow-green glow between the two arrows.
        bool fast = Fraction(bitmap, SpeedGlow, Glow) >= 0.60;
        return new VisualControl("游戏速度", RoundButton, fast ? "快速" : "普通");
    }

    private static double Fraction(Bitmap bitmap, Area area, Func<Color, bool> matches)
    {
        const int steps = 5;
        int count = 0;
        for (int y = 0; y < steps; y++)
        for (int x = 0; x < steps; x++)
        {
            int px = (area.X * 2 * steps + area.W * (2 * x + 1)) * bitmap.Width /
                (Area.ReferenceWidth * 2 * steps);
            int py = (area.Y * 2 * steps + area.H * (2 * y + 1)) * bitmap.Height /
                (Area.ReferenceHeight * 2 * steps);
            if (matches(bitmap.GetPixel(px, py)))
                count++;
        }
        return (double)count / (steps * steps);
    }

    private static bool White(Color c) => c.R > 210 && c.G > 210 && c.B > 210;
    private static bool Green(Color c) => c.G >= 140 && c.G >= c.R + 45 && c.G >= c.B + 75;
    private static bool Cyan(Color c) => c.B >= 150 && c.G >= 95 && c.R < 120 && c.B >= c.R + 65;
    private static bool Gold(Color c) => c.R >= 185 && c.G >= 105 && c.G <= c.R - 20 && c.B < 110;
    private static bool Red(Color c) => c.R >= 160 && c.R >= c.G + 100 && c.R >= c.B + 100;
    private static bool Glow(Color c) => Green(c) && c.R >= 135 && c.G >= 232;
    private static bool Orange(Color c) => c.R >= 205 && c.G is >= 35 and <= 185 && c.B < 65;
    private static bool HeartOutline(Color c) => c.R is >= 65 and <= 135 && c.G < 35 && c.B < 25;
    private static bool ClosedPath(Color c) => c.R is >= 112 and <= 137 && c.G is >= 62 and <= 86 && c.B is >= 27 and <= 47;
    private static bool EmptySocket(Color c) => c.R is >= 92 and <= 165 && c.G is >= 43 and <= 115 && c.B is >= 17 and <= 65;
    private static bool LitSocket(Color c) => c.G >= 205 && c.R >= 65 && c.B <= 125;
}
