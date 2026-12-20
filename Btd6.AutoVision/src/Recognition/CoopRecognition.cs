using System.Drawing.Imaging;
using System.Text.Json;
using Frame = MapSelection.Frame;

internal sealed class CoopRecognition(string path)
{
    private sealed record Patch(int X, int Y, int Width, int Height, int Stride, byte[] Rgb);
    private readonly Dictionary<string, Patch> samples =
        JsonSerializer.Deserialize<Dictionary<string, Patch>>(File.ReadAllBytes(path), JsonSerializerOptions.Web)
        ?? throw new InvalidDataException("缺少多人界面特征");

    // The templates use pixel centres from a 1280 x 720 client capture.
    private static Color Pixel(Frame f, int x, int y) => f.Read((x + .5) * 1.5, (y + .5) * 1.5);
    private static VisualControl Control(string label, int x, int y, int w, int h, string? state = null) =>
        new(label, new(x * 3 / 2, y * 3 / 2, w * 3 / 2, h * 3 / 2), state);

    private double Distance(Frame f, string key, int dx = 0, int dy = 0)
    {
        var p = samples[key];
        int sum = 0, i = 0;
        for (int y = 0; y < p.Height; y += p.Stride)
        for (int x = 0; x < p.Width; x += p.Stride)
        {
            var c = Pixel(f, p.X + x + dx, p.Y + y + dy);
            sum += Math.Abs(c.R - p.Rgb[i++]) + Math.Abs(c.G - p.Rgb[i++]) + Math.Abs(c.B - p.Rgb[i++]);
        }
        return (double)sum / i;
    }

    public Detection AddBattleControls(Bitmap image, Detection battle)
    {
        var data = Lock(image);
        try
        {
            var f = new Frame(data);
            if (Distance(f, "panelClose") < 38 && Distance(f, "cashTab") < 34)
            {
                List<VisualControl> controls = [.. battle.Controls, Control("关闭队友面板", 836, 92, 33, 33)];
                // The local player is omitted. Never infer a player number from the row index.
                const int rowHeight = 122;
                for (int row = 0; row < 3; row++)
                {
                    int dy = row * rowHeight;
                    // The request button ends the list after one, two or three teammates.
                    if (row > 0 && Distance(f, "requestCoins", dy: dy - rowHeight) < 32)
                        break;
                    var player = PlayerBadge(f, dy);
                    if (player is null)
                        continue;
                    // The sample is from row two. Without the remove button the text moves down 22 px.
                    int offset = dy - rowHeight;
                    double upper = Distance(f, "disconnect", dy: offset);
                    double centered = Distance(f, "disconnect", dy: offset + 22);
                    if (Math.Min(upper, centered) < 36)
                    {
                        int y = 133 + dy + (centered < upper ? 22 : 0);
                        controls.Add(Control("已断开连接", 942, y, 114, 28, player));
                        if (upper < centered && Distance(f, "removePlayer", dy: offset) < 38)
                            controls.Add(Control("移除断线队友", 923, 170 + dy, 148, 45, player));
                    }
                    else if (HasAmount(f, dy))
                        controls.Add(Control("给队友打钱", 923, 170 + dy, 148, 45, player));
                }
                return battle with { Name = "多人对局", Controls = [.. controls] };
            }
            if (Distance(f, "team") < 34)
                return battle with { Name = "多人对局", Controls = [.. battle.Controls, Control("队友面板", 1018, 110, 68, 62)] };
            return battle;
        }
        finally { image.UnlockBits(data); }
    }

    private static string? PlayerBadge(Frame f, int dy)
    {
        static string? Player(Color color) => color switch
        {
            { R: > 180, G: < 110, B: < 85 } => "P1",
            { R: < 75, G: < 170, B: > 175 } => "P2",
            { R: > 200, G: > 165, B: < 80 } => "P3",
            { R: < 110, G: > 145, B: < 95 } => "P4",
            _ => null
        };
        var player = Player(Pixel(f, 879, 144 + dy));
        return player == Player(Pixel(f, 895, 144 + dy)) && Bright(f, 871, 153 + dy, 31, 22)
            ? player : null;
    }

