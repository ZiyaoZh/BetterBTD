internal static partial class BattleNumbers
{
    // Small upgrade-panel glyphs have different baselines from the battle HUD.
    private static readonly Lazy<byte[][][]> XpDigits = new(() => MakeDigits([
        "187E67E3C3C3C3C3C3C3677E 1C3E77E3E1E1E1E1E363633E 1C7F63E1C1C1C1C1C1C1637E 1E3F736361E1E1E16163733E",
        "3C7C7C1C1C1C1C1C1C1C1CFF 1CFCFC1C1C1C1C1C1C1C1CFF",
        "3C7E6F0707070E1E3C78FFFF 3CFFC7030303070E1C3878FF 187E6F070307060E181830FF 3CFEEF070707070E1C3C78FF",
        "3E7F6703071F1E0F030343FF 3E7F6707071F1E0F030347FE",
        "1E1E367E6ECECEFF0F0E0E06",
        "7F7F6060607F0703010387FE",
        "1E3F727060FEFFF76373773E",
        "FFFF0F060E0C1C1C18383838 7FFF0306060C0C1C18181818",
        "3E7F7363737F3E7FE3E3E37F 3E7FE7E3E37E3E7FE7C3E3FE",
        "7EE6C3C3C3E733030346FE7C"
    ]).Select((samples, i) => samples.Concat(CounterDigits[i]).Concat(SmallCounterDigits[i]).ToArray()).ToArray());

    internal static int? ReadXp(Bitmap image, bool balance)
    {
        var area = balance ? Rectangle.FromLTRB(676, 14, 839, 36) : Rectangle.FromLTRB(140, 497, 310, 516);
        bool Ink(int x, int y)
        {
            var c = image.GetPixel(x, y);
            return balance ? c.G > 140 && c.R < 150 && c.B < 85 && c.G - c.R > 60
                : c.R > 170 && c.G > 180 && c.B > 165;
        }

        var glyphs = new List<Rectangle>();
        int left = -1, top = 0, bottom = 0;
        for (int x = area.Left; x <= area.Right; x++)
        {
            bool blank = true;
            for (int y = area.Top; y < area.Bottom; y++)
            {
                if (!Ink(x, y)) continue;
                if (left < 0) { left = x; top = bottom = y; }
                top = Math.Min(top, y);
                bottom = Math.Max(bottom, y);
                blank = false;
            }
            if (!blank || left < 0) continue;
            if (bottom - top >= 10) glyphs.Add(Rectangle.FromLTRB(left, top, x, bottom + 1));
            left = -1;
        }

        // The balance starts with XP and the cost ends with XP. Ignore commas.
        if (glyphs.Count is < 3 or > 10) return null;
        glyphs.RemoveRange(balance ? 0 : glyphs.Count - 2, 2);
        int number = 0;
        Span<byte> shape = stackalloc byte[12];
        foreach (var glyph in glyphs)
        {
            if (glyph.Width is < 5 or > 16) return null;
            shape.Clear();
            for (int y = 0; y < 12; y++)
            for (int x = 0; x < 8; x++)
            {
                int x0 = x * glyph.Width / 8, x1 = Math.Max(x0 + 1, (x + 1) * glyph.Width / 8);
                int y0 = y * glyph.Height / 12, y1 = Math.Max(y0 + 1, (y + 1) * glyph.Height / 12);
                int count = 0;
                for (int i = x0; i < x1; i++)
                for (int j = y0; j < y1; j++)
                    if (Ink(glyph.Left + i, glyph.Top + j)) count++;
                if (2 * count >= (x1 - x0) * (y1 - y0)) shape[y] |= (byte)(128 >> x);
            }
            if (MatchDigit(shape, XpDigits.Value, 20) is not char digit) return null;
            number = number * 10 + digit - '0';
        }
        return number;
    }
}
