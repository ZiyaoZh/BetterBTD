using System.Globalization;
using System.Windows;
using System.Windows.Media;
using BetterBTD.Core.ScriptExecution;
using System.Windows.Media.Imaging;
using System.Collections.Concurrent;

namespace BetterBTD.Views.Windows.Overlay;

internal sealed record DeploymentMarker(DeploymentTower Tower, DeploymentObject? Object,
    DeploymentStep? Active, bool Upcoming)
{
    public static IEnumerable<DeploymentMarker> Build(DeploymentPlan plan, DeploymentSnapshot? snapshot)
    {
        if (snapshot != null && snapshot.PlanRevision != plan.PlanRevision) yield break;
        var objects = snapshot?.Objects.ToDictionary(o => o.BindingId, StringComparer.OrdinalIgnoreCase);
        var occupied = new HashSet<(double, double)>();
        foreach (var tower in plan.Towers)
        {
            var obj = objects?.GetValueOrDefault(tower.BindingId);
            var active = snapshot?.Current?.BindingId == tower.BindingId ? snapshot.Current : null;
            var upcoming = snapshot?.Next?.BindingId == tower.BindingId;
            if (obj?.Status == "Sold" || (tower.SellIndex is int end && snapshot != null && (snapshot.Current?.Index ?? int.MaxValue) > end)) continue;
            if (!occupied.Add((tower.X, tower.Y)) && active == null) continue;
            if (obj?.Status is ("Placed" or "Assumed") && active == null && !upcoming) continue;
            yield return new(tower, obj, active, upcoming);
        }
    }
}