    private bool HasAmount(Frame f, int dy)
    {
        // A green button alone is ambiguous. Look for the leading $ of the centred amount.
        if (Pixel(f, 1050, 190 + dy) is not { G: > 160, B: < 95, R: < 160 })
            return false;
        // Fractional row spacing can shift the third amount by a pixel after scaling.
        for (int y = dy - 1; y <= dy + 1; y++)
        for (int dx = -32; dx <= 14; dx++)
            if (Distance(f, "currency", dx, y) < 34 && Bright(f, 987 + dx, 185 + y, 23, 15, step: 1))
                return true;
        return false;
    }

    public bool HasEntry(Bitmap image)
    {
        var data = Lock(image);
        try { return Distance(new Frame(data), "coop") < 33; }
        finally { image.UnlockBits(data); }
    }

    public Detection? ConnectionError(Bitmap image)
    {
        var data = Lock(image);
        try
        {
            var f = new Frame(data);
            // A compact, untitled notice. Never accept a generic green OK button alone.
            if (Pixel(f, 580, 451) is not { G: > 170, B: < 80, R: < 175 } ||
                Pixel(f, 696, 451) is not { G: > 170, B: < 80, R: < 175 } ||
                Distance(f, "connectionOk") > 36 || Distance(f, "connectionTextZh") > 21)
                return null;
            return new(null, "无法连接", [Control("弹窗正文", 490, 328, 300, 36),
                Control("OK", 562, 434, 154, 38)], GamePopups.NetworkError.Id);
        }
        finally { image.UnlockBits(data); }
    }

    private static BitmapData Lock(Bitmap image) => image.LockBits(new Rectangle(Point.Empty, image.Size),
        ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);

    // Check both edges of the green panel, the hard hat and the separate exit button.
    // Avoid the animated spinner, timer and localized message.
    private static bool AbandonPrompt(Frame f)
    {
        static bool Blue(Color c) => c is { R: > 64 and < 116, G: > 115 and < 170, B: > 193 and < 235 };
        static bool Green(Color c) => c is { R: > 75 and < 150, G: > 195, B: < 45 };
        return Blue(Pixel(f, 370, 320)) && Blue(Pixel(f, 910, 320)) &&
            Blue(Pixel(f, 380, 480)) && Blue(Pixel(f, 890, 480)) &&
            Green(Pixel(f, 510, 265)) && Green(Pixel(f, 760, 265)) &&
            Pixel(f, 620, 145) is { R: > 170, G: < 55, B: < 55 } &&
            Pixel(f, 620, 205) is { R: > 120 and < 185, G: < 85, B: < 50 } &&
            Pixel(f, 470, 480) is { R: > 218, G: > 160, B: < 60 } && Green(Pixel(f, 700, 480));
    }

    private static bool RejoinPrompt(Frame f)
    {
        // Both buttons, the red helmet and ribbon distinguish this from a generic confirmation.
        static bool Blue(Color c) => c is { R: > 64 and < 116, G: > 115 and < 170, B: > 193 and < 235 };
        static bool Ribbon(Color c) => c is { R: > 218, G: > 55 and < 115, B: < 50 };
        return Blue(Pixel(f, 380, 310)) && Blue(Pixel(f, 890, 310)) &&
            Blue(Pixel(f, 380, 490)) && Blue(Pixel(f, 890, 490)) &&
            Ribbon(Pixel(f, 510, 255)) && Ribbon(Pixel(f, 760, 255)) &&
            Pixel(f, 620, 145) is { R: > 170, G: < 55, B: < 55 } &&
            Pixel(f, 470, 470) is { R: > 180, G: < 120, B: < 50 } &&
            Pixel(f, 680, 470) is { R: > 218, G: > 160, B: < 60 };
    }

