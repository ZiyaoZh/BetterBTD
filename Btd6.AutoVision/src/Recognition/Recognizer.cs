using System.Drawing.Imaging;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

internal sealed record Area(int X, int Y, int W, int H)
{
    public const int ReferenceWidth = 1920;
    public const int ReferenceHeight = 1080;

    public Rectangle Scale(int width, int height) => Rectangle.FromLTRB(
        X * width / ReferenceWidth, Y * height / ReferenceHeight,
        (X + W) * width / ReferenceWidth, (Y + H) * height / ReferenceHeight);

    public int[] Offsets()
    {
        var rect = Scale(FrameFeatures.Width, FrameFeatures.Height);
        if (rect.Width == 0 || rect.Height == 0)
            throw new InvalidDataException($"识别区域过小：{this}");
        return Enumerable.Range(rect.Top, rect.Height)
            .SelectMany(y => Enumerable.Range(rect.Left, rect.Width)
                .Select(x => (y * FrameFeatures.Width + x) * 3))
            .ToArray();
    }
}

internal sealed record VisualControl(string Label, Area Bounds, string? State,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MapProgress? Map = null);
internal sealed record ProfileDefinition(string Key, string Screen, string? Name,
    Area[] Anchors, VisualControl[] Controls, double Limit = 25, double Bias = 0, bool Fallback = false,
    Dictionary<string, ModeIndicators>? Modes = null, string? Owner = null, bool ControlOnly = false);
internal sealed record Detection(string? Id, string Name, VisualControl[] Controls, string? PopupId = null)
{
    [JsonIgnore]
    public GamePage? Page => Id is null ? null : GamePages.Find(Id);
    [JsonIgnore]
    public GamePopup? Popup => PopupId is null ? null : GamePages.Popups[PopupId];
    [JsonIgnore]
    public ControlContainer? ActiveContainer => (ControlContainer?)Popup ?? Page;

    public ObservedControl? Find(GameControl control, string? instanceId = null) =>
        ActiveContainer?.Controls.Contains(control) == true
            ? Controls.Where(control.Matches).Select(control.Read)
                .FirstOrDefault(observed => observed.InstanceId == instanceId)
            : null;
}

internal static class FrameFeatures
{
    public const int Width = 100;
    public const int Height = 56;
    public const int Length = Width * Height * 3;

    public static unsafe byte[] Read(Bitmap image, int verticalOffset = 0, Point pixelOffset = default)
    {
        var pixels = image.LockBits(new Rectangle(0, 0, image.Width, image.Height),
            ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try
        {
            Span<int> columns = stackalloc int[Width * 3];
            for (int i = 0; i < columns.Length; i++)
            {
                int sourceX = (2 * i + 1) * image.Width / (6 * Width) + pixelOffset.X;
                columns[i] = Math.Clamp(sourceX, 0, image.Width - 1) * 4;
            }
            Span<int> rows = stackalloc int[Height * 3];
            for (int i = 0; i < rows.Length; i++)
            {
                int sourceY = (int)(((2 * i + 1) * Area.ReferenceHeight + verticalOffset * (6 * Height))
                    * (long)image.Height / (6 * Height * Area.ReferenceHeight));
                rows[i] = Math.Clamp(sourceY + pixelOffset.Y, 0, image.Height - 1) * pixels.Stride;
            }
            var features = new byte[Length];
            int index = 0;
            for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                int blue = 0, green = 0, red = 0;
                for (int dy = 0; dy < 3; dy++)
                {
                    var row = (byte*)pixels.Scan0 + rows[3 * y + dy];
                    for (int dx = 0; dx < 3; dx++)
                    {
                        var pixel = row + columns[3 * x + dx];
                        blue += pixel[0];
                        green += pixel[1];
                        red += pixel[2];
                    }
                }
                features[index++] = (byte)(blue / 9);
                features[index++] = (byte)(green / 9);
                features[index++] = (byte)(red / 9);
            }
            return features;
        }
        finally
        {
            image.UnlockBits(pixels);
        }
    }
}

internal sealed class Recognizer
{
    private const int Magic = 0x32564442;
    private readonly Profile[] profiles;
    private readonly Profile[] globalPopups;
    private readonly Profile raceIcon;
    private readonly Dictionary<string, Profile[][]> controlProfiles;
    private readonly Profile[] currentMapProfiles;
    private readonly Profile[] resultProfiles;
    private readonly Profile playerLevelUp;
    private readonly (int[] Offsets, byte[] Sample)[] mapBackButtons;
    private static readonly int[] LevelStarTip = new Area(933, 386, 49, 20).Offsets();
    private static readonly int[] LevelRibbonLeft = new Area(812, 550, 57, 39).Offsets();
    private static readonly int[] LevelRibbonRight = new Area(1040, 550, 57, 39).Offsets();
    private static readonly int[] LevelBackdropLeft = new Area(520, 430, 76, 76).Offsets();
    private static readonly int[] LevelBackdropRight = new Area(1324, 430, 76, 76).Offsets();
    private readonly MapSelection maps;
    private readonly FeaturedInstas? featuredInstas;
    private readonly CoopRecognition coop;
    private readonly Profile[] heroProfiles;
    private readonly Dictionary<string, byte[]> heroTitles;
    private static readonly Area HeroName = new(653, 20, 269, 77);
    private static readonly int[] HeroNameOffsets = HeroName.Offsets();
    private readonly Dictionary<string, Profile> mapProfiles;