internal sealed class DeploymentOverlayElement(Guid id, DeploymentMarker[] markers, int width, int height)
    : MaskOverlayElement(id)
{
    private static readonly Dictionary<string, string> Artwork = typeof(DeploymentOverlayElement).Assembly
        .GetManifestResourceNames()
        .Where(name => name.StartsWith("Deployment.", StringComparison.Ordinal) && name.EndsWith(".webp", StringComparison.Ordinal))
        .ToDictionary(name => name["Deployment.".Length..^5], StringComparer.OrdinalIgnoreCase);

    private static readonly ConcurrentDictionary<string, BitmapSource> Images = new();
    private static readonly Typeface Numbers = new(new FontFamily("Segoe UI"), FontStyles.Normal,
        FontWeights.Bold, FontStretches.Normal);

    internal static BitmapSource TowerImage(string iconKey)
    {
        var name = iconKey.Replace("Tower:", "000-", StringComparison.OrdinalIgnoreCase)
            .Replace("Hero:", "HeroIcon", StringComparison.OrdinalIgnoreCase);
        if (name.Equals("000-WizardMonkey", StringComparison.OrdinalIgnoreCase)) name = "000-Wizard";
        if (name.Equals("HeroIconDan", StringComparison.OrdinalIgnoreCase)) name = "HeroIconDanDMonke";
        return Image(Artwork.ContainsKey(name) ? name : "PatchNotesMonkeyIcon");
    }

    private static BitmapSource Image(string name) => Images.GetOrAdd(Artwork[name], static resource =>
    {
        using var stream = typeof(DeploymentOverlayElement).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidDataException($"Missing deployment image: {resource}");
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        using var source = OpenCvSharp.Cv2.ImDecode(bytes.ToArray(), OpenCvSharp.ImreadModes.Unchanged);
        using var thumbnail = new OpenCvSharp.Mat();
        var scale = 128d / Math.Max(source.Width, source.Height);
        OpenCvSharp.Cv2.Resize(source, thumbnail, default, scale, scale, OpenCvSharp.InterpolationFlags.Area);
        var stride = (int)thumbnail.Step();
        var bitmap = BitmapSource.Create(thumbnail.Width, thumbnail.Height, 96, 96, PixelFormats.Bgra32,
            null, thumbnail.Data, stride * thumbnail.Height, stride);
        bitmap.Freeze();
        return bitmap;
    });

    private static void DrawIcon(DrawingContext dc, BitmapSource icon, Point center, double size)
    {
        var scale = size / Math.Max(icon.PixelWidth, icon.PixelHeight);
        var width = icon.PixelWidth * scale;
        var height = icon.PixelHeight * scale;
        dc.DrawImage(icon, new Rect(center.X - width / 2, center.Y - height / 2, width, height));
    }

    private Point?[]? _badges;

    public bool Matches(DeploymentMarker[] next, int clientWidth, int clientHeight) =>
        width == clientWidth && height == clientHeight && markers.SequenceEqual(next);

    private const double BadgeScale = 1.35;
    private const double HalfSize = 56;
    private const double TargetClearance = 24;
    private static readonly Vector[] Candidates = (
        from y in Enumerable.Range(-77, 155)
        from x in Enumerable.Range(-137, 275)
        where Math.Max(Math.Abs(x), Math.Abs(y)) < 20 || (x % 2 == 0 && y % 2 == 0)
        let offset = new Vector(x * 14, y * 14)
        where Math.Max(Math.Abs(offset.X), Math.Abs(offset.Y)) >= HalfSize + TargetClearance
        orderby offset.LengthSquared
        select offset).ToArray();

    internal static Rect BadgeBounds(Point point) =>
        new(point.X - HalfSize, point.Y - HalfSize, HalfSize * 2, HalfSize * 2);

    // Prefer short leaders, then detour around other targets, badges and leaders.
    // Candidates are distance-ordered so a clear nearby position ends the search early.
    internal static Point?[] Layout(Point[] targets)
    {
        var result = new Point?[targets.Length];
        for (var i = 0; i < targets.Length; i++) Place(i);
        // Re-evaluate crowded clusters with all neighbors present, freeing awkward early choices.
        for (var i = 0; i < targets.Length; i++)
            if (result[i] is { } end && (end - targets[i]).LengthSquared > 120 * 120) Place(i);
        // Swapping crossed endpoints shortens their combined length without moving any badge slot.
        for (var i = 0; i < targets.Length; i++)
        for (var j = i + 1; j < targets.Length; j++)
        {
            if (result[i] is not { } a || result[j] is not { } b) continue;
            if (Straddles(targets[i], a, targets[j], b) && Straddles(targets[j], b, targets[i], a))
                (result[i], result[j]) = (b, a);
        }
        return result;

        void Place(int i)
        {
            var start = targets[i];
            result[i] = null;
            var best = double.PositiveInfinity;
            foreach (var offset in Candidates)
            {
                if (offset.LengthSquared >= best * best) break;
                var p = start + offset;
                if (p.X is < 60 or > 1860 || p.Y is < 60 or > 1020) continue;
                var bounds = BadgeBounds(p);
                var safe = Rect.Inflate(bounds, TargetClearance, TargetClearance);
                var score = offset.Length;
                for (var j = 0; j < targets.Length && score < best; j++)
                {
                    var other = targets[j];
                    if (safe.Contains(other))
                    {
                        score = double.PositiveInfinity;
                        break;
                    }
                    if (i != j && DistanceSquared(other, start, p) < 16 * 16) score += 55;
                    if (result[j] is not { } end) continue;
                    if (bounds.IntersectsWith(BadgeBounds(end)))
                    {
                        score = double.PositiveInfinity;
                        break;
                    }
                    if (DistanceSquared(end, start, p) < HalfSize * HalfSize ||
                        DistanceSquared(p, other, end) < HalfSize * HalfSize) score += 115;
                    if (Straddles(start, p, other, end) && Straddles(other, end, start, p)) score += 110;
                }
                if (score >= best) continue;
                best = score;
                result[i] = p;
            }
        }

        static bool Straddles(Point a, Point b, Point c, Point d) =>
            Vector.CrossProduct(b - a, c - a) * Vector.CrossProduct(b - a, d - a) < 0;

        static double DistanceSquared(Point point, Point a, Point b)
        {
            var line = b - a;
            var fraction = Math.Clamp(Vector.Multiply(point - a, line) / line.LengthSquared, 0, 1);
            return (point - (a + line * fraction)).LengthSquared;
        }
    }

    // Render only the guide. Never include the game frame, desktop or other mask elements.
    internal Task<byte[]> RenderPngAsync()
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(1920d / width, 1080d / height));
            Draw(dc, new DpiScale(1, 1));
            dc.Pop();
        }

        var bitmap = new RenderTargetBitmap(1920, 1080, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return Task.Run(() =>
        {
            using var stream = new MemoryStream();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            encoder.Save(stream);
            return stream.ToArray();
        });
    }

    public override void Draw(DrawingContext dc, DpiScale dpi)
    {
        dc.PushTransform(new ScaleTransform(width / 1920d, height / 1080d));
        var ink = new SolidColorBrush(Color.FromRgb(16, 26, 45));
        var face = new LinearGradientBrush(Colors.White, Color.FromRgb(170, 203, 232), 90);
        void Number(string value, Point p, double size, Brush color)
        {
            var text = new FormattedText(value, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                Numbers, size, color, dpi.PixelsPerDip);
            dc.DrawText(text, p - new Vector(text.Width / 2, text.Height / 2));
        }

        var ordered = markers.OrderByDescending(m => m.Active != null).ThenByDescending(m => m.Upcoming).ToArray();
        var targets = ordered.Select(m => new Point(m.Object?.X ?? m.Tower.X, m.Object?.Y ?? m.Tower.Y)).ToArray();
        var badges = _badges ??= Layout(targets);
        // Draw every leader below the icons so a long line never obscures a route.
        for (var i = ordered.Length - 1; i >= 0; i--)
        {
            if (badges[i] is not { } end) continue;
            dc.DrawLine(new Pen(ink, 5), targets[i], end);
            dc.DrawLine(new Pen(Accent(ordered[i]), 2.5), targets[i], end);
        }

        static Brush Accent(DeploymentMarker marker) =>
            marker.Object?.Status == "Yielded" ? Brushes.DeepSkyBlue : marker.Active != null ? Brushes.Gold :
                marker.Upcoming ? Brushes.Aquamarine : Brushes.White;

        for (var i = ordered.Length - 1; i >= 0; i--)
        {
            var (tower, obj, active, upcoming) = ordered[i];
            var yielded = obj?.Status == "Yielded";
            var accent = Accent(ordered[i]);
            var center = targets[i];
            var pen = new Pen(accent, active != null ? 3 : 2);
            var radius = active != null ? 19d : 12d;
            for (var j = 0; j < targets.Length; j++)
                if (j != i) radius = Math.Clamp((targets[j] - center).Length / 2 - 3, 5, radius);
            dc.DrawEllipse(null, new Pen(ink, pen.Thickness + 3), center, radius, radius);
            dc.DrawEllipse(null, pen, center, radius, radius);
            var tick = Math.Min(radius * .6, 8);
            dc.DrawLine(pen, center + new Vector(-tick, 0), center + new Vector(tick, 0));
            dc.DrawLine(pen, center + new Vector(0, -tick), center + new Vector(0, tick));

            if (badges[i] is not { } badge) continue;
            dc.PushTransform(new ScaleTransform(BadgeScale, BadgeScale, badge.X, badge.Y));
            dc.PushOpacity(active != null ? 1 : upcoming || yielded ? .96 : .88);
            dc.DrawEllipse(face, new Pen(ink, 5), badge, 28, 28);
            dc.DrawEllipse(null, pen, badge, 27, 27);
            DrawIcon(dc, TowerImage(tower.IconKey), badge + new Vector(0, -4), 49);

            var order = badge + new Vector(-23, -22);
            dc.DrawEllipse(accent, new Pen(ink, 2), order, 14, 14);
            Number(tower.Order.ToString(CultureInfo.InvariantCulture), order, tower.Order < 100 ? 17 : 12, ink);

            var status = badge + new Vector(23, -22);
            if (yielded || active?.Command == "SellMonkey")
            {
                dc.DrawEllipse(accent, new Pen(ink, 2), status, 15, 15);
                DrawIcon(dc, Image(yielded ? "Coop2PlayerIcon" : "CoinIcon"), status, 26);
            }
            else if (active?.Command is "PlaceMonkey" or "UpgradeMonkey" || active == null && upcoming)
            {
                dc.DrawEllipse(accent, new Pen(ink, 2), status, 13, 13);
                Number(active == null ? "›" : active.Command == "UpgradeMonkey" ? "↑" : "+", status, 21, ink);
            }

            if (tower.FinalLevels is { } route)
            {
                var levels = route.ToDisplayString();
                if (!yielded && obj?.Status is ("Placed" or "Assumed"))
                {
                    var actual = obj.ObservedLevels ?? obj.ExpectedLevels;
                    var prefix = obj.ObservedLevels == null ? "≈" : "✓";
                    if (active?.After is { } target) levels = target.ToDisplayString();
                    else if (actual != null) levels = prefix + actual.Value.ToDisplayString();
                }
                dc.DrawRoundedRectangle(ink, new Pen(accent, 1.5),
                    new Rect(badge.X - 30, badge.Y + 16, 60, 24), 10, 10);
                Number(levels, badge + new Vector(0, 27), 18, accent);
            }
            dc.Pop();
            dc.Pop();
        }
        dc.Pop();
    }
}
