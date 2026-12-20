using System.Globalization;
using System.Windows;
using System.Windows.Media;
using BetterBTD.Core.ScriptExecution;
using BetterBTD.Services.Shell.Localization;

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
    public override void Draw(DrawingContext dc, DpiScale dpi)
    {
        dc.PushTransform(new ScaleTransform(width / 1920d, height / 1080d));
        var strings = LocalizationService.Instance;
        string Label(string key) => strings.T("Deployment." + key);
        var background = new SolidColorBrush(Color.FromArgb(225, 12, 24, 43));
        foreach (var marker in markers.OrderBy(m => m.Active != null))
        {
            var (tower, obj, active, upcoming) = marker;
            var yielded = obj?.Status == "Yielded";
            var accent = yielded ? Brushes.DeepSkyBlue : active != null ? Brushes.Gold :
                upcoming ? Brushes.Aquamarine : Brushes.White;
            var center = new Point(obj?.X ?? tower.X, obj?.Y ?? tower.Y);
            var title = strings.T(tower.IconKey.Replace("Tower:", "GameElements.MonkeyTower.")
                .Replace("Hero:", "GameElements.Hero."));
            var status = yielded ? Label("Yielded") : active?.Command is "PlaceMonkey" or "UpgradeMonkey" or "SellMonkey"
                ? Label(active.Command) : upcoming ? Label("Next") : "";
            var route = $"{Label("Plan")} {tower.FinalLevels?.ToDisplayString() ?? "–"}";
            if (!yielded && active?.After is { } target)
                route = $"→ {target.ToDisplayString()}   {route}";
            if (obj?.ObservedLevels is { } observed) route += $"   {Label("Observed")} {observed.ToDisplayString()}";
            else if (obj?.ExpectedLevels is { } expected) route += $"   {Label("Expected")} {expected.ToDisplayString()}";
            var text = new FormattedText($"#{tower.Order}  {title}  {status}\n{route}",
                CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Microsoft YaHei UI"),
                18, accent, dpi.PixelsPerDip);
            var x = Math.Clamp(center.X - text.Width / 2, 52, Math.Max(52, 1900 - text.Width));
            var y = center.Y > 100 ? center.Y - 90 : center.Y + 40;
            dc.PushOpacity(active != null ? 1 : upcoming || yielded ? .88 : .68);
            dc.DrawRoundedRectangle(background, new Pen(accent, 1.5), new Rect(x - 46, y - 5,
                text.Width + 60, text.Height + 10), 12, 12);
            dc.DrawText(text, new Point(x, y));
            if (obj?.Status != "Placed") DrawMonkey(dc, new Point(x - 24, y + 23));
            dc.Pop();
            var pen = new Pen(accent, active != null ? 4 : 2);
            var radius = active != null ? 28 : 16;
            dc.DrawEllipse(null, new Pen(background, pen.Thickness + 3), center, radius, radius);
            dc.DrawEllipse(null, pen, center, radius, radius);
            dc.DrawLine(pen, center + new Vector(-10, 0), center + new Vector(10, 0));
            dc.DrawLine(pen, center + new Vector(0, -10), center + new Vector(0, 10));
        }
        dc.Pop();
    }

    private static void DrawMonkey(DrawingContext dc, Point p)
    {
        foreach (var dx in new[] { -13, 13 })
            dc.DrawEllipse(Brushes.Bisque, new Pen(Brushes.Sienna, 3), p + new Vector(dx, 0), 5, 6);
        dc.DrawEllipse(Brushes.Sienna, null, p, 15, 16);
        dc.DrawEllipse(Brushes.Bisque, null, p + new Vector(0, 3), 12, 11);
        foreach (var dx in new[] { -5, 5 })
            dc.DrawEllipse(Brushes.Black, null, p + new Vector(dx, 0), 2, 3);
        dc.DrawLine(new Pen(Brushes.Sienna, 2), p + new Vector(-3, 8), p + new Vector(3, 8));
    }
}