    private record Anchor(int[] Offsets);
    private record Control(VisualControl Definition, int[] Offsets);
    private record Profile(ProfileDefinition Definition, string Name, Anchor[] Anchors, Control[] Controls,
        byte[][] Samples);

    // Full-size mode badges float above the dialog. The corners of their rectangular
    // templates can show the co-op overlay or the dimmed map instead of the badge.
    private static void MaskIntroBackdrop(Anchor[] anchors, byte[][] samples, bool shrinking = false)
    {
        var offsets = anchors[0].Offsets;
        var keep = offsets.Select(offset =>
        {
            var pixel = offset / 3;
            var dx = (pixel % FrameFeatures.Width + 0.5) * Area.ReferenceWidth / FrameFeatures.Width - 960;
            var y = (pixel / FrameFeatures.Width + 0.5) * Area.ReferenceHeight / FrameFeatures.Height;
            var dy = y - (shrinking ? 384 : 248);
            // Shrinking templates combine the small badge and the ribbon in one anchor.
            return shrinking ? y >= 400 || dx * dx + dy * dy <= 34 * 34
                             : dx * dx + dy * dy <= 87 * 87;
        }).ToArray();
        anchors[0] = new Anchor(offsets.Where((_, j) => keep[j]).ToArray());
        // Each offset has three consecutive color bytes. Keep the remaining anchors
        // and controls in their original order without changing the on-disk model.
        for (int i = 0; i < samples.Length; i++)
            samples[i] = samples[i].Where((_, j) => j / 3 >= keep.Length || keep[j / 3]).ToArray();
    }

    public Recognizer(string configPath, string modelPath)
    {
        var config = File.ReadAllBytes(configPath);
        var definitions = ReadDefinitions(config);
        foreach (var definition in definitions)
        {
            if (GamePages.Find(definition.Screen) is null && !GamePages.Popups.ContainsKey(definition.Screen))
                throw new InvalidDataException($"未注册的识别页面 {definition.Screen}。");
            if (definition.Owner is { } owner &&
                GamePages.Find(owner)?.Popups.Any(p => p.Id == definition.Screen) != true)
                throw new InvalidDataException($"页面 {owner} 未声明弹窗 {definition.Screen}。");
        }
        var samples = ReadModel(config, definitions, modelPath);
        profiles = definitions.Select((definition, i) =>
        {
            var anchors = definition.Anchors.Select(a => new Anchor(a.Offsets())).ToArray();
            if (definition.Key is "impoppable_intro" or "sandbox_intro" or "chimps_intro" or
                "half_cash_intro" or "deflation_intro" or "freeplay_intro" or "golden_bloon_intro" or "monkey_teams_intro" or
                "race_intro" or "coop_intro")
                MaskIntroBackdrop(anchors, samples[i]);
            else if (definition.Key is "chimps_intro_shrinking" or "deflation_intro_shrinking" or "freeplay_intro_shrinking")
                MaskIntroBackdrop(anchors, samples[i], shrinking: true);
            var controls = definition.Controls.Select(c => new Control(c, c.Bounds.Offsets())).ToArray();
            return new Profile(definition, definition.Name ?? definition.Screen, anchors, controls, samples[i]);
        }).ToArray();
        raceIcon = profiles.Single(p => p.Definition.Key == "home_race");
        // Match each optional control only after its host page has been established.
        controlProfiles = profiles.Where(p => p.Definition.ControlOnly)
            .GroupBy(p => p.Definition.Screen)
            .ToDictionary(g => g.Key, g => g.GroupBy(p => p.Controls.Single().Definition.Label)
                .Select(variants => variants.ToArray()).ToArray());
        globalPopups = profiles.Where(p => p.Definition.Screen == GamePopups.NetworkError.Id).ToArray();
        profiles = profiles.Where(p => p != raceIcon && !p.Definition.ControlOnly && !globalPopups.Contains(p)).ToArray();
        heroProfiles = profiles.Where(p => p.Definition.Screen == "heroes").ToArray();
        heroTitles = JsonSerializer.Deserialize<Dictionary<string, byte[]>>(File.ReadAllBytes(
            Path.Combine(Path.GetDirectoryName(configPath)!, "hero-titles.json")))!;
        currentMapProfiles = profiles.Where(profile =>
            profile.Definition.Key is "maps_58_1" or "map_search_58_1").ToArray();
        resultProfiles = profiles.Where(profile => profile.Definition.Key is
            "victory_stats_58" or "victory_stats_coop_zh" or "victory_58" or "victory_coop_zh" or "victory_two_actions_zh" or
            "freeplay_stats_58" or "freeplay_defeat_58").ToArray();
        playerLevelUp = profiles.First(p => p.Definition.Key == "player_level_up");
        maps = new MapSelection(Path.Combine(Path.GetDirectoryName(configPath)!, "map-catalog.json"));
        coop = new CoopRecognition(Path.Combine(Path.GetDirectoryName(configPath)!, "coop.json"));
        featuredInstas = FeaturedInstas.TryLoad(Path.Combine(Path.GetDirectoryName(configPath)!, "featured-instas.json"));
        mapProfiles = profiles.Where(p => p.Definition.Key is "maps" or "map_search" or "map_search_results")
            .ToDictionary(p => p.Definition.Key);
        var mapProfile = mapProfiles["maps"];
        var back = mapProfile.Controls.First(control => control.Definition.Label == "返回");
        int start = (mapProfile.Anchors.Sum(anchor => anchor.Offsets.Length) +
            mapProfile.Controls.TakeWhile(control => control != back).Sum(control => control.Offsets.Length)) * 3;
        mapBackButtons = mapProfile.Samples.Select(sample =>
            (back.Offsets, sample.AsSpan(start, back.Offsets.Length * 3).ToArray())).ToArray();
    }

