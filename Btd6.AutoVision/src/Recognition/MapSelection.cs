using System.Drawing.Imaging;
using System.Text.Json;
using System.Text.Json.Serialization;

internal enum MapBorder { Default, Bronze, Silver, Gold, Black }

internal sealed record MapProgress(string Tier,
    [property: JsonConverter(typeof(JsonStringEnumConverter<MapBorder>))] MapBorder Border,
    [property: JsonIgnore] string MedalNames)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CollectionBonus { get; init; }

    public string[] Medals => MedalNames.Split('、', StringSplitOptions.RemoveEmptyEntries);

    [JsonIgnore]
    public string BorderLabel => Border switch
    {
        MapBorder.Bronze => "橘红边框",
        MapBorder.Silver => "银色边框",
        MapBorder.Gold => "金色边框",
        MapBorder.Black => "黑金边框",
        _ => "初始边框"
    };

    public string Describe() => BorderLabel + " · " + (MedalNames.Length == 0 ? "无徽章" : MedalNames);
}

internal sealed class MapSelection
{
    private readonly MapTemplate[] catalog;
    private sealed record MapTemplate(string Name, string Tier, byte[] Rgb);

    private static readonly (MapBorder Border, Color Color)[] BorderColors =
    [
        (MapBorder.Default, Color.FromArgb(200, 164, 111)),
        (MapBorder.Bronze, Color.FromArgb(219, 136, 18)),
        (MapBorder.Silver, Color.FromArgb(182, 204, 220)),
        (MapBorder.Gold, Color.FromArgb(255, 203, 0)),
        (MapBorder.Black, Color.FromArgb(28, 38, 53))
    ];

    // The UI assigns each mode a fixed slot, including when an earlier medal is missing.
    private static readonly (string Name, int X, int Y, Color Center)[] Medals =
    [
        ("Easy", 50, 235, Color.FromArgb(242, 192, 108)),
        ("Primary Only", 22, 264, Color.FromArgb(243, 199, 119)),
        ("Deflation", 75, 261, Color.FromArgb(243, 198, 115)),
        ("Medium", 136, 226, Color.FromArgb(190, 218, 232)),
        ("Military Only", 113, 259, Color.FromArgb(198, 223, 235)),
        ("Apopalypse", 161, 252, Color.FromArgb(197, 222, 235)),
        ("Reverse", 137, 270, Color.FromArgb(198, 223, 235)),
        ("Hard", 225, 237, Color.FromArgb(255, 237, 0)),
        ("Magic Monkeys Only", 193, 238, Color.FromArgb(255, 237, 0)),
        ("Double HP MOABs", 204, 266, Color.FromArgb(255, 235, 0)),
        ("Half Cash", 244, 265, Color.FromArgb(255, 229, 0)),
        ("Alternate Bloons Rounds", 256, 236, Color.FromArgb(255, 236, 0))
    ];

    private const int PointCount = 216;
    private static readonly (string Label, Area Bounds)[] LegacySpecialModes =
    [
        ("双倍现金模式", new Area(204, 935, 90, 50)),
        ("快速路径模式", new Area(204, 993, 90, 50))
    ];

    private static readonly (string Label, Area Bounds)[] LegacySpecialModesWithMods =
    [
        ("双倍现金模式", new Area(204, 903, 90, 50)),
        ("快速路径模式", new Area(204, 958, 90, 50)),
        ("模组开关", new Area(204, 1013, 90, 50))
    ];

    // Clients with the talent switch use four evenly spaced rows. Identify each
    // row by its icon because optional switches can change the display order.
    private static readonly int[] SpecialModeRows = [848, 903, 958, 1013];

    public MapSelection(string path)
    {
        catalog = JsonSerializer.Deserialize<MapTemplate[]>(File.ReadAllBytes(path),
            JsonSerializerOptions.Web) ?? [];
        if (catalog.Length == 0 || catalog.Any(map => map.Rgb.Length != PointCount * 3))
            throw new InvalidDataException("地图特征库为空或有损坏的特征。");
    }

