using System.Drawing.Imaging;
using System.Numerics;
using System.Text.RegularExpressions;

internal static partial class BattleNumbers
{
    // White glyph silhouettes from the small counter font and the larger round font.
    // Each string stores twelve rows of eight bits. Variants cover subpixel placement.
    private static readonly byte[][][] CounterDigits = MakeDigits([
        "7E67E3E3E3E3E3E3E7677E3C 7CE6C7C3C3C3C3C3C7C6FE7C 7EE7E7C7C3C3C3C3E7E67E3C",
        "7C7C1C1C1C1C1C1C1C1CFFFF F878181818181818183CFFFF",
        "7ECE070706061C183870FFFF 7ECE0607060E1C183070FFFF",
        "7E4707071E3C0F030347FE7C FECE06061E3C0E0703C7FE7C",
        "1E1E367E6ECECEFF0F0E0E06",
        "7F606060FE6F07030387FE7C",
        "7F70E0E0EEFFE7C3E3E37F3E",
        "FF06060E0C18183838383830 FF06060C0C18183838383830",
        "7EE6C2E27E3C7EC7C3C3E77E 7EE7E7E7763C6FC7C3C7FF7E",
        "7EE6C3C3C3E733030346FE7C 7CE6C7C3C7E733030746FE7C"
    ]);
    private static readonly byte[][][] RoundDigits = MakeDigits([
        "3C7EC6C7C3C3C3C3C7C67E3C",
        "38F81818181818181818FFFF",
        "3CFE0606060E0C1C3870FFFF",
        "7C6E07070E3C1E070307FF7C 7C7E07070E3C3C070707FE7C",
        "1E1E36366666C6FFFF060606 0F0F1F336363C3E4FC030303",
        "7E7E6060787E07030307FE7C",
        "3E7E60E0C0FEE7C3C3E3763C",
        "FFFF06060C1C181838383838",
        "3C6EC6C6663C7EC6C3C3E67C",
        "7CEEC7C3C3E77F0307067E78"
    ]);
    private static readonly byte[][][] SmallCounterDigits = MakeDigits([
        "7CC487878383838387C47C7C 3C434343C3C3C3C343473C3C 7CC487878787878784C47878 3C7643C3C3C3C3C3C343663E 386CC6C28383838382C6C67C",
        "F0701010101010101070FFFF 70701010101010101010FFFF 7C1C1C1C1C1C1C1C1C1CFFFF 3C7C3C1C1C1C1C1C1C3CFF7E",
        "7C040707040408083870FFFF FC0C0F0F0F0C1C1C70E0FFFF 780C0404040C08083070FFFF 78FC0606060E0C183070FFFE 7CFE0303030F1E1C3070FFFF",
        "FC0F03030C1C0F0F0303FCFC FC0F0F0F0C7C0F0F030FFCFC FF0303030C1C03030303FFFF FC0404040C3804040704FCFC 7C6E0606061C1C06030307FE 7CCF03030E1E3E03030383FE 7CCE0606063C06030386FE30",
        "3C3C44444484CFCFFF040404 1C1C1C3C6C4CCCCEFF0E0C0C 1E1E22226242CFCF7F020202",
        "FC808080FC0F0303030FFCFC FFE0C0C0C0FE0F0303038FFE FC808080F00C0F0F0F0CF0F0",
        "7CC0808080C4838383C77C7C 3E76C0C0C0DCE6C3C3C3667E 3F704040C0F7C3C343433C3C 3F40C0C0C0C7C3C3C3433C3C 3E76C0C080FEC383C3C67E10 1E3360C0C0EFC3C141633E08",
        "FF0404040808383830303030 FF0F0C0C0C10101010707070 FF0704040808080838383030 FF7F0206040C0C0818181818",
        "7C848484447C848487877C7C FC838383E07C8F8F8383FFFF 7CC4C0C0747C070783877C7C 3C666363623E3E4743C14376 3E624363623E3E47C3C34377 7CE6C2C2E67C7CC68683C6EE 7CC4C4C4447C040487877C7C 3C66C2C2627C3C468383C37E 7CE6C2C2C67CC68283C6FE10",
        "FC83838383E30303030FFCFC 7CC483838747030307047878 7CC48383C377030303047878 3C6643C3C3637F030303067E 38EEC6C2C3C77F030306067C 7884878787C7070704047878 7884848484C70404040CF8F8"
    ]);
    private static readonly byte[] SmallCounterNine = Convert.FromHexString("78EEC68283FF03020606FC30");