    private static bool Reconnecting(Frame f)
    {
        static bool Panel(Color c) => c is { R: < 60, G: > 115 and < 180, B: < 35 };
        return Panel(Pixel(f, 480, 315)) && Panel(Pixel(f, 800, 315)) &&
            Panel(Pixel(f, 480, 400)) && Panel(Pixel(f, 800, 400)) &&
            Pixel(f, 620, 235) is { R: > 165, G: < 65, B: < 60 } &&
            Pixel(f, 670, 235) is { R: < 60, G: > 105, B: > 140 } &&
            Pixel(f, 600, 450) is { R: < 155, G: > 185, B: < 65 } &&
            Pixel(f, 670, 450) is { R: < 155, G: > 185, B: < 65 };
    }

    public Detection? Read(Bitmap image, MapSelection maps)
    {
        var data = Lock(image);
        bool search;
        List<VisualControl> controls = [Control("返回", 24, 10, 56, 56)];
        try
        {
            var f = new Frame(data);
            if (AbandonPrompt(f))
                return new("battle", "放弃重连", [Control("弹窗正文", 390, 321, 500, 105),
                    Control("取消", 440, 463, 160, 45), Control("放弃重连", 676, 463, 160, 45)], "coop_abandon_confirm");
            if (RejoinPrompt(f))
                return new("battle", "重新加入合作游戏", [Control("弹窗正文", 390, 310, 500, 112),
                    Control("取消", 465, 446, 151, 51), Control("重新加入", 660, 446, 151, 51)], "coop_rejoin_confirm");
            if (Reconnecting(f))
                return new("battle", "多人重连", [Control("弹窗正文", 461, 299, 357, 122)], "coop_reconnecting");
            if (Distance(f, "social") < 38 && Distance(f, "join") < 42)
            {
                double busy = Distance(f, "busy"), create = Distance(f, "create");
                if (Math.Min(busy, create) < 40)
                    controls.Add(Control("创建比赛", 296, 175, 162, 128, busy < create ? "禁用" : null));
                controls.Add(Control("加入比赛", 466, 175, 161, 128));
                return new("social", "玩转社交", controls.ToArray());
            }
            if (Distance(f, "code") < 36 && Distance(f, "start") < 40)
                return new("coop_join", "加入比赛", [.. controls,
                    Control("比赛代码", 421, 383, 308, 54, Bright(f, 430, 392, 288, 32) ? "已输入" : "空"),
                    Control("开始", 747, 372, 156, 72), Control("本地网络", 43, 640, 45, 45)]);
            if (Distance(f, "room") < 34 && (Distance(f, "plus") < 44 || Distance(f, "copy") < 36))
                return Lobby(f, maps, controls);

            // Solo has a friends button and a hero portrait in the lower left.
            if (Distance(f, "back") > 38 || Distance(f, "friends") < 32 ||
                Distance(f, "search") > 47 && Distance(f, "talent") > 28)
                return null;
            search = Distance(f, "close") < 48 || Pixel(f, 481, 17) is { B: > 165, R: < 130 }
                && Pixel(f, 431, 29) is { R: > 180, G: < 145 };
            if (Distance(f, "talent") > 32 && !HasMapOverlay(f, search))
                return null;
            controls.Add(Control("搜索", 36, 87, 46, 46));
            if (!search)
                for (int i = 0; i < 4; i++)
                    controls.Add(Control(GamePages.Maps.Tiers[i].Label, 345 + i * 168, 596, 88, 101));
            foreach (int x in new[] { 184, 1096 })
                if (Enumerable.Range(-7, 15).Count(dx => Pixel(f, x + dx, 284) is { R: > 215, G: > 125, B: < 100 }) > 5)
                    controls.Add(Control(x == 184 ? "上一页" : "下一页", x - 20, 260, 40, 49));
        }
        finally { image.UnlockBits(data); }

        var cards = maps.Locate(image, true, search, coop: true);
        if (cards is null)
            return null;
        return MapSelection.AddDetails(image, new("coop_maps", "多人选图", [.. controls, .. cards.Value.Cards]));
    }

