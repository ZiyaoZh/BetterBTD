using System.Drawing.Imaging;

internal static class HeroSelection
{
    private const int Columns = 3;
    private const int CardTop = 136;
    private const int RowPitch = 192;
    private const int GridTop = 116;
    private const int GridBottom = 1080;
    private const int SkinX = 1784;
    private const int SkinPitch = 141;
    private const int SkinBottom = 724;

    private static readonly int[] CardLeft = [36, 187, 338];
    private static readonly (int X, int[] Y)[] SkinArc =
        Enumerable.Range(0, 18).Select(i => -51 + i * 6).Select(x =>
            (x, Enumerable.Range(0, 7).Select(i =>
            {
                int radius = 53 + i * 2;
                return (int)Math.Round(Math.Sqrt(radius * radius - x * x));
            }).ToArray())).ToArray();

    public static VisualControl[]? Locate(Bitmap bitmap, bool currentLayout = false)
    {
        var data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height),
            ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try
        {
            var pixels = new Pixels(data);
            // The diagonal white leading edge of the name banner stays in place
            // even when the name, portrait, list contents and theme change.
            if (!pixels.Near(613, 30, White) || !pixels.Near(630, 25, White))
                return null;

            int thumbTop = FindScrollThumb(pixels, currentLayout ? 22 : 0);
            if (thumbTop < 0)
                return null;
            // The 58.0 layout has a longer thumb travel and card scroll range.
            var (thumbStart, thumbEnd, maxScroll) = currentLayout ? (153, 363, 299) : (154, 353, 278);
            double progress = (double)Math.Clamp(thumbTop - thumbStart, 0, thumbEnd - thumbStart) /
                (thumbEnd - thumbStart);
            int scroll = (int)Math.Round(progress * maxScroll);
            var cards = LocateCards(pixels, scroll, currentLayout);
            if (cards.Count < 6)
                return null;

            cards.Add(new VisualControl("英雄列表", new Area(CardLeft[0] + (currentLayout ? 20 : 0),
                GridTop, 436, GridBottom - GridTop), progress <= 0.01 ? "top" : progress >= 0.99 ? "bottom" : "middle"));
            if (HasSelectButton(pixels))
                cards.Add(new VisualControl("选择", new Area(966, 565, 298, 102), null));
            else if (HasSelectedLabel(pixels))
                cards.Add(new VisualControl("已选中", new Area(966, 565, 298, 102), null));
            cards.AddRange(LocateSkins(pixels, currentLayout ? -20 : 0));
            return cards.ToArray();
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    private static bool HasSelectButton(Pixels pixels)
    {
        // Check the wide green fill and the button's white top and bottom edges.
        return (pixels.Near(1010, 600, Green) || pixels.Near(1010, 633, Green)) &&
            (pixels.Near(1210, 600, Green) || pixels.Near(1210, 633, Green)) &&
            (pixels.Near(1030, 568, White) || pixels.Near(1200, 568, White)) &&
            (pixels.Near(1030, 663, White) || pixels.Near(1200, 660, White));
    }

    private static bool HasSelectedLabel(Pixels pixels)
    {
        int green = 0;
        for (int y = 592; y <= 641; y += 3)
        for (int x = 1020; x <= 1215; x += 3)
        {
            var p = pixels.At(x, y);
            if (p.G >= 165 && p.G - p.R > 65 && p.G - p.B > 110)
                green++;
        }
        return green >= 26;
    }

    private static int FindScrollThumb(Pixels pixels, int offset)
    {
        int run = 0;
        for (int y = 145; y < 1050; y += 2)
        {
            bool blue = pixels.At(14 + offset, y).BlueThumb || pixels.At(16 + offset, y).BlueThumb;
            run = blue ? run + 1 : 0;
            if (run == 265)
                return y - (run - 1) * 2;
        }
        return -1;
    }

    private static List<VisualControl> LocateCards(Pixels pixels, int scroll, bool currentLayout)
    {
        var cards = new List<VisualControl>(HeroCard.Roster.Length);
        for (int index = 0; index < HeroCard.Roster.Length; index++)
        {
            int x = CardLeft[index % Columns] + (currentLayout ? 20 : 0);
            int row = index / Columns;
            int y = CardTop + row * RowPitch - scroll;
            int top = Math.Max(GridTop, y);
            int bottom = Math.Min(GridBottom, y + 168);
            if (bottom - top < 46)
                continue;
            int border = 0, glow = 0, count = 0;
            for (int sample = Math.Max(top + 6, y + 18);
                sample < Math.Min(Math.Min(bottom - 6, 1018), y + 148); sample += 8)
            {
                count++;
                if (pixels.NearX(x + 2, sample, Rim) ||
                    pixels.NearX(x + 130, sample, Rim))
                    border++;
                if (pixels.NearX(x - 4, sample, White))
                    glow++;
            }
            bool hasRim = count > 0 && border * 2 >= count;
            // Starter accounts also use the left-aligned grid. Its locked cards
            // have a dim rim, but the gold padlock remains visible. Do not infer
            // lock state from ordinary portrait art on bright legacy cards.
            bool lockVisible = (currentLayout || !hasRim) && y >= GridTop && y + 48 < GridBottom;
            bool locked = lockVisible && HasHeroLock(pixels, x + 22, y + 35);
            if (!locked && !hasRim)
                continue;
            cards.Add(new VisualControl(HeroCard.Roster[index].Label, new Area(x, top, 134, bottom - top),
                (locked, count > 0 && glow * 2 >= count) switch
                {
                    (true, true) => "锁定预览", (true, false) => "有锁",
                    (false, true) => lockVisible ? "预览" : "预览锁态未知", _ => lockVisible ? "无锁" : null
                }));
        }
        return cards;
    }

    private static bool HasHeroLock(Pixels pixels, int centerX, int centerY)
    {
        int gold = 0;
        for (int y = centerY - 9; y <= centerY + 12; y += 3)
        for (int x = centerX - 20; x <= centerX + 20; x += 3)
        {
            var color = pixels.At(x, y);
            if (color.R >= 175 && color.G >= 115 && color.G - color.B >= 95 && color.R > color.G)
                gold++;
        }
        return gold >= 55;
    }

    private static IEnumerable<VisualControl> LocateSkins(Pixels pixels, int horizontalOffset)
    {
        // Bundle banners reserve vertical space above the independently scrolling skin list.
        bool banner = pixels.Near(1630 + horizontalOffset, 106, Rim) &&
            pixels.Near(1870 + horizontalOffset, 105, Rim);
        int centerX = SkinX + horizontalOffset;
        int first = banner ? 287 : 184;
        int top = banner ? 215 : 120;
        int lastOffset = banner ? SkinPitch - 1 : 0;
        int bestOffset = 0;
        int bestScore = -1;
        var scores = new int[SkinBottom];
        for (int y = first - lastOffset - 3; y < SkinBottom; y++)
            scores[y] = SkinRimScore(pixels, centerX, y, top);
        for (int offset = 0; offset <= lastOffset; offset++)
        {
            int score = 0;
            for (int y = first - offset; y < SkinBottom - 12; y += SkinPitch)
                score += Math.Max(0, NearbyScore(scores, y) - 8);
            if (score > bestScore)
            {
                bestScore = score;
                bestOffset = offset;
            }
        }

        int slot = 1;
        for (int y = first - bestOffset; y < SkinBottom - 12; y += SkinPitch, slot++)
        {
            int buttonTop = Math.Max(top, y - 64);
            int buttonBottom = Math.Min(SkinBottom, y + 64);
            if (buttonBottom - buttonTop < 42 || NearbyScore(scores, y) < 10)
                continue;
            bool selected = y - 38 >= top && HasCheckMark(pixels, y - 38, horizontalOffset);
            yield return new VisualControl($"皮肤 {slot}", new Area(centerX - 64, buttonTop,
                128, buttonBottom - buttonTop), selected ? "当前预览" : y - 50 >= top ? "未勾选" : null);
        }
    }

    private static int NearbyScore(int[] scores, int y) =>
        Math.Max(scores[y], Math.Max(scores[y - 3], scores[y + 3]));

    private static int SkinRimScore(Pixels pixels, int centerX, int center, int top)
    {
        int best = 0;
        // The gold rim turns white on the active button. Sample the lower
        // arc and the sides, which may be visible on a partly clipped button.
        for (int radius = 0; radius < 7; radius++)
        {
            int matches = 0, visible = 0;
            foreach (var (x, arcY) in SkinArc)
            {
                int y = center + arcY[radius];
                if (y < top || y + 8 >= SkinBottom)
                    continue;
                visible++;
                if (Rim(pixels.At(centerX + x, y)) && !Rim(pixels.At(centerX + x, y + 8)))
                    matches++;
            }
            if (visible >= 8)
                best = Math.Max(best, matches * SkinArc.Length / visible);
        }
        int sideMatches = 0, sideSamples = 0;
        for (int dy = -24; dy <= 30; dy += 6)
        {
            int y = center + dy;
            if (y < top || y >= SkinBottom)
                continue;
            int dx = (int)Math.Round(Math.Sqrt(56 * 56 - dy * dy));
            sideSamples += 2;
            if (pixels.NearX(centerX - dx, y, Rim) && !Rim(pixels.At(centerX - dx - 12, y)))
                sideMatches++;
            if (pixels.NearX(centerX + dx, y, Rim) && !Rim(pixels.At(centerX + dx + 12, y)))
                sideMatches++;
        }
        return sideSamples >= 8 ? Math.Max(best, sideMatches * 18 / sideSamples) : best;
    }

    private static bool HasCheckMark(Pixels pixels, int y, int horizontalOffset)
    {
        int green = 0, white = 0, samples = 0;
        for (int row = y - 12; row <= y + 12; row += 3)
        for (int x = 1819 + horizontalOffset; x <= 1848 + horizontalOffset; x += 3)
        {
            Pixel pixel = pixels.At(x, row);
            samples++;
            if (Green(pixel))
                green++;
            if (White(pixel))
                white++;
        }
        return green * 100 >= samples * 52 && white * 100 >= samples * 8;
    }

    private static bool White(Pixel p) => p.R > 215 && p.G > 205 && p.B > 150;
    private static bool Rim(Pixel p) => White(p) ||
        (p.R > 150 && p.G > 100 && p.R >= p.G - 6 && p.G > p.B + 24);
    private static bool Green(Pixel p) => p.G > 126 && p.G > p.R + 23 && p.G > p.B + 35;

    private readonly record struct Pixel(byte R, byte G, byte B)
    {
        public bool BlueThumb => B > G + 5 && G > R + 14 && G > 44;
    }

    private readonly unsafe struct Pixels(BitmapData data)
    {
        public Pixel At(int x, int y)
        {
            var row = (byte*)data.Scan0 + y * data.Height / Area.ReferenceHeight * data.Stride;
            var pixel = row + x * data.Width / Area.ReferenceWidth * 4;
            return new Pixel(pixel[2], pixel[1], pixel[0]);
        }

        public bool NearX(int x, int y, Func<Pixel, bool> match) =>
            match(At(x - 2, y)) || match(At(x, y)) || match(At(x + 2, y));

        public bool Near(int x, int y, Func<Pixel, bool> match) =>
            NearX(x, y, match) || match(At(x, y - 2)) || match(At(x, y + 2));
    }
}
