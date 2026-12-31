// Sample in 1280 x 720 client coordinates. Never match the chest, progress or featured cards.
internal sealed class CollectionEvent(Bitmap image)
{
    private Color Pixel(int x, int y) => image.GetPixel(x * image.Width / 1280, y * image.Height / 720);

    private int Count(int x, int y, int width, int height, Func<Color, bool> matches)
    {
        int found = 0;
        for (int j = y; j < y + height; j += 2)
        for (int i = x; i < x + width; i += 2)
            if (matches(Pixel(i, j))) found++;
        return found;
    }

    private static bool White(Color c) => c.R > 200 && c.G > 200 && c.B > 200;
    internal static bool Gold(Color c) => c.R > 220 && c.G is > 155 and < 240 && c.B < 65;
    private static bool Pine(Color c) => c.G is > 35 and < 115 && c.G > c.R + 12 && c.G > c.B + 12;
    private static bool Green(Color c) => c.G > 165 && c.G > c.R + 60 && c.B < 80;

    public static Detection? Read(Bitmap image, FeaturedInstas? featuredInstas = null)
    {
        var screen = new CollectionEvent(image);
        return screen.ReadPage(featuredInstas) ?? screen.ReadCards() ?? screen.ReadInsta();
    }

    // Share battle reward handling, including the optional skip-all button.
    private Detection? ReadInsta()
    {
        static bool Ribbon(Color c) => c.R > 105 && c.R > 3 * c.G && c.R > 3 * c.B;
        static bool Purple(Color c) => c.B > 65 && c.B > c.R + 30 && c.R > c.G;
        if (!Ribbon(Pixel(490, 170)) || !Ribbon(Pixel(788, 170)) ||
            !Purple(Pixel(370, 370)) || !Purple(Pixel(910, 370)) ||
            Count(545, 155, 190, 32, Gold) < 50 ||
            Count(535, 510, 210, 40, White) < 35)
            return null;
        return GamePages.Reward.Read(image, "Insta猴", []);
    }

    private Detection? ReadCards()
    {
        static bool Background(Color c) => Math.Abs(c.R - 19) < 8 && Math.Abs(c.G - 20) < 8 && Math.Abs(c.B - 24) < 8;
        if (!Background(Pixel(220, 180)) || !Background(Pixel(1060, 540)) ||
            !Background(Pixel(220, 540)) || !Background(Pixel(1060, 180))) return null;

        // The top and bottom rims persist after reveal. Do not depend on rarity color.
        bool Rim(int x) => HasCaption(x) || Count(x - 32, 305, 64, 8, c => c.GetBrightness() > .23) > 65 &&
            Count(x - 32, 399, 64, 8, c => c.GetBrightness() > .15) > 65;
        bool HasCaption(int x) => Count(x - 65, 412, 130, 25, White) >= 20 &&
            Count(x - 40, 448, 80, 20, c => c.G > 160 && c.R > 110 && c.B < 110) > 8;
        // A dark battlefield can surround a single bright victory panel.
        // Require dark background across at least two thirds of the banner area.
        if (Count(510, 174, 260, 12, Background) < 520) return null;
        int[] centers = Rim(540) && Rim(740) ? [540, 740] :
            Rim(440) && Rim(640) && Rim(840) ? [440, 640, 840] : [];
        if (centers.Length == 0) return null;
        // Keep the original layout even after some cards disappear from the action list.
        int left = centers[0] * 3 / 2 - 75;
        List<VisualControl> controls = [new("卡片数量", new(left, 459, 1920 - 2 * left, 150),
            centers.Length.ToString(System.Globalization.CultureInfo.InvariantCulture))];
        for (int i = 0; i < centers.Length; i++)
        {
            int x = centers[i];
            // A hovering cursor covers the dot. Both colored ears and the hook remain visible.
            static bool Silhouette(Color c) => Math.Max(c.R, Math.Max(c.G, c.B)) > 180 && c.GetBrightness() > .34;
            if (Count(x - 19, 339, 38, 24, c => c.R > 145 && c.G > 160 && c.B > 175) > 50 &&
                Count(x - 35, 354, 12, 16, Silhouette) > 20 && Count(x + 23, 354, 12, 16, Silhouette) > 20 &&
                !HasCaption(x))
                controls.Add(new($"翻卡{i}", new(x * 3 / 2 - 75, 459, 150, 150), null));
        }
        if (controls.Count == 1 &&
            Count(566, 632, 148, 50, Green) > 650 &&
            Count(570, 636, 140, 10, Green) > 140 &&
            Count(570, 670, 140, 10, Green) > 120 &&
            Count(610, 640, 60, 36, White) > 45)
            controls.Add(new("继续", new(828, 942, 264, 96), null));
        return new("collection_cards", "收集开箱", controls.ToArray());
    }

    public static VisualControl? HomeIcon(Bitmap image)
    {
        var screen = new CollectionEvent(image);
        for (int y = 110; y <= 540; y += 2)
        {
            if (!Gold(screen.Pixel(1220, y)) || !Gold(screen.Pixel(1220, y + 8))) continue;
            if (screen.Count(1190, y - 32, 60, 22, Red) > 175 &&
                screen.Count(1208, y - 2, 24, 18, Gold) > 55 &&
                screen.Count(1193, y, 14, 14, Red) > 18 && screen.Count(1234, y, 14, 14, Red) > 18)
                return new("收集活动", new(1770, y * 3 / 2 - 54, 120, 120), null);
        }
        return null;
    }

    internal static bool Red(Color c) => c.R > 100 && c.R > c.G * 2 && c.R > c.B * 2;
    private static bool Cyan(Color c) => c.B > 185 && c.G > 135 && c.R < 100;

    private Detection? ReadPage(FeaturedInstas? featuredInstas)
    {
        if (!Gold(Pixel(490, 40)) || !Gold(Pixel(785, 40)) ||
            Count(500, 18, 280, 12, Gold) < 680 ||
            Count(585, 29, 110, 30, White) < 45 ||
            Count(585, 29, 110, 30, c => c.R < 60 && c.G < 60 && c.B < 60) < 85)
            return null;
        int edges = 0;
        foreach (int y in new[] { 110, 210, 340, 480, 610, 685 })
        {
            if (Pine(Pixel(65, y))) edges++;
            if (Pine(Pixel(1215, y))) edges++;
        }
        if (edges < 9) return null;

        List<VisualControl> controls = [];
        if (Count(28, 14, 48, 47, Cyan) > 220 && Count(34, 18, 36, 36, White) > 18)
            controls.Add(new("返回", new(34, 14, 86, 86), null));
        if (Count(1160, 590, 80, 72, Green) > 480 && Count(1184, 604, 40, 50, White) > 165)
            controls.Add(new("开始", new(1712, 850, 182, 180), null));
        // English "COLLECT" is wider than Chinese "收集", covering part of the left/right green wings.
        if (Count(566, 424, 148, 50, Green) > 650 &&
            Count(570, 424, 140, 14, Green) > 180 &&
            Count(570, 462, 140, 14, Green) > 120 &&
            Count(610, 433, 60, 34, White) > 50)
        {
            controls.Add(new("收集", new(834, 627, 250, 94), null));
            if (featuredInstas is not null)
                controls.AddRange(featuredInstas.ReadControls(image));
        }
        return new("collection_event", "收集活动", controls.ToArray());
    }
}
