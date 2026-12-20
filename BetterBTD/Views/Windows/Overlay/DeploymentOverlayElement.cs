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
            if (obj?.Status == "Placed" && active == null && !upcoming) continue;
            yield return new(tower, obj, active, upcoming);
        }
    }
}

internal sealed class DeploymentOverlayElement(Guid id, DeploymentMarker[] markers, int width, int height)
    : MaskOverlayElement(id)
{
    // Microsoft Fluent Emoji, MIT. Keep the stable public icon keys independent of filenames.
    private static readonly Dictionary<string, string> Artwork = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Tower:DartMonkey"] = "bullseye_3d",
        ["Tower:BoomerangMonkey"] = "boomerang_3d",
        ["Tower:BombShooter"] = "bomb_3d",
        ["Tower:TackShooter"] = "pushpin_3d",
        ["Tower:IceMonkey"] = "ice_3d",
        ["Tower:GlueGunner"] = "honey_pot_3d",
        ["Tower:Desperado"] = "cowboy_hat_face_3d",
        ["Tower:SniperMonkey"] = "telescope_3d",
        ["Tower:MonkeySub"] = "diving_mask_3d",
        ["Tower:MonkeyBuccaneer"] = "pirate_flag_3d",
        ["Tower:MonkeyAce"] = "airplane_3d",
        ["Tower:HeliPilot"] = "helicopter_3d",
        ["Tower:MortarMonkey"] = "rocket_3d",
        ["Tower:DartlingGunner"] = "water_pistol_3d",
        ["Tower:WizardMonkey"] = "magic_wand_3d",
        ["Tower:SuperMonkey"] = "high_voltage_3d",
        ["Tower:NinjaMonkey"] = "ninja_3d_default",
        ["Tower:Alchemist"] = "test_tube_3d",
        ["Tower:Druid"] = "herb_3d",
        ["Tower:MerMonkey"] = "trident_emblem_3d",
        ["Tower:Skywarden"] = "eagle_3d",
        ["Tower:BananaFarm"] = "banana_3d",
        ["Tower:SpikeFactory"] = "factory_3d",
        ["Tower:MonkeyVillage"] = "hut_3d",
        ["Tower:EngineerMonkey"] = "hammer_and_wrench_3d",
        ["Tower:BeastHandler"] = "paw_prints_3d",
        ["Tower:Bloonscrapper"] = "magnet_3d",
        ["Hero:Quincy"] = "bow_and_arrow_3d",
        ["Hero:Gwendolin"] = "fire_3d",
        ["Hero:StrikerJones"] = "military_helmet_3d",
        ["Hero:ObynGreenfoot"] = "evergreen_tree_3d",
        ["Hero:Rosalia"] = "gear_3d",
        ["Hero:CaptainChurchill"] = "shield_3d",
        ["Hero:Benjamin"] = "laptop_3d",
        ["Hero:PatFusty"] = "gorilla_3d",
        ["Hero:Ezili"] = "crystal_ball_3d",
        ["Hero:Adora"] = "sun_3d",
        ["Hero:Etienne"] = "flying_saucer_3d",
        ["Hero:Sauda"] = "crossed_swords_3d",
        ["Hero:AdmiralBrickell"] = "anchor_3d",
        ["Hero:Psi"] = "brain_3d",
        ["Hero:Geraldo"] = "backpack_3d",
        ["Hero:Corvus"] = "bat_3d",
        ["Hero:Silas"] = "snowflake_3d",
        ["Hero:Dan"] = "boxing_glove_3d",
    };

    private static readonly ConcurrentDictionary<string, BitmapSource> Images = new();
    private static readonly Typeface Numbers = new(new FontFamily("Segoe UI"), FontStyles.Normal,
        FontWeights.Bold, FontStretches.Normal);

    internal static BitmapSource TowerImage(string iconKey) =>
        Image(Artwork.GetValueOrDefault(iconKey, "monkey_face_3d"));

    private static BitmapSource Image(string name) => Images.GetOrAdd(name, static key =>
    {
        using var stream = typeof(DeploymentOverlayElement).Assembly.GetManifestResourceStream($"Deployment.{key}.png")
            ?? throw new InvalidDataException($"Missing deployment image: {key}");
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = stream;
        bitmap.DecodePixelWidth = 96;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    });

    internal static Point BadgePosition(Point target, IReadOnlyList<Point> targets, List<Rect> occupied)
    {
        // Reserve the exact click points first. Only the badges may move.
        ReadOnlySpan<Vector> offsets = [new(0, -68), new(0, 68), new(84, 0), new(-84, 0),
            new(84, -68), new(-84, -68), new(84, 68), new(-84, 68)];
        var best = default(Point);
        var minHits = int.MaxValue;
        foreach (var offset in offsets)
        {
            var p = new Point(Math.Clamp(target.X + offset.X, 48, 1872), Math.Clamp(target.Y + offset.Y, 44, 1036));
            var bounds = new Rect(p.X - 42, p.Y - 40, 84, 80);
            var hits = targets.Count(t => bounds.Contains(t)) * 10 + occupied.Count(r => r.IntersectsWith(bounds));
            if (hits >= minHits) continue;
            (best, minHits) = (p, hits);
            if (hits == 0) break;
        }
        occupied.Add(new Rect(best.X - 41, best.Y - 39, 82, 78));
        return best;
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
        var occupied = new List<Rect>();
        var badges = targets.Select(t => BadgePosition(t, targets, occupied)).ToArray();
        for (var i = ordered.Length - 1; i >= 0; i--)
        {
            var (tower, obj, active, upcoming) = ordered[i];
            var yielded = obj?.Status == "Yielded";
            var accent = yielded ? Brushes.DeepSkyBlue : active != null ? Brushes.Gold :
                upcoming ? Brushes.Aquamarine : Brushes.White;
            var center = targets[i];
            var badge = badges[i];
            var pen = new Pen(accent, active != null ? 3 : 2);
            dc.PushOpacity(active != null ? 1 : upcoming || yielded ? .94 : .78);
            dc.DrawLine(new Pen(ink, 4), center, badge);
            dc.DrawLine(new Pen(accent, 2), center, badge);
            dc.DrawEllipse(face, new Pen(ink, 5), badge, 28, 28);
            dc.DrawEllipse(null, pen, badge, 27, 27);
            dc.DrawImage(TowerImage(tower.IconKey), new Rect(badge.X - 22, badge.Y - 23, 44, 44));

            var order = badge + new Vector(-23, -22);
            dc.DrawEllipse(accent, new Pen(ink, 2), order, 14, 14);
            Number(tower.Order.ToString(CultureInfo.InvariantCulture), order, tower.Order < 100 ? 17 : 12, ink);

            var status = badge + new Vector(23, -22);
            if (yielded || active?.Command == "SellMonkey")
            {
                dc.DrawEllipse(accent, new Pen(ink, 2), status, 15, 15);
                dc.DrawImage(Image(yielded ? "busts_in_silhouette_3d" : "money_bag_3d"),
                    new Rect(status.X - 13, status.Y - 13, 26, 26));
            }
            else if (active?.Command is "PlaceMonkey" or "UpgradeMonkey" || active == null && upcoming)
            {
                dc.DrawEllipse(accent, new Pen(ink, 2), status, 13, 13);
                Number(active == null ? "›" : active.Command == "UpgradeMonkey" ? "↑" : "+", status, 21, ink);
            }

            if (tower.FinalLevels is { } route)
            {
                var levels = route.ToDisplayString();
                if (!yielded && obj?.Status == "Placed")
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

            var radius = active != null ? 19 : 12;
            dc.DrawEllipse(null, new Pen(ink, pen.Thickness + 3), center, radius, radius);
            dc.DrawEllipse(null, pen, center, radius, radius);
            dc.DrawLine(pen, center + new Vector(-7, 0), center + new Vector(7, 0));
            dc.DrawLine(pen, center + new Vector(0, -7), center + new Vector(0, 7));
        }
        dc.Pop();
    }
}