    public Detection? Recognize(Bitmap bitmap)
    {
        if (Math.Abs((double)bitmap.Width / bitmap.Height / (16d / 9) - 1) > 0.02)
            return null;
        var frame = FrameFeatures.Read(bitmap);
        // A global dialog can leave the background page's anchors fully visible.
        if (Recognize(frame, bitmap, globalPopups) is { } globalPopup)
            return globalPopup;
        if (coop.ConnectionError(bitmap) is { } connectionError)
            return connectionError;
        if (ShowsDlcOffer(bitmap))
            return new Detection(null, "可下载内容特卖", [new("关闭特卖", new(215, 161, 30, 30), null)], "dlc_offer");
        if (ReadHeroUnlock(frame, bitmap) is { } reveal)
            return reveal;
        if (ShowsPlayerLevelUp(frame))
            return new Detection("battle", playerLevelUp.Name, playerLevelUp.Definition.Controls, "player_level_up");
        var match = Match(frame, bitmap, profiles);
        var popup = match is not null && GamePages.Popups.ContainsKey(match.Id) ? ReadDetection(frame, bitmap, match) : null;
        // The generic save prompt shares the green banner and button layout.
        if (popup?.PopupId == GamePopups.Overwrite.Id &&
            coop.Read(bitmap, maps) is { PopupId: "coop_abandon_confirm" } abandon)
            return abandon;
        if (GamePopups.MapConfirmation.Read(bitmap, popup) is { } mapConfirmation)
            return mapConfirmation;
        if (popup is not null)
            return popup;
        if (coop.Read(bitmap, maps) is { } multiplayer)
            return multiplayer;
        if (ShowsBattleTutorial(frame))
            return new Detection("battle", "对局教学", [
                new("弹窗正文", new(515, 510, 890, 145), null),
                new("OK", new(840, 714, 236, 88), null)
            ], "battle_tutorial");
        if (CollectionEvent.Read(bitmap, featuredInstas) is { } collection)
            return collection;
        if (MonkeyInventoryPage.Read(bitmap) is { } monkeys)
            return monkeys;
        // Portraits and scroll position can change all the large legacy anchors.
        // Confirm both the back button and the roster geometry in that case.
        foreach (var profile in heroProfiles.OrderByDescending(p => p == match?.Profile))
        {
            int backStart = profile.Anchors.Sum(a => a.Offsets.Length) * 3;
            var back = profile.Controls.Single();
            if (!profile.Samples.Any(sample =>
                {
                    int index = backStart;
                    return Distance(frame, sample, back.Offsets, ref index) <= 34;
                }))
                continue;
            if (HeroSelection.Locate(bitmap, profile.Definition.Key == "heroes_fresh") is { } controls)
                return ReadHeroes(frame, back.Definition, controls);
        }
        // The old back button is still present in 58.1, but the early artwork
        // path uses the old card positions and can report a partial grid.
        if (Recognize(frame, bitmap, currentMapProfiles) is { } currentMaps)
            return GamePages.Maps.AddDetails(bitmap, currentMaps);

        // Check the shared back button before looking for map artwork or search chrome.
        // The pointer frequently covers the search button on entry.
        if (mapBackButtons.Any(button =>
            {
                int index = 0;
                return Distance(frame, button.Sample, button.Offsets, ref index) <= 13;
            }) &&
            GamePages.Maps.ReadCards(maps, bitmap) is { } selection)
        {
            var profile = mapProfiles[selection.Screen];
            var mapDetection = new Detection("maps", "单人选图",
                [.. profile.Definition.Controls.Where(c => !GamePages.Maps.IsPlaceholder(c) &&
                    !GamePages.Maps.SearchQuery.Matches(c)), .. selection.Cards]);
            return GamePages.Maps.AddDetails(bitmap, mapDetection);
        }

        if (match is { Error: > 1 } &&
            (match.Profile.Definition.Key == "defeat" || resultProfiles.Contains(match.Profile)))
        {
            if (RecognizeShiftedResult(bitmap, match.Id, Math.Min(match.Error, match.Profile.Definition.Key == "defeat" ? 4 : 7)) is { } aligned)
                return aligned;
        }
        var detection = match is null ? null : ReadDetection(frame, bitmap, match);
        var result = detection?.Page switch
        {
            MapsPage page => page.AddDetails(bitmap, detection),
            BattlePage page => page.Read(bitmap, detection, match?.Profile.Definition),
            _ => detection ?? GamePages.Battle.Read(bitmap, null)
                ?? RecognizeShiftedResult(bitmap)
        };
        return result is { Page: BattlePage, PopupId: null } ? coop.AddBattleControls(bitmap, result) : result;
    }