    private static bool Bright(Frame f, int x, int y, int width, int height, int step = 2)
    {
        int count = 0;
        for (int j = y; j < y + height; j += step)
        for (int i = x; i < x + width; i += step)
            if (White(Pixel(f, i, j)) && ++count > 6)
                return true;
        return false;
    }

    private static bool White(Color c) => c is { R: > 204, G: > 204, B: > 204 };

    private bool HasMapOverlay(Frame f, bool search)
    {
        foreach (int x in new[] { 357, 640, 922 })
        {
            int y = search ? 213 : 163;
            if (Distance(f, "none", x - 334, y - 195) < 48 ||
                Enumerable.Range(-14, 29).Count(i => White(Pixel(f, x + i, y)) ||
                    White(Pixel(f, x, y + i)) || White(Pixel(f, x + i, y + i * 2 / 3))) > 22)
                return true;
        }
        return false;
    }

    private Detection Lobby(Frame f, MapSelection maps, List<VisualControl> controls)
    {
        controls.Add(Control("更换英雄", 24, 618, 95, 90));
        if (Distance(f, "plus") < 46)
            controls.Add(Control("更换地图", 425, 111, 34, 34));
        if (maps.LobbyMap(f) is { } map)
            controls.Add(Control("当前地图", 221, 122, 226, 146, map));
        if (Partition(f) is { } split)
            controls.Add(Control("地图划分", 221, 122, 226, 146, split));
        controls.Add(Control("上一划分", 214, 282, 30, 33));
        controls.Add(Control("下一划分", 424, 282, 30, 33));
        double eye = Distance(f, "eye"), hidden = Distance(f, "hidden");
        if (Math.Min(eye, hidden) < 58 && Math.Abs(eye - hidden) > 4)
            controls.Add(Control("显示代码", 462, 262, 44, 45, eye < hidden ? "开启" : "关闭"));

        bool expanded = Dropdowns(f, controls);
        if (!expanded && Distance(f, "copy") < 42)
            controls.Add(Control("复制代码", 661, 262, 46, 45));
        // Once public, a single ready button spans the former gap between the two buttons.
        bool centered = Enumerable.Range(0, 9).Count(i =>
        {
            var c = Pixel(f, 615 + i * 5, 654);
            return c.G > 95 && c.G > c.R + 50 && c.B < 95;
        }) >= 6;
        (string Label, int X)[] buttons = centered ? [("准备", 551)] : [("公开", 436), ("准备", 663)];
        foreach (var (label, x) in buttons)
        {
            // Read both margins, away from the caption and pointer.
            int green = 0, bright = 0;
            foreach (int offset in new[] { 17, 25, 33, 127, 135, 143 })
            for (int y = 656; y <= 680; y += 6)
            {
                var c = Pixel(f, x + offset, y);
                if (c.G <= 95 || c.G <= c.R + 50 || c.B >= 95)
                    continue;
                green++;
                if (c.G >= 202)
                    bright++;
            }
            if (green >= 12)
                controls.Add(Control(label, x, 641, 160, 60, bright * 2 < green ? "禁用" : null));
        }
        for (int slot = 1; slot <= 4; slot++)
        {
            int y = 351 + (slot - 1) * 60;
            bool invite = slot > 1 && Pixel(f, 355, y) is { G: > 155, R: < 155, B: < 100 };
            bool closed = slot > 1 && Enumerable.Range(-2, 5)
                .Any(dy => Enumerable.Range(-5, 11).All(dx => White(Pixel(f, 302 + dx, y + dy))));
            controls.Add(Control($"栏位{slot}", 272, y - 24, 696, 48,
                closed ? "closed" : invite ? "waiting" : "occupied"));
            if (invite)
                controls.Add(Control($"邀请{slot}", 346, y - 20, 42, 41));
            if (slot < 3)
                continue;
            var c = Pixel(f, 818, y);
            if (invite && c is { G: > 155, B: > 190, R: < 80 })
                controls.Add(Control($"关闭栏位{slot}", 806, y - 17, 157, 34));
            if (closed && c is { G: > 160, B: < 80, R: < 150 })
                controls.Add(Control($"启用栏位{slot}", 806, y - 17, 157, 34));
        }
        return new("coop_lobby", "多人房间", controls.ToArray());
    }