    public unsafe (string Screen, VisualControl[] Cards)? Locate(Bitmap bitmap, bool currentLayout = false,
        bool searchOpen = false, bool coop = false)
    {
        var data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height),
            ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try
        {
            var pixels = new Frame(data);
            var close = pixels.Read(643, 42);
            bool hasSearch = currentLayout ? searchOpen : close.R >= 170 && close.R - close.G >= 65 && close.G > close.B + 20 &&
                Error(pixels.Read(710, 35), Color.FromArgb(89, 142, 213)) <= 45;
            int offset = hasSearch ? 74 : 0;
            var cards = new List<VisualControl>();
            if (hasSearch)
                cards.Add(new VisualControl("关闭搜索", currentLayout
                    ? new Area(633, 19, 51, 51) : new Area(616, 14, 56, 54), null));
            var grid = ReadGrid(pixels, (currentLayout ? 120 : 130) + offset, currentLayout, coop);
            if (!currentLayout)
            {
                // Updated clients can still match the legacy back button.
                var raised = ReadGrid(pixels, 120 + offset, allowLocks: true);
                if (raised.Cards.Count > grid.Cards.Count ||
                    (raised.Cards.Count == grid.Cards.Count && raised.Error < grid.Error))
                    grid = raised;
            }
            cards.AddRange(grid.Cards);

            if (hasSearch)
            {
                // The empty search placeholder is muted blue. Entered text uses bright white.
                int bright = 0;
                for (int y = 31; y <= 61; y += 2)
                for (int x = 797; x < 1187; x += 2)
                {
                    var color = pixels.Read(x, y);
                    if (color.R >= 194 && Math.Abs(color.R - color.B) <= 44)
                        bright++;
                }
                bool entered = bright >= 4;
                cards.Add(new VisualControl("地图名称输入框", currentLayout
                    ? new Area(789, 17, 405, 57) : new Area(691, 0, 509, 106), entered ? "已输入" : "空"));
                return (entered ? "map_search_results" : "map_search", cards.ToArray());
            }
            return cards.Count == 0 ? null : ("maps", cards.ToArray());
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    private (List<VisualControl> Cards, double Error) ReadGrid(Frame pixels, int firstRow, bool allowLocks, bool coop = false)
    {
        var cards = new List<VisualControl>();
        double totalError = 0;
        Span<byte> artwork = stackalloc byte[PointCount * 3];
        Span<int> rows = [firstRow, firstRow + 313];
        Span<int> columns = [355, 779, 1203];
        foreach (int y in rows)
        foreach (int x in columns)
        {
            bool locked = allowLocks && CardLock.IsPresent(pixels.Read, x + 181, y + 152);
            bool bonus = HasCollectionBonus(pixels, x, y);
            var border = locked || coop ? MapBorder.Default : ReadBorder(pixels, x, y, bonus);
            if (border is null)
                continue;

            ReadArtwork(pixels, x, y, artwork);
            double error;
            MapTemplate? candidate = null;
            var map = (coop || bonus) && !locked ? FindCoopMap(artwork, out error, out candidate)
                : FindMap(artwork, locked, out error);
            // Some co-op thumbnails (notably Candy Falls) sit four pixels lower
            // at 720p. Retry only a distinct near miss and require the same winner.
            if (coop && !locked && map is null && error is > 1 and <= 1.7 && candidate is not null)
            {
                ReadArtwork(pixels, x, y + 6, artwork);
                if (FindCoopMap(artwork, out double alignedError, out _) == candidate)
                    (map, error) = (candidate, alignedError);
            }
            if (map is null)
                continue;

            totalError += error;
            var medals = locked || coop ? [] : ReadMedals(pixels, x, y, border.Value);
            var progress = new MapProgress(map.Tier, border.Value, string.Join("、", medals)) { CollectionBonus = bonus };
            var bounds = new Area(x, y, 362, 281);
            cards.Add(new VisualControl(map.Name, bounds, locked ? "锁定" : coop ? null : progress.Describe(), progress));
        }
        return (cards, totalError);
    }

    public static Detection AddDetails(Bitmap bitmap, Detection detection)
    {
        var controls = new List<VisualControl>(detection.Controls);
        var data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height),
            ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try
        {
            var frame = new Frame(data);
            if (controls.Any(GamePages.Maps.SearchQuery.Matches))
            {
                if (CollectionFilter(frame) is { } gift)
                    controls.Add(new VisualControl("收集活动筛选", gift, null));
                if (FindChallengeFilter(frame, MonkeyTeamsSamples, Color.FromArgb(255, 120, 18), 120, 1) is { } teams)
                    controls.Add(new VisualControl("猴子小队挑战筛选", teams, null));
                else if (FindChallengeFilter(frame, GoldenBloonSamples, Color.FromArgb(239, 199, 22),
                    Area.ReferenceHeight - 32, 3) is { } golden)
                    controls.Add(new VisualControl("金气球挑战筛选", golden, null));
            }
            var modes = ReadSpecialModes(frame);
            if (modes.Count > 0)
            {
                controls.AddRange(modes);
                return detection with { Controls = controls.ToArray() };
            }

            // Keep recognizing older clients that use only two or three rows.
            var pencil = frame.Average(234, 1033, 1);
            var clipboard = frame.Average(220, 1040, 1);
            bool hasModIcon = pencil.R > 190 && pencil.G > 95 && pencil.B < 65 &&
                Error(clipboard, Color.FromArgb(169, 176, 186)) < 65;
            foreach (var (label, bounds) in hasModIcon ? LegacySpecialModesWithMods : LegacySpecialModes)
            {
                if (ReadSpecialMode(frame, bounds) is { } state)
                    controls.Add(new VisualControl(label, bounds, state));
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
        return detection with { Controls = controls.ToArray() };
    }

    private static List<VisualControl> ReadSpecialModes(Frame frame)
    {
        var controls = new List<VisualControl>();
        foreach (int row in SpecialModeRows)
        {
            var bounds = new Area(204, row, 90, 50);
            if (ReadSpecialMode(frame, bounds) is not { } state ||
                ReadSpecialModeLabel(frame, bounds) is not { } label)
                continue;
            controls.Add(new VisualControl(label, bounds, state));
        }
        return controls;
    }

    private static string? ReadSpecialModeLabel(Frame frame, Area bounds)
    {
        int orange = 0, green = 0, pink = 0, cyan = 0;
        for (int y = bounds.Y + 4; y <= bounds.Y + 46; y += 2)
        for (int x = bounds.X + 6; x <= bounds.X + 50; x += 2)
        {
            var color = frame.Read(x, y);
            if (color.R > 180 && color.G is > 65 and < 190 && color.B < 100)
                orange++;
            if (color.G > 140 && color.G > color.R * 1.25 && color.G > color.B * 1.15)
                green++;
            if (color.R > 170 && color.B > 80 && color.G < 150 && color.R > color.G * 1.25)
                pink++;
            if (color.B > 150 && color.G > 130 && color.B > color.R * 1.25)
                cyan++;
        }

        if (green >= 12)
            return "快速路径模式";
        if (pink >= 12)
            return "天赋开关";
        if (orange >= 55)
            return "双倍现金模式";
        return cyan >= 225 ? "模组开关" : null;
    }

    // Sample the blue button face on both sides and the highlight, shadow and
    // tapered base of the balloon. Map cards can show the same balloon alone.
    private static readonly (int X, int Y, Color Color)[] GoldenBloonSamples =
    [
        (-23, 0, Color.FromArgb(21, 185, 236)), (23, 0, Color.FromArgb(21, 185, 236)),
        (0, -24, Color.FromArgb(27, 191, 242)), (-16, 17, Color.FromArgb(17, 181, 232)),
        (16, 17, Color.FromArgb(17, 181, 232)), (8, -12, Color.FromArgb(254, 251, 145)),
        (-10, -7, Color.FromArgb(231, 179, 2)), (0, 8, Color.FromArgb(219, 161, 0)),
        (0, 16, Color.FromArgb(241, 192, 17))
    ];

    // The orange ribbon and dark shield also appear on cards. Require the cyan button around them.
    private static readonly (int X, int Y, Color Color)[] MonkeyTeamsSamples =
    [
        (-23, -7, Color.FromArgb(23, 187, 238)), (23, -7, Color.FromArgb(23, 187, 238)),
        (0, -22, Color.FromArgb(27, 191, 242)), (-16, 19, Color.FromArgb(17, 181, 232)),
        (16, 19, Color.FromArgb(17, 181, 232)), (-10, -9, Color.FromArgb(0, 37, 67)),
        (10, -9, Color.FromArgb(0, 37, 67)), (0, 13, Color.FromArgb(3, 38, 66)),
        (-16, 7, Color.FromArgb(254, 125, 21)), (16, 7, Color.FromArgb(254, 125, 21))
    ];

    private static Area? CollectionFilter(Frame frame)
    {
        static bool Blue(Color c) => c.B > 170 && c.G > 130 && c.R < 100;
        for (int x = 1220; x < Area.ReferenceWidth - 32; x++)
        {
            if (!Blue(frame.Read(x - 26, 43)) || !Blue(frame.Read(x + 26, 43)) ||
                !Blue(frame.Read(x, 17)) || !CollectionEvent.Gold(frame.Read(x, 52))) continue;
            if (CollectionEvent.Red(frame.Read(x - 12, 32)) && CollectionEvent.Red(frame.Read(x + 12, 32)) &&
                CollectionEvent.Red(frame.Read(x - 12, 48)) && CollectionEvent.Red(frame.Read(x + 12, 48)))
                return new(x - 30, 12, 60, 60);
        }
        return null;
    }

    private static Area? FindChallengeFilter(Frame frame, (int X, int Y, Color Color)[] samples,
        Color center, int lastY, int step)
    {
        const int halfSize = 32;
        Area? best = null;
        int bestError = int.MaxValue;
        for (int y = halfSize; y <= lastY; y += step)
        for (int x = halfSize; x <= Area.ReferenceWidth - halfSize; x += step)
        {
            if (Error(frame.Read(x, y), center) > 64)
                continue;
            int error = 0;
            foreach (var sample in samples)
            {
                int difference = Error(frame.Read(x + sample.X, y + sample.Y), sample.Color);
                if (difference > 78)
                {
                    error = int.MaxValue;
                    break;
                }
                error += difference;
            }
            if (error < bestError && error <= 30 * samples.Length)
            {
                bestError = error;
                best = new Area(x - halfSize, y - halfSize, 2 * halfSize, 2 * halfSize);
            }
        }
        return best;
    }

    private static string? ReadSpecialMode(Frame frame, Area bounds)
    {
        // The blue rim confirms that this toggle is available. Only the square on
        // the right contains the checkmark. The Fast Track icon is itself green.
        int rim = 0;
        for (int x = bounds.X + 38; x <= bounds.X + 72; x += 4)
        for (int y = bounds.Y + 44; y <= bounds.Y + 46; y++)
        {
            var color = frame.Read(x, y);
            if (color.G >= 155 && color.G - color.R >= 65 && color.B - color.G >= 15)
                rim++;
        }
        if (rim < 10)
            return null;

        int green = 0, dark = 0;
        for (int y = bounds.Y + 16; y <= bounds.Y + 38; y += 2)
        for (int x = bounds.X + 53; x <= bounds.X + 79; x += 2)
        {
            var color = frame.Read(x, y);
            if (color.G >= 175 && color.G - color.R >= 75 && color.G - color.B >= 100)
                green++;
            if (color.R <= 25 && color.G is >= 45 and <= 90 &&
                color.B is >= 65 and <= 115 && color.B >= color.G + 10)
                dark++;
        }
        if (green >= 14)
            return "开启";
        return green <= 3 && dark >= 130 ? "关闭" : null;
    }

    // The gift obscures the right border and part of the artwork. Verify the bow,
    // vertical ribbon and both flanks before using the opposite border and trimmed match.
    private static bool HasCollectionBonus(Frame frame, int x, int y)
    {
        int red = 0, yellow = 0;
        for (int dx = 0; dx <= 12; dx += 3)
        {
            if (CollectionEvent.Red(frame.Read(x + 316 + dx, y + 129))) red++;
            if (CollectionEvent.Red(frame.Read(x + 357 + dx, y + 129))) red++;
            if (CollectionEvent.Gold(frame.Read(x + 336 + dx, y + 159))) yellow++;
        }
        return red >= 7 && yellow >= 3 && CollectionEvent.Red(frame.Read(x + 324, y + 161)) &&
            CollectionEvent.Red(frame.Read(x + 361, y + 161));
    }

    private static MapBorder? ReadBorder(Frame frame, int x, int y, bool bonus)
    {
        Span<int> counts = stackalloc int[BorderColors.Length];
        counts.Clear();
        for (int dy = 74; dy <= 204; dy += 13)
        {
            var inner = frame.Read(x + (bonus ? 8 : 353), y + dy);
            var outer = frame.Read(x + (bonus ? 6 : 355), y + dy);
            for (int i = 0; i < BorderColors.Length; i++)
            {
                if (Math.Min(Error(inner, BorderColors[i].Color), Error(outer, BorderColors[i].Color)) <= 51)
                    counts[i]++;
            }
        }

        for (int i = 0; i < counts.Length; i++)
        {
            if (counts[i] >= 6)
                return BorderColors[i].Border;
        }
        return null;
    }

    private static void ReadArtwork(Frame frame, int x, int y, Span<byte> output)
    {
        int index = 0;
        for (int row = 0; row < 12; row++)
        for (int column = 0; column < 20; column++)
        {
            if (row < 4 && (column < 3 || column > 16))
                continue;
            var color = frame.Average(x + 12 + (column + 1.5) * 338 / 22,
                y + 11 + (row + 5.5) * 219 / 19, 3);
            output[index++] = color.R;
            output[index++] = color.G;
            output[index++] = color.B;
        }
    }

    private static readonly int[] LockedArtworkOffsets = Enumerable.Range(0, 12)
        .SelectMany(row => Enumerable.Range(0, 20)
            .Where(column => row >= 4 || column is >= 3 and <= 16)
            .Select(column => (Row: row, Column: column)))
        .Select((point, index) => (point, index))
        .Where(entry => (entry.point.Row is < 1 or > 7 || entry.point.Column is < 7 or > 12) &&
            (entry.point.Row < 7 || entry.point.Column > 5))
        .SelectMany(entry => Enumerable.Range(entry.index * 3, 3))
        .ToArray();

    internal string? LobbyMap(Frame frame)
    {
        Span<byte> artwork = stackalloc byte[PointCount * 3];
        ReadArtwork(frame, 320, 169, artwork);
        return FindCoopMap(artwork, out _, out _)?.Name;
    }

    // Trim the most disturbed RGB samples as whole pixels. White dividers, the
    // central A and event icons move between maps, so a fixed mask loses detail.
    private MapTemplate? FindCoopMap(ReadOnlySpan<byte> artwork, out double error, out MapTemplate? candidate)
    {
        const int kept = 164;
        Span<int> costs = stackalloc int[PointCount];
        MapTemplate? best = null;
        double first = double.MaxValue, second = double.MaxValue;
        foreach (var map in catalog)
        {
            for (int i = 0; i < artwork.Length; i += 3)
                costs[i / 3] = Math.Min(72, Math.Abs(artwork[i] - map.Rgb[i])) +
                    Math.Min(72, Math.Abs(artwork[i + 1] - map.Rgb[i + 1])) +
                    Math.Min(72, Math.Abs(artwork[i + 2] - map.Rgb[i + 2]));
            costs.Sort();
            int total = 0;
            foreach (int cost in costs[..kept])
                total += cost;
            double mean = total / (3.0 * kept);
            if (mean < first)
                (best, first, second) = (map, mean, first);
            else
                second = Math.Min(second, mean);
        }
        error = first / 20;
        candidate = second - first >= 4 ? best : null;
        return first <= 20 ? candidate : null;
    }

    private MapTemplate? FindMap(ReadOnlySpan<byte> artwork, bool locked, out double error)
    {
        if (locked)
            return FindLockedMap(artwork, out error);
        MapTemplate? best = null;
        int lowest = int.MaxValue, runnerUp = int.MaxValue;
        foreach (var map in catalog)
        {
            int cost = 0;
            for (int i = 0; i < artwork.Length; i++)
                cost += Math.Min(72, Math.Abs(artwork[i] - map.Rgb[i]));
            if (cost < lowest)
            {
                runnerUp = lowest;
                lowest = cost;
                best = map;
            }
            else if (cost < runnerUp)
                runnerUp = cost;
        }
        error = lowest / (23.0 * artwork.Length);
        return lowest <= 23 * artwork.Length && runnerUp - lowest >= 5 * artwork.Length ? best : null;
    }

    private MapTemplate? FindLockedMap(ReadOnlySpan<byte> artwork, out double error)
    {
        // Locked thumbnails retain roughly a third of the original artwork.
        // Skip the lock and the lower-left "new" ribbon, and allow for minor highlights.
        const double artworkOpacity = 0.32;
        ReadOnlySpan<int> tint = [50, 61, 67];
        MapTemplate? best = null;
        double lowest = double.MaxValue, runnerUp = double.MaxValue;
        foreach (var map in catalog)
        {
            double cost = 0;
            foreach (int offset in LockedArtworkOffsets)
                cost += Math.Min(20, Math.Abs(artwork[offset] - artworkOpacity * map.Rgb[offset] - tint[offset % 3]));
            if (cost < lowest)
            {
                runnerUp = lowest;
                lowest = cost;
                best = map;
            }
            else if (cost < runnerUp)
                runnerUp = cost;
        }
        error = lowest / (9 * LockedArtworkOffsets.Length);
        return lowest <= 9 * LockedArtworkOffsets.Length && runnerUp - lowest >= 1.6 * LockedArtworkOffsets.Length
            ? best : null;
    }

    private static List<string> ReadMedals(Frame frame, int x, int y, MapBorder border)
    {
        int guaranteed = border switch
        {
            MapBorder.Bronze => 3,
            MapBorder.Silver => 7,
            MapBorder.Gold or MapBorder.Black => Medals.Length,
            _ => 0
        };
        var earned = new List<string>();
        for (int i = 0; i < Medals.Length; i++)
        {
            var medal = Medals[i];
            if (i < guaranteed ||
                Error(frame.Average(x + medal.X, y + medal.Y, 2), medal.Center) <= 72)
                earned.Add(medal.Name);
        }
        if (guaranteed == Medals.Length ||
            (HasSkullEye(frame, x + 305, y + 227) && HasSkullEye(frame, x + 319, y + 225)))
            earned.Add("Impoppable");

        if (border == MapBorder.Black)
            earned.Add("CHIMPS（无重试）");
        else if (border == MapBorder.Gold)
            earned.Add("CHIMPS（重试通关）");
        else
        {
            // On incomplete borders, the small skull badge encodes CHIMPS independently.
            var center = frame.Average(x + 334, y + 265, 1);
            var left = frame.Average(x + 329, y + 265, 1);
            var right = frame.Average(x + 338, y + 265, 1);
            var teeth = frame.Average(x + 334, y + 272, 1);
            if (center.B >= 185 && teeth.B >= 150 &&
                center.B - left.B >= 75 && center.B - right.B >= 75)
            {
                earned.Add(left.R > left.B + 40 || right.R > right.B + 40
                    ? "CHIMPS（重试通关）" : "CHIMPS（无重试）");
            }
        }
        return earned;
    }

    private static bool HasSkullEye(Frame frame, int x, int y)
    {
        // Sample both purple eyes. The light blue skull itself can blend into a silver border.
        for (int dy = -2; dy <= 2; dy++)
        for (int dx = -2; dx <= 2; dx++)
        {
            var color = frame.Read(x + dx, y + dy);
            if (color.B >= 175 && color.R - color.G >= 65 && color.B - color.G >= 110)
                return true;
        }
        return false;
    }

    private static int Error(Color first, Color second) =>
        Math.Abs(first.R - second.R) + Math.Abs(first.G - second.G) + Math.Abs(first.B - second.B);

    internal readonly unsafe struct Frame(BitmapData data)
    {
        public Color Read(double x, double y)
        {
            var row = (byte*)data.Scan0 + (int)(y * data.Height / Area.ReferenceHeight) * data.Stride;
            var pixel = row + (int)(x * data.Width / Area.ReferenceWidth) * 4;
            return Color.FromArgb(pixel[2], pixel[1], pixel[0]);
        }

        public Color Average(double x, double y, int radius)
        {
            int red = 0, green = 0, blue = 0;
            for (int dy = -radius; dy <= radius; dy += radius)
            for (int dx = -radius; dx <= radius; dx += radius)
            {
                var color = Read(x + dx, y + dy);
                red += color.R;
                green += color.G;
                blue += color.B;
            }
            return Color.FromArgb(red / 9, green / 9, blue / 9);
        }
    }
}