    // The English HUD uses the same heavy face for counters and round numbers.
    private static readonly byte[][][] EnglishDigits = MakeDigits([
        "387E7EFFE7C7C7C7E77E7E38",
        "3F7FFF7F1F1F1F1F1F1F1F1E",
        "FCFE7F0F0F0F0E3E7CFFFFFF",
        "7CFEFF0F0F1E3F0F0FFFFEFE",
        "0FEFEFEFEFEFFFFF0F0F0F0E",
        "FEFEFEE0E8FE0F0F0FFFFEFC",
        "3E7EFEE0E0FEFFE7E7FFFF7E 1F7E7EE0E4FFFFE3E37F7E1C 3E7EFEE0ECFEFFE7E7FF7E3C",
        "FFFFFF0F0E1E1E3E3C3878F8",
        "7CFEFFC7C67EFFC7C7FFFF7E 3E7FFFE7677EFFE7E7FFFF7E 3C7EFEC7E67EFFE7E7FF7E3C",
        "7EFEFFE7E7FF7F0707FEFC78"
    ]);

    public const string Lives = "生命值";
    public const string Cash = "金币";
    public const string Round = "回合";
    public const string HeroLevel = "英雄等级";

    public static VisualControl? ReadHeroLevel(Bitmap bitmap, int panelOffset)
    {
        var pixels = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height),
            ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try
        {
            // Start below the upper highlight of the full experience bar.
            var area = new Area(panelOffset + 240, 432, 53, 22);
            var level = Read(pixels, bitmap.Size, HeroLevel, area, outlinedOnly: false);
            return level is not null && int.TryParse(level.State, out int number) && number is >= 1 and <= 20
                ? level
                : null;
        }
        finally
        {
            bitmap.UnlockBits(pixels);
        }
    }

    public static bool IsValue(VisualControl control) => control.Label is Lives or Cash or Round;

    public static void Append(Bitmap bitmap, List<VisualControl> controls, int leftShift,
        int rightShift, bool readLives, bool readCash, bool readRound)
    {
        // Only the top strip contains these values. The blue bonus below the heart is separate.
        int height = Math.Min(bitmap.Height, (80 * bitmap.Height + 1079) / 1080);
        var pixels = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, height),
            ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try
        {
            if (readLives)
                Add(controls, Read(pixels, bitmap.Size, Lives, new Area(144 + leftShift, 32, 130, 19)));
            if (readCash)
                Add(controls, Read(pixels, bitmap.Size, Cash, new Area(365 + leftShift, 32, 255, 19)));
            if (readRound)
                Add(controls, Read(pixels, bitmap.Size, Round, new Area(1368 - rightShift, 34, 186, 36)));
        }
        finally
        {
            bitmap.UnlockBits(pixels);
        }
    }

    private static void Add(List<VisualControl> controls, VisualControl? value)
    {
        if (value is not null)
            controls.Add(value);
    }

    private static VisualControl? Read(BitmapData pixels, Size size, string label, Area area)
    {
        // The taller English counters extend past both edges of the original band.
        var englishArea = label == Round ? area : area with { Y = 23, H = 39 };
        var english = ReadEnclosed(pixels, size, label, englishArea, 80, english: true);
        if (english is not null)
            return english;

        bool small = size.Width < 1440;
        int outlineLimit = label == Round || (small && label == Cash) ? 65 : 35;

        // A closed dark stroke separates glyph ink from scenery. Small life digits
        // can leak through that stroke, so start with the full ink for those.
        return (small && label == Lives ? null : ReadEnclosed(pixels, size, label, area, outlineLimit)) ??
            Read(pixels, size, label, area, outlinedOnly: false) ??
            Read(pixels, size, label, area, outlinedOnly: true) ??
            // At small sizes, antialiasing can lighten the outline enough to leave gaps.
            (small ? ReadEnclosed(pixels, size, label, area, outlineLimit: 95) : null);
    }

    private static unsafe VisualControl? ReadEnclosed(BitmapData pixels, Size size, string label, Area area,
        int outlineLimit, bool english = false)
    {
        Rectangle rect = area.Scale(size.Width, size.Height);
        if (rect.Height < 7 || rect.Width == 0)
            return null;

        // Include the entire black stroke above and below the digit band. White scenery
        // can lie between two dark pixels without being enclosed by a glyph's outline.
        Rectangle search = rect;
        search.Inflate(ScaleWidth(8, size.Width),
            (8 * size.Height + Area.ReferenceHeight - 1) / Area.ReferenceHeight);
        search.Intersect(new Rectangle(0, 0, size.Width, pixels.Height));
        int width = search.Width;
        int height = search.Height;
        var open = new byte[width * height];
        var queue = new int[open.Length];
        int count = 0;
        bool smallCounter = label == Cash && size.Width < 1440;
        for (int y = 0; y < height; y++)
        {
            byte* row = (byte*)pixels.Scan0 + (search.Top + y) * pixels.Stride + search.Left * 4;
            for (int x = 0; x < width; x++)
            {
                byte* p = row + x * 4;
                int index = y * width + x;
                if (p[0] <= outlineLimit && p[1] <= outlineLimit && p[2] <= outlineLimit)
                    continue;
                open[index] = 1;
                if (x == 0 || x == width - 1 || y == 0 || y == height - 1)
                    Visit(open, queue, ref count, index);
            }
        }
        Flood(open, queue, count, width);

        Span<byte> mask = stackalloc byte[rect.Width * rect.Height];
        for (int y = 0; y < rect.Height; y++)
        {
            byte* row = (byte*)pixels.Scan0 + (rect.Top + y) * pixels.Stride + rect.Left * 4;
            int offset = (rect.Top - search.Top + y) * width + rect.Left - search.Left;
            for (int x = 0; x < rect.Width; x++)
                mask[y * rect.Width + x] = open[offset + x] == 1 && IsInk(row + x * 4) ? (byte)1 : (byte)0;
        }
        if (smallCounter && !english)
            RemoveMiddleFragments(mask, queue, rect.Width, rect.Height);
        return DecodeMask(pixels, size, label, area, rect, mask, outlinedOnly: false, english: english);
    }

    private static unsafe VisualControl? Read(BitmapData pixels, Size size, string label, Area area,
        bool outlinedOnly)
    {
        Rectangle rect = area.Scale(size.Width, size.Height);
        if (rect.Height < 7 || rect.Width == 0)
            return null;
        bool round = label == Round;
        Span<byte> mask = stackalloc byte[rect.Width * rect.Height];
        int outlineSpan = ScaleWidth(round ? 19 : 15, size.Width);
        int outlineHeight = ScaleWidth(round ? 46 : 28, size.Width);
        for (int y = 0; y < rect.Height; y++)
        {
            byte* row = (byte*)pixels.Scan0 + (rect.Top + y) * pixels.Stride + rect.Left * 4;
            for (int x = 0; x < rect.Width; x++)
            {
                byte* pixel = row + x * 4;
                bool ink = IsInk(pixel) && (!outlinedOnly ||
                    HasGlyphOutline(pixels, size.Width, rect.Left + x, rect.Top + y, outlineSpan, outlineHeight));
                mask[y * rect.Width + x] = ink ? (byte)1 : (byte)0;
            }
        }
        return DecodeMask(pixels, size, label, area, rect, mask, outlinedOnly);
    }

    private static VisualControl? DecodeMask(BitmapData pixels, Size size, string label, Area area,
        Rectangle rect, Span<byte> mask, bool outlinedOnly, bool english = false)
    {
        bool round = label == Round;
        if (round)
            RemoveTopFragments(mask, rect.Width, rect.Height, 44 * size.Height / Area.ReferenceHeight - rect.Top);
        else if (!outlinedOnly)
            RemoveCounterSpecks(mask, rect.Width, rect.Height);

        Span<int> columns = stackalloc int[rect.Width];
        columns.Clear();
        for (int y = 0; y < rect.Height; y++)
        for (int x = 0; x < rect.Width; x++)
            columns[x] += mask[y * rect.Width + x];
        int minInk = Math.Max(1, rect.Height / (round ? 14 : 8));
        for (int x = 0; x < rect.Width; x++)
        {
            bool stray = x > 0 && x + 1 < rect.Width && columns[x - 1] == 0 && columns[x + 1] == 0;
            if (columns[x] < minInk || (rect.Height >= 12 && stray && columns[x] <= 2))
                columns[x] = 0;
        }

        // Scan from the fixed edge of each counter. The round is right-aligned.
        int direction = round ? -1 : 1;
        int position = round ? rect.Width - 1 : 0;
        int start = -1, end = -1;
        Span<char> text = stackalloc char[16];
        int length = 0;
        int remaining = ScaleWidth(round ? 9 : 11, size.Width);
        while ((uint)position < (uint)rect.Width && length < text.Length)
        {
            if (columns[position] == 0)
            {
                if (--remaining < 0)
                    break;
                position += direction;
                continue;
            }
            int first = position;
            int inkCount = 0;
            while ((uint)position < (uint)rect.Width && columns[position] != 0)
            {
                inkCount += columns[position];
                position += direction;
            }
            int left = Math.Min(first, position - direction);
            int right = Math.Max(first, position - direction) + 1;
            char? glyph = ReadGlyph(pixels, size, rect, mask, left, right, round, outlinedOnly,
                requireOutline: label != HeroLevel, english: english);
            if (glyph is null && outlinedOnly)
                glyph = ReadUnfilteredGlyph(pixels, size, rect, left, right, round);
            if (glyph is null)
            {
                // A stray fragment can precede the counter or lie between digits.
                if (inkCount <= ScaleWidth(18, size.Width) &&
                    right - left <= ScaleWidth(round ? 4 : 3, size.Width))
                    continue;
                return null;
            }
            if (start < 0)
                start = first;
            end = position - direction;
            text[length++] = glyph.Value;
            remaining = ScaleWidth(round ? 9 : 7, size.Width);
        }
        if (length == 0 || length == text.Length)
            return null;
        Span<char> value = text[..length];
        if (round)
            value.Reverse();
        string state = new(value);
        if (!(round ? RoundFormat() : CounterFormat()).IsMatch(state))
            return null;
        int leftEdge = (rect.Left + Math.Min(start, end)) * Area.ReferenceWidth / size.Width;
        int rightEdge = ((rect.Left + Math.Max(start, end) + 1) * Area.ReferenceWidth + size.Width - 1) / size.Width;
        int boundsLeft = label == Cash ? area.X - 16 : leftEdge - 3;
        var bounds = label == HeroLevel
            ? new Area(boundsLeft, area.Y, rightEdge - boundsLeft + 3, area.H)
            : new Area(boundsLeft, round ? 32 : 26, rightEdge - boundsLeft + 3, round ? 42 : 32);
        return new VisualControl(label, bounds, state);
    }

    private static unsafe char? ReadUnfilteredGlyph(BitmapData pixels, Size size, Rectangle rect,
        int left, int right, bool round)
    {
        if (right - left > ScaleWidth(round ? 25 : 17, size.Width))
            return null;
        Rectangle glyph = new(rect.Left + left, rect.Top, right - left, rect.Height);
        Span<byte> mask = stackalloc byte[glyph.Width * glyph.Height];
        for (int y = 0; y < glyph.Height; y++)
        {
            byte* row = (byte*)pixels.Scan0 + (glyph.Top + y) * pixels.Stride + glyph.Left * 4;
            for (int x = 0; x < glyph.Width; x++)
                mask[y * glyph.Width + x] = IsInk(row + x * 4) ? (byte)1 : (byte)0;
        }
        return ReadGlyph(pixels, size, glyph, mask, 0, glyph.Width, round, outlinedOnly: false);
    }

    // Detached highlights above the round digits can distort glyph bounds and the
    // column projection. Keep components that extend into the digit band.
    private static void RemoveTopFragments(Span<byte> mask, int width, int height, int firstDigitRow)
    {
        Span<int> queue = stackalloc int[mask.Length];
        for (int start = 0; start < firstDigitRow * width; start++)
        {
            if (mask[start] != 1)
                continue;
            int count = 0;
            bool reachesDigits = false;
            Visit(mask, queue, ref count, start);
            for (int i = 0; i < count; i++)
            {
                int index = queue[i];
                int x = index % width;
                int y = index / width;
                reachesDigits |= y >= firstDigitRow;
                if (x > 0)
                    Visit(mask, queue, ref count, index - 1);
                if (x + 1 < width)
                    Visit(mask, queue, ref count, index + 1);
                if (y > 0)
                    Visit(mask, queue, ref count, index - width);
                if (y + 1 < height)
                    Visit(mask, queue, ref count, index + width);
            }
            if (!reachesDigits)
            {
                for (int i = 0; i < count; i++)
                    mask[queue[i]] = 0;
            }
        }
        for (int i = 0; i < mask.Length; i++)
        {
            if (mask[i] == 2)
                mask[i] = 1;
        }
    }

    // Small highlights can change the projected width even when they never touch a digit.
    // The comma is the only short glyph, and its ink is in the bottom half of the band.
    private static void RemoveCounterSpecks(Span<byte> mask, int width, int height)
    {
        Span<int> queue = stackalloc int[mask.Length];
        for (int start = 0; start < mask.Length; start++)
        {
            if (mask[start] != 1)
                continue;
            int count = 0;
            int top = height, bottom = 0;
            Visit(mask, queue, ref count, start);
            for (int i = 0; i < count; i++)
            {
                int y = queue[i] / width;
                int x = queue[i] % width;
                top = Math.Min(top, y);
                bottom = Math.Max(bottom, y);
                for (int row = Math.Max(0, y - 1); row <= Math.Min(height - 1, y + 1); row++)
                for (int col = Math.Max(0, x - 1); col <= Math.Min(width - 1, x + 1); col++)
                    Visit(mask, queue, ref count, row * width + col);
            }
            if (top * 2 >= height || (bottom - top + 1) * 2 >= height)
                continue;
            for (int i = 0; i < count; i++)
                mask[queue[i]] = 0;
        }
        for (int i = 0; i < mask.Length; i++)
        {
            if (mask[i] == 2)
                mask[i] = 1;
        }
    }

    // The digits reach the top or bottom of the scan band, and the comma sits at the bottom.
    // Detached highlights in the middle can share a column with either and distort its bounds.
    private static void RemoveMiddleFragments(Span<byte> mask, Span<int> queue, int width, int height)
    {
        int edge = height / 4 * width;
        int count = 0;
        for (int i = 0; i < edge; i++)
        {
            Visit(mask, queue, ref count, i);
            Visit(mask, queue, ref count, mask.Length - 1 - i);
        }
        Flood(mask, queue, count, width);
        for (int i = 0; i < mask.Length; i++)
            mask[i] = mask[i] == 2 ? (byte)1 : (byte)0;
    }

    private static void Flood(Span<byte> mask, Span<int> queue, int count, int width)
    {
        for (int i = 0; i < count; i++)
        {
            int index = queue[i];
            int x = index % width;
            if (x > 0)
                Visit(mask, queue, ref count, index - 1);
            if (x + 1 < width)
                Visit(mask, queue, ref count, index + 1);
            if (index >= width)
                Visit(mask, queue, ref count, index - width);
            if (index < mask.Length - width)
                Visit(mask, queue, ref count, index + width);
        }
    }

    private static void Visit(Span<byte> mask, Span<int> queue, ref int count, int index)
    {
        if (mask[index] != 1)
            return;
        mask[index] = 2;
        queue[count++] = index;
    }

    private static unsafe char? ReadGlyph(BitmapData pixels, Size size, Rectangle rect, ReadOnlySpan<byte> mask,
        int left, int right, bool round, bool outlinedOnly, bool requireOutline = true, bool english = false)
    {
        // A valid glyph has a dark outline even on a bright map.
        int top = rect.Bottom, bottom = rect.Top;
        int width = right - left;
        double referenceWidth = width * (double)Area.ReferenceWidth / size.Width;
        int minimumRowInk = round && outlinedOnly && referenceWidth > 12 ? Math.Max(2, width / 4) : 1;
        int dark = 0;
        for (int y = rect.Top; y < rect.Bottom; y++)
        {
            byte* row = (byte*)pixels.Scan0 + y * pixels.Stride + (rect.Left + left) * 4;
            int rowInk = 0;
            for (int x = 0; x < width; x++)
            {
                byte* p = row + x * 4;
                rowInk += mask[(y - rect.Top) * rect.Width + left + x];
                if (p[0] < 70 && p[1] < 70 && p[2] < 70)
                    dark++;
            }
            if (rowInk >= minimumRowInk)
            {
                top = Math.Min(top, y);
                bottom = y + 1;
            }
        }
        if (bottom <= top)
            return null;
        double referenceHeight = (bottom - top) * (double)Area.ReferenceHeight / size.Height;
        if (!round && referenceHeight <= 11 && referenceWidth <= (english ? 9 : 7) &&
            (top - rect.Top) * 2 >= rect.Height && dark * 15 >= rect.Height * width)
            return ',';
        if (requireOutline && dark * (round ? 5 : 10) < rect.Height * width)
            return null;
        if (!english && round && referenceWidth is >= 5 and <= 12 && referenceHeight >= 30)
            return '/';
        if (english)
        {
            if (referenceHeight is < 22 or > 36 || referenceWidth is < 6 or > 26)
                return null;
        }
        else if (referenceHeight < (round ? 23 : 15) || referenceHeight > (round ? 32 : 23) ||
            referenceWidth < (round ? 12 : 7) || referenceWidth > (round ? 25 : 17))
            return null;

        int height = bottom - top;
        Span<byte> shape = stackalloc byte[12];
        shape.Clear();
        for (int y = 0; y < shape.Length; y++)
        for (int x = 0; x < 8; x++)
        {
            // Average an area of each cell, including when a low-resolution glyph is smaller than the grid.
            int yMin = Math.Min(height - 1, (y * height + 6) / 12);
            int yMax = Math.Max(yMin + 1, ((y + 1) * height + 6) / 12);
            int xMin = Math.Min(width - 1, (x * width + 4) / 8);
            int xMax = Math.Max(xMin + 1, ((x + 1) * width + 4) / 8);
            int count = 0;
            for (int py = yMin; py < yMax; py++)
            for (int px = xMin; px < xMax; px++)
            {
                count += mask[(top + py - rect.Top) * rect.Width + left + px];
            }
            if (count * 2 >= (yMax - yMin) * (xMax - xMin))
                shape[y] |= (byte)(128 >> x);
        }
        if (english)
        {
            // A slash crosses from the upper-right to the lower-left with no
            // vertical stem. A narrow 1 retains ink on its right side below.
            if (round && referenceWidth <= 18 &&
                (shape[2] & 0xE0) == 0 && (shape[2] & 0x0F) != 0 &&
                (shape[9] & 0x07) == 0 && (shape[9] & 0xF0) != 0)
                return '/';
            return MatchDigit(shape, EnglishDigits, maxDistance: 18);
        }
        var templates = round ? RoundDigits : size.Width < 1440 ? SmallCounterDigits : CounterDigits;
        var digit = MatchDigit(shape, templates);
        if (digit is null && !round && size.Width < 1440)
        {
            int distance = 0;
            for (int y = 0; y < shape.Length; y++)
                distance += BitOperations.PopCount((uint)(shape[y] ^ SmallCounterNine[y]));
            if (distance <= 5)
                return '9';
        }
        return digit;
    }

    private static unsafe bool IsInk(byte* p)
    {
        int low = Math.Min(p[0], Math.Min(p[1], p[2]));
        return low >= 180 && Math.Max(p[0], Math.Max(p[1], p[2])) - low <= 27;
    }

    private static unsafe bool HasGlyphOutline(BitmapData pixels, int width, int x, int y, int span, int height)
    {
        byte* pixel = (byte*)pixels.Scan0 + y * pixels.Stride + x * 4;
        int vertical = OpposingOutlineWidth(pixel, pixels.Stride, y, pixels.Height - 1 - y, height);
        return vertical <= span || (vertical <= height &&
            OpposingOutlineWidth(pixel, 4, x, width - 1 - x, span) <= span);
    }

    private static unsafe int OpposingOutlineWidth(byte* pixel, int step, int before, int after, int span)
    {
        for (int i = 1; i < span && i <= before; i++)
        {
            if (!IsOutline(pixel - i * step))
                continue;
            for (int j = 1; j <= span - i && j <= after; j++)
            {
                if (IsOutline(pixel + j * step))
                    return i + j;
            }
            break;
        }
        return int.MaxValue;
    }

    private static unsafe bool IsOutline(byte* p)
    {
        int high = Math.Max(p[0], Math.Max(p[1], p[2]));
        return high <= 100 && high - Math.Min(p[0], Math.Min(p[1], p[2])) <= 32;
    }

    private static char? MatchDigit(ReadOnlySpan<byte> shape, byte[][][] digits, int maxDistance = 25)
    {
        int best = int.MaxValue, second = int.MaxValue, match = -1;
        for (int digit = 0; digit < digits.Length; digit++)
        {
            int distance = int.MaxValue;
            foreach (byte[] sample in digits[digit])
            {
                int difference = 0;
                for (int y = 0; y < shape.Length; y++)
                    difference += BitOperations.PopCount((uint)(shape[y] ^ sample[y]));
                distance = Math.Min(distance, difference);
            }
            if (distance < best)
            {
                second = best;
                best = distance;
                match = digit;
            }
            else
                second = Math.Min(second, distance);
        }
        return best <= maxDistance && second - best >= 3 ? (char)('0' + match) : null;
    }

    private static int ScaleWidth(int width, int bitmapWidth) =>
        (width * bitmapWidth + Area.ReferenceWidth - 1) / Area.ReferenceWidth;

    private static byte[][][] MakeDigits(string[] rows) =>
        rows.Select(row => row.Split(' ').Select(Convert.FromHexString).ToArray()).ToArray();

    [GeneratedRegex(@"\A(?:[0-9]{1,3}(?:,[0-9]{3})*)\z")]
    private static partial Regex CounterFormat();

    [GeneratedRegex(@"\A[0-9]{1,7}(?:/[0-9]{1,7})?\z")]
    private static partial Regex RoundFormat();
}