    private static Color FeatureColor(byte[] frame, int x, int y)
    {
        int i = (y * FrameFeatures.Width + x) * 3;
        return Color.FromArgb(frame[i + 2], frame[i + 1], frame[i]);
    }

    private static bool ShowsDlcOffer(Bitmap image)
    {
        // Match the panel and both arms of the yellow X, independent of the
        // rotating preview, price, language and background page.
        Color Pixel(int x, int y) => image.GetPixel(x * image.Width / 1280, y * image.Height / 720);
        bool Ribbon(int x) => Pixel(x, 100) is { R: > 125, G: < 55, B: < 55 };
        bool Slate(int x, int y) => Pixel(x, y) is { R: >= 30 and < 85, G: >= 35 and < 90, B: >= 40 and < 100 };
        bool Yellow(int x, int y) => Pixel(x, y) is { R: > 200, G: > 170, B: < 85 };

        if (!Ribbon(425) || !Ribbon(850) || !Slate(200, 110) || !Slate(1000, 110) ||
            !Slate(140, 220) || !Slate(1100, 560)) return false;
        return Yellow(153, 117) && Yellow(146, 110) && Yellow(160, 110) &&
            Yellow(146, 124) && Yellow(160, 124) && Slate(153, 108) && Slate(143, 117);
    }

    private static Detection? ReadHeroUnlock(byte[] frame, Bitmap bitmap)
    {
        // The letterbox and white stripes are shared across hero portraits.
        // Sample inside the thin stripes to avoid blending with the hero's banner.
        for (int x = 4; x < 98; x += 13)
            if (!Black(x, 1) || !Black(x, 55)) return null;
        if (!WhiteStripe(67) || !WhiteStripe(178)) return null;

        // The speech panel can sit lower (Obyn) than on Gwendolin's reveal.
        // Match both edges together, leaving the localized text out of the test.
        for (int row = 45; row <= 47; row++)
        {
            int blue = 0;
            for (int x = 38; x <= 70; x++)
                if (Panel(x, row) && Panel(x, row + 5)) blue++;
            if (blue < 23) continue;
            int center = (row + 3) * Area.ReferenceHeight / FrameFeatures.Height;
            return new Detection("battle", "英雄解锁", [
                new("弹窗正文", new(720, center - 37, 590, 74), null),
                new("OK", new(1070, center - 48, 248, 96), null)
            ], "hero_unlock");
        }
        return null;

        bool WhiteStripe(int y) => bitmap.GetPixel(20 * bitmap.Width / 1280, y * bitmap.Height / 720)
            is { R: > 190, G: > 190, B: > 190 };
        bool Black(int x, int y) => Pixel(x, y) is { R: < 24, G: < 24, B: < 24 };
        bool Panel(int x, int y) => Pixel(x, y) is { R: >= 45 and < 145, G: >= 100 and < 195, B: > 168 };
        Color Pixel(int x, int y)
        {
            int i = (y * FrameFeatures.Width + x) * 3;
            return Color.FromArgb(frame[i + 2], frame[i + 1], frame[i]);
        }
    }