    private bool Dropdowns(Frame f, List<VisualControl> controls)
    {
        int Selected(int top, int count)
        {
            for (int i = 0; i < count; i++)
                if (Pixel(f, 703, top + i * 33) is { G: > 210, R: < 180, B: < 80 })
                    return i;
            return -1;
        }

        var difficulties = GamePages.DifficultyPicker.Options;
        int selected = Selected(195, 3);
        // The difficulty list starts in the gap just above the mode field.
        bool choosingDifficulty = selected >= 0 && Pixel(f, 703, 185).R < 155;
        int index = choosingDifficulty ? selected : Enumerable.Range(0, 3)
            .MinBy(i => Distance(f, difficulties[i].Id));
        string? difficulty = choosingDifficulty || Distance(f, difficulties[index].Id) < 46
            ? difficulties[index].Id : null;
        controls.Add(Control("难度", 680, 145, 282, 33, difficulty));
        if (choosingDifficulty)
        {
            for (int i = 0; i < difficulties.Count; i++)
                controls.Add(Control(difficulties[i].Label, 680, 179 + i * 33, 282, 33));
            return true;
        }

        var modes = CoopLobbyPage.Modes[index];
        int active = Selected(242, modes.Length);
        string? mode = null;
        if (difficulty is not null && active >= 0)
        {
            mode = modes[active];
            for (int i = 0; i < modes.Length; i++)
                controls.Add(Control(GamePages.Modes[index].Options.Single(m => m.Id == modes[i]).Label,
                    680, 225 + i * 33, 282, 33));
        }
        else if (Distance(f, "standard") < 44)
            mode = "standard";
        else if (difficulty is not null)
        {
            // Menu glyphs are scaled to the selected font size in the template set.
            var scores = modes.Skip(1).Select(id => (Id: id, Error: Enumerable.Range(-2, 5)
                .Min(dy => Distance(f, id, 0, dy)))).OrderBy(s => s.Error).ToArray();
            if (scores[0].Error < 42 && scores[1].Error - scores[0].Error > 2)
                mode = scores[0].Id;
        }
        controls.Add(Control("游戏模式", 680, 192, 282, 33, mode));
        return active >= 0;
    }

    private string? Partition(Frame f)
    {
        if (Distance(f, "none") < 40)
            return "none";
        bool Line(Func<double, (double X, double Y)> path)
        {
            int hits = 0;
            for (int i = 0; i < 40; i++)
            {
                var (x, y) = path((i + .5) / 40);
                int px = (int)Math.Round(x), py = (int)Math.Round(y);
                if (White(Pixel(f, px, py)) || White(Pixel(f, px - 1, py)) || White(Pixel(f, px + 1, py)) ||
                    White(Pixel(f, px, py - 1)) || White(Pixel(f, px, py + 1)))
                    hits++;
            }
            return hits >= 29;
        }
        if (Line(t => (225 + 216 * t, 195))) return "horizontal";
        if (Line(t => (334, 131 + 134 * t))) return "vertical";
        if (Line(t => (225 + 216 * t, 125 + 139 * t))) return "backslash";
        if (Line(t => (225 + 216 * t, 264 - 139 * t))) return "slash";
        if (Line(t => (334 + 37 * Math.Cos(t * Math.Tau), 195 + 37 * Math.Sin(t * Math.Tau)))) return "circle";
        if (Line(t => (225 + 140 * t, 215)) && Line(t => (365, 126 + 89 * t))) return "corner";
        return null;
    }
}