    private static bool ShowsBattleTutorial(byte[] frame)
    {
        // Language-independent features shared by the Auto Start, tower upgrade
        // and bloon notices. Check the battle HUD and single centered OK button.
        return (Cyan(82, 2) || Cyan(83, 1) || Cyan(84, 2))
            && Ribbon(38, 20) && Ribbon(61, 20)
            && Panel(26, 37) && Panel(73, 37) && Panel(41, 39) && Panel(58, 39)
            && Green(46, 39) && Green(53, 39);

        bool Cyan(int x, int y) => FeatureColor(frame, x, y) is { R: < 160, G: > 160, B: > 170 };
        bool Ribbon(int x, int y) => FeatureColor(frame, x, y) is { R: > 185, G: < 120, B: < 70 };
        bool Panel(int x, int y) => FeatureColor(frame, x, y) is { R: >= 55 and < 125, G: >= 105 and < 180, B: > 180 };
        bool Green(int x, int y) => FeatureColor(frame, x, y) is { R: < 150, G: > 165, B: < 65 };
    }

    private static bool ShowsPlayerLevelUp(byte[] frame)
    {
        // The rays and sparkles rotate behind the badge. The level number and
        // ribbon text also vary, so sample the star tip and both solid ribbon ends.
        return HasColor(LevelStarTip, (r, g, b) => r >= 205 && g >= 160 && b <= 100)
            && HasColor(LevelRibbonLeft, IsRibbon)
            && HasColor(LevelRibbonRight, IsRibbon)
            && HasColor(LevelBackdropLeft, IsBackdrop)
            && HasColor(LevelBackdropRight, IsBackdrop);

        bool HasColor(int[] offsets, Func<int, int, int, bool> matches) =>
            offsets.Count(i => matches(frame[i + 2], frame[i + 1], frame[i])) * 3 >= offsets.Length * 2;

        static bool IsRibbon(int red, int green, int blue) =>
            red >= 195 && red - green >= 95 && green - blue >= 30;

        static bool IsBackdrop(int red, int green, int blue) =>
            blue - red >= 15 && red - green >= 3 && blue <= 100;
    }

    private Detection? Recognize(byte[] frame, Bitmap bitmap, Profile[] candidates) =>
        Match(frame, bitmap, candidates) is { } match ? ReadDetection(frame, bitmap, match) : null;

    private Detection? RecognizeShiftedResult(Bitmap bitmap, string? requiredId = null, double limit = 7)
    {
        // Re-sample the original grid in nearby positions and report the controls
        // in the actual frame. A larger error here could turn an unrelated dialog
        // into a result after trying many offsets.
        Candidate? best = null;
        byte[]? bestFrame = null;
        int bestX = 0, bestY = 0;
        ReadOnlySpan<int> offsets = [0, -6, 6, -11, 11];
        var candidates = requiredId is null ? resultProfiles :
            resultProfiles.Where(profile => profile.Definition.Screen == requiredId).ToArray();
        foreach (int y in offsets)
        foreach (int x in offsets)
        {
            if (x == 0 && y == 0)
                continue;
            var shift = new Point((int)Math.Round(x * bitmap.Width / (double)Area.ReferenceWidth),
                (int)Math.Round(y * bitmap.Height / (double)Area.ReferenceHeight));
            var frame = FrameFeatures.Read(bitmap, pixelOffset: shift);
            var candidate = Match(frame, bitmap, candidates);
            if (candidate is null || candidate.Error > limit || candidate.Error >= (best?.Error ?? double.MaxValue))
                continue;
            (best, bestFrame, bestX, bestY) = (candidate, frame, x, y);
        }
        if (best is null || bestFrame is null)
            return null;
        var result = ReadDetection(bestFrame, bitmap, best);
        return result with
        {
            Controls = result.Controls.Select(control => control with
            {
                Bounds = control.Bounds with { X = control.Bounds.X + bestX, Y = control.Bounds.Y + bestY }
            }).ToArray()
        };
    }

    private Candidate? Match(byte[] frame, Bitmap bitmap, Profile[] candidates)
    {
        var bestByScreen = new Dictionary<string, Candidate>(StringComparer.Ordinal);
        foreach (var profile in candidates)
        {
            var page = GamePages.Find(profile.Definition.Screen);
            if (page?.MatchesProfile(profile.Definition, frame, bitmap) == false)
                continue;
            byte[]? nearest = null;
            double lowest = double.MaxValue;
            foreach (var sample in profile.Samples)
            {
                int index = 0;
                double total = 0, worst = 0;
                foreach (var anchor in profile.Anchors)
                {
                    var error = Distance(frame, sample, anchor.Offsets, ref index);
                    total += error;
                    worst = Math.Max(worst, error);
                }
                if (worst > Math.Max(19, profile.Definition.Limit * 1.75))
                    continue;
                var cost = total / profile.Anchors.Length * 0.75 + worst * 0.25;
                if (cost < lowest)
                {
                    lowest = cost;
                    nearest = sample;
                }
            }
            if (nearest is null || lowest > profile.Definition.Limit)
                continue;
            if (page is MapsPage mapsPage && mapsPage.NeedsSearchButton(profile.Definition) && !ShowsMapSearchButton(frame, profile, nearest))
                continue;
            var candidate = new Candidate(profile, nearest, lowest, lowest + profile.Definition.Bias);
            if (!bestByScreen.TryGetValue(candidate.Id, out var old) ||
                (candidate.Fallback, candidate.Score).CompareTo((old.Fallback, old.Score)) < 0)
                bestByScreen[candidate.Id] = candidate;
        }

        var ranking = bestByScreen.Values.OrderBy(c => c.Fallback).ThenBy(c => c.Score).Take(2).ToArray();
        if (ranking.Length == 0)
            return null;
        var best = ranking[0];
        if (ranking.Length == 2 && ranking[1].Fallback == best.Fallback &&
            ranking[1].Score - best.Score < 1.3 && best.Error > 1.0)
            return null;
        return best;
    }

    private Detection ReadDetection(byte[] frame, Bitmap bitmap, Candidate best)
    {
        int controlIndex = best.Profile.Anchors.Sum(a => a.Offsets.Length) * 3;
        var visible = new List<VisualControl>();
        var modes = best.Profile.Definition.Modes;
        var pauseSettings = (GamePages.Find(best.Id) as PausePage)?.ReadSettings(bitmap);
        foreach (var control in best.Profile.Controls)
        {
            var error = Distance(frame, best.Sample, control.Offsets, ref controlIndex);
            if (pauseSettings?.TryGetValue(control.Definition.Label, out var state) == true)
            {
                if (state is not null || error <= 34)
                    visible.Add(control.Definition with { State = state });
                continue;
            }
            if (modes?.ContainsKey(control.Definition.Label) == true)
                continue;
            if (modes is not null && control.Definition.Label == "标准")
                visible.Add(control.Definition with { State = "已解锁" });
            else if (error <= 34 &&
                (best.Id != "maps" || !GamePages.Maps.IsPlaceholder(control.Definition)))
                visible.Add(control.Definition);
        }
        if (best.Id == "home" && CollectionEvent.HomeIcon(bitmap) is { } gift)
            visible.Add(gift);
        if (best.Id == "home" && LocateRaceIcon(bitmap, frame) is { } race)
            visible.Add(race);
        if (best.Profile.Definition.Key == "race_victory")
            RaceTimes.Append(bitmap, visible);
        if (controlProfiles.TryGetValue(best.Id, out var groups))
        {
            foreach (var variants in groups)
            {
                if (Match(frame, bitmap, variants) is not { } match)
                    continue;
                var control = match.Profile.Controls.Single().Definition;
                // Optional templates can supplement buttons already present on the page.
                if (best.Id is "maps" or "home" && visible.Any(c => c.Label == control.Label))
                    continue;
                // Free race retries occupy the normal four-button menu's restart slot.
                if (best.Id == "pause" && control.Label == "再比一次")
                    visible.RemoveAll(c => c.Label == "重新开始");
                visible.Add(control);
            }
        }
        if (best.Id == "home" && visible.All(c => c.Label != "进行多人游戏") && coop.HasEntry(bitmap))
            visible.Add(new("进行多人游戏", new(1080, 866, 208, 190), null));
        if (GamePages.Find(best.Id) is RewardPage reward)
            return reward.Read(bitmap, best.Profile.Name, visible);
        if (best.Id == "heroes" && HeroSelection.Locate(bitmap, best.Profile.Definition.Key == "heroes_fresh") is { } heroes)
            return ReadHeroes(frame, visible.FirstOrDefault(), heroes);
        if (GamePages.Find(best.Id) is ModePage modePage)
            visible.AddRange(modePage.ReadModes(bitmap, best.Profile.Definition));
        if (GamePages.Find(best.Id) is MapsPage pageForCards &&
            pageForCards.ReadCards(maps, bitmap, best.Profile.Definition) is { } selection)
        {
            visible.RemoveAll(control => control.Label is "关闭搜索" || pageForCards.SearchQuery.Matches(control) ||
                (best.Profile.Definition.Key.StartsWith("map_search", StringComparison.Ordinal) && control.Label == "新手"));
            return new Detection("maps", "单人选图",
                [.. visible, .. selection.Cards]);
        }
        if (GamePages.Popups.TryGetValue(best.Id, out var popup))
        {
            var owners = GamePages.All.Where(page => page.Popups.Contains(popup)).ToArray();
            var owner = owners.Length == 1 ? owners[0].Id : best.Profile.Definition.Owner;
            return new Detection(owner, best.Profile.Name, visible.ToArray(), popup.Id);
        }
        return new Detection(best.Id, best.Profile.Name, visible.ToArray());
    }

    private VisualControl? LocateRaceIcon(Bitmap bitmap, byte[] frame)
    {
        const int slotPitch = 142;
        var control = raceIcon.Controls.Single().Definition;
        var offsets = raceIcon.Anchors.Single().Offsets;
        // The event slots are spaced by a fractional number of feature rows.
        byte[][] frames = [frame, FrameFeatures.Read(bitmap, -6), FrameFeatures.Read(bitmap, 6)];
        double best = raceIcon.Definition.Limit;
        VisualControl? match = null;
        for (int y = control.Bounds.Y % slotPitch; y + control.Bounds.H <= Area.ReferenceHeight; y += slotPitch)
        {
            int row = (int)Math.Round((y - control.Bounds.Y) * (double)FrameFeatures.Height / Area.ReferenceHeight);
            int shift = row * FrameFeatures.Width * 3;
            foreach (var candidate in frames)
            foreach (var sample in raceIcon.Samples)
            {
                int index = 0;
                double distance = Distance(candidate, sample, offsets, ref index, shift);
                if (distance < best)
                {
                    best = distance;
                    match = control with { Bounds = control.Bounds with { Y = y } };
                }
            }
        }
        return match;
    }

    private Detection ReadHeroes(byte[] frame, VisualControl? back, VisualControl[] controls)
    {
        var visible = controls.ToList();
        if (back is not null)
            visible.Add(back);
        string? id = null;
        var highlighted = controls.Where(c => c.State is "预览" or "锁定预览" or "预览锁态未知").ToArray();
        if (highlighted is [var card])
        {
            id = HeroCard.Ids[card.Label];
        }
        else if (highlighted.Length == 0)
        {
            var matches = heroTitles.Where(entry =>
            {
                int index = 0;
                return Distance(frame, entry.Value, HeroNameOffsets, ref index) < 6;
            }).Take(2).ToArray();
            if (matches is [var title])
                id = title.Key;
        }
        if (id is not null)
            visible.Add(new VisualControl("预览英雄", HeroName, id));
        return new Detection("heroes", "英雄选择", visible.ToArray());
    }

    private static bool ShowsMapSearchButton(byte[] frame, Profile profile, byte[] sample)
    {
        int index = profile.Anchors.Sum(anchor => anchor.Offsets.Length) * 3;
        foreach (var control in profile.Controls)
        {
            if (control.Definition.Label == "搜索")
                return Distance(frame, sample, control.Offsets, ref index) <= 24;
            index += control.Offsets.Length * 3;
        }
        return false;
    }

    private record Candidate(Profile Profile, byte[] Sample, double Error, double Score)
    {
        public string Id => Profile.Definition.Screen;
        public bool Fallback => Profile.Definition.Fallback;
    }

    private static double Distance(byte[] frame, byte[] sample, int[] offsets, ref int index, int shift = 0)
    {
        int total = 0;
        foreach (int offset in offsets)
        {
            int pixel = offset + shift;
            total += Math.Min(90, Math.Abs(frame[pixel] - sample[index++]));
            total += Math.Min(90, Math.Abs(frame[pixel + 1] - sample[index++]));
            total += Math.Min(90, Math.Abs(frame[pixel + 2] - sample[index++]));
        }
        return (double)total / (offsets.Length * 3);
    }

    internal static ProfileDefinition[] ReadDefinitions(byte[] json)
    {
        var definitions = JsonSerializer.Deserialize<ProfileDefinition[]>(json,
            JsonSerializerOptions.Web) ?? throw new InvalidDataException("识别配置为空。");
        if (definitions.Select(d => d.Key).Distinct().Count() != definitions.Length)
            throw new InvalidDataException("识别配置包含重复样本组。");
        foreach (var definition in definitions)
        {
            if (definition.ControlOnly && definition.Controls.Length != 1)
                throw new InvalidDataException($"独立控件模板必须定义一个控件：{definition.Key}");
            if (definition.Anchors.Length == 0 || definition.Anchors.Concat(definition.Controls.Select(c => c.Bounds))
                .Any(a => a.X < 0 || a.Y < 0 || a.W < 1 || a.H < 1 ||
                    a.X + a.W > Area.ReferenceWidth || a.Y + a.H > Area.ReferenceHeight))
                throw new InvalidDataException($"识别区域无效：{definition.Key}");
            if (definition.Modes is { } modes && modes.Any(mode =>
                !definition.Controls.Any(control => control.Label == mode.Key) ||
                !ModeSelection.IndicatorsFit(mode.Value)))
                throw new InvalidDataException($"玩法状态识别区域无效：{definition.Key}");
        }
        return definitions;
    }

    private static IEnumerable<int[]> Regions(ProfileDefinition definition) =>
        definition.Anchors.Concat(definition.Controls.Select(c => c.Bounds)).Select(area => area.Offsets());

    internal static byte[][][] ReadModel(byte[] config, ProfileDefinition[] definitions, string modelPath)
    {
        using var input = new BinaryReader(new GZipStream(File.OpenRead(modelPath), CompressionMode.Decompress));
        if (input.ReadInt32() != Magic || !input.ReadBytes(32).SequenceEqual(SHA256.HashData(config)) ||
            input.ReadInt32() != definitions.Length)
            throw new InvalidDataException("识别配置与特征库版本不一致。");

        var samples = new byte[definitions.Length][][];
        for (int i = 0; i < definitions.Length; i++)
        {
            var definition = definitions[i];
            if (input.ReadString() != definition.Key)
                throw new InvalidDataException($"特征库缺少 {definition.Key}。");
            int count = input.ReadInt32();
            if (count is < 1 or > 500)
                throw new InvalidDataException($"样本数无效：{definition.Key}");
            int length = Regions(definition).Sum(region => region.Length) * 3;
            samples[i] = Enumerable.Range(0, count).Select(_ => input.ReadBytes(length)).ToArray();
            if (samples[i].Any(sample => sample.Length != length))
                throw new InvalidDataException("特征库文件不完整。");
        }
        if (input.BaseStream.ReadByte() != -1)
            throw new InvalidDataException("特征库文件与配置不一致。");
        return samples;
    }

    internal static bool IsImage(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".bmp";

    public static void Build(string configPath, string directory, string output, string? baseModel = null,
        string? baseConfigPath = null)
    {
        var config = File.ReadAllBytes(configPath);
        var definitions = ReadDefinitions(config);
        var files = Directory.GetFiles(directory).Where(IsImage)
            .ToLookup(path => Path.GetFileName(path).Split('.')[0]);
        var previous = new Dictionary<string, byte[][]>(StringComparer.Ordinal);
        if (baseModel is not null)
        {
            var baseConfig = baseConfigPath is null ? config : File.ReadAllBytes(baseConfigPath);
            var baseDefinitions = baseConfigPath is null ? definitions : ReadDefinitions(baseConfig);
            var baseSamples = ReadModel(baseConfig, baseDefinitions, baseModel);
            var current = definitions.ToDictionary(d => d.Key, StringComparer.Ordinal);
            for (int i = 0; i < baseDefinitions.Length; i++)
            {
                var old = baseDefinitions[i];
                if (current.TryGetValue(old.Key, out var definition) && old.Anchors
                    .Concat(old.Controls.Select(c => c.Bounds))
                    .SequenceEqual(definition.Anchors.Concat(definition.Controls.Select(c => c.Bounds))))
                    previous.Add(old.Key, baseSamples[i]);
            }
        }
        var missing = definitions.Where(d => !files.Contains(d.Key) && !previous.ContainsKey(d.Key))
            .Select(d => d.Key).ToArray();
        if (missing.Length > 0)
            throw new InvalidDataException($"缺少截图：{string.Join(", ", missing)}");
        var keys = definitions.Select(definition => definition.Key).ToHashSet();
        var unknown = files.Select(group => group.Key).Where(key => !keys.Contains(key)).ToArray();
        if (baseModel is not null && unknown.Length > 0)
            throw new InvalidDataException($"未知样本组：{string.Join(", ", unknown)}");
        string temporary = Path.GetFullPath(output) + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var writer = new BinaryWriter(new GZipStream(File.Create(temporary), CompressionLevel.SmallestSize)))
            {
                writer.Write(Magic);
                writer.Write(SHA256.HashData(config));
                writer.Write(definitions.Length);
                for (int i = 0; i < definitions.Length; i++)
                {
                    var definition = definitions[i];
                    var offsets = Regions(definition).SelectMany(region => region).ToArray();
                    var samples = new List<byte[]>(previous.GetValueOrDefault(definition.Key) ?? []);
                    foreach (string path in files[definition.Key].Order(StringComparer.Ordinal))
                    {
                        using var source = new Bitmap(path);
                        using var bitmap = source.Clone(new Rectangle(0, 0, source.Width, source.Height),
                            PixelFormat.Format32bppRgb);
                        byte[] frame = FrameFeatures.Read(bitmap);
                        var sample = new byte[offsets.Length * 3];
                        for (int j = 0; j < offsets.Length; j++)
                            frame.AsSpan(offsets[j], 3).CopyTo(sample.AsSpan(3 * j, 3));
                        if (!samples.Any(existing => existing.AsSpan().SequenceEqual(sample)))
                            samples.Add(sample);
                    }
                    if (samples.Count > 500)
                        throw new InvalidDataException($"样本数无效：{definition.Key}");
                    writer.Write(definition.Key);
                    writer.Write(samples.Count);
                    foreach (var sample in samples)
                        writer.Write(sample);
                }
            }
            File.Move(temporary, output, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
