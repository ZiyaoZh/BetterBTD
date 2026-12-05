using System.Drawing.Imaging;

internal sealed record ModeIndicators(Point Arrow, Point Padlock);

internal static class ModeSelection
{
    private const int ArrowRadius = 17;
    // The play triangle is shared by the three mode menus. Its brightness also
    // distinguishes the active menu from one dimmed by a modal dialog.
    private static readonly int[] PlayTriangle = new Area(616, 572, 53, 55).Offsets();
    private static readonly int[] PlayBackground = new Area(578, 556, 35, 85).Offsets();

    public static bool HasStandard(byte[] frame) =>
        PlayTriangle.Count(offset => frame[offset + 2] > 195 && frame[offset + 1] > 220 &&
            frame[offset] > 220) >= 3 &&
        PlayBackground.Count(offset => IsBrightCyan(frame[offset + 2], frame[offset + 1], frame[offset])) >= 2;

    public static bool IndicatorsFit(ModeIndicators indicators) =>
        Contains(indicators.Arrow, ArrowRadius) && Contains(indicators.Padlock, 70);

    private static bool Contains(Point point, int margin) =>
        point.X >= margin && point.X < Area.ReferenceWidth - margin &&
        point.Y >= margin && point.Y < Area.ReferenceHeight - margin;

    public static unsafe VisualControl[] Locate(Bitmap bitmap, VisualControl[] controls,
        Dictionary<string, ModeIndicators> indicators)
    {
        var data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height),
            ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try
        {
            var modes = new List<VisualControl>();
            foreach (var control in controls)
            {
                if (!indicators.TryGetValue(control.Label, out var marker))
                    continue;
                var arrow = marker.Arrow;
                var area = new Area(arrow.X - ArrowRadius, arrow.Y - ArrowRadius,
                    2 * ArrowRadius, 2 * ArrowRadius).Scale(data.Width, data.Height);
                int bright = 0, dim = 0;
                for (int y = area.Top; y < area.Bottom; y++)
                for (int x = area.Left; x < area.Right; x++)
                {
                    var pixel = (byte*)data.Scan0 + y * data.Stride + x * 4;
                    int b = pixel[0], g = pixel[1], r = pixel[2];
                    if (IsBrightCyan(r, g, b))
                        bright++;
                    if (g is > 45 and < 140 && b is > 55 and < 150 && g - r > 20 && b - r > 30)
                        dim++;
                }

                // The incoming arrow is bright for an unlocked node and dim
                // for a locked one. During the unlock animation, the padlock
                // can still be visible after the arrow has brightened.
                int minimum = area.Width * area.Height * 2 / 5;
                if (dim > minimum || HasPadlock(data, marker.Padlock))
                    modes.Add(control with { State = "锁定" });
                else if (bright > minimum)
                    modes.Add(control with { State = "已解锁" });
            }
            return modes.ToArray();
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    private static bool HasPadlock(BitmapData data, Point center)
    {
        // Confirm the keyhole between both gold sides and below the silver shackle.
        for (int y = center.Y - 6; y <= center.Y + 8; y += 2)
        for (int x = center.X - 6; x <= center.X + 6; x += 2)
        {
            var keyhole = Read(data, x, y);
            if (keyhole.R >= 112 || keyhole.G >= 96 || keyhole.B >= 85 ||
                !IsGold(Read(data, x - 15, y)) || !IsGold(Read(data, x + 15, y)) ||
                !IsGold(Read(data, x, y + 13)))
                continue;

            for (int rise = 38; rise <= 60; rise += 3)
            {
                var shackle = Read(data, x + 3, y - rise);
                if (shackle.R > 153 && Math.Abs(shackle.R - shackle.B) < 28 &&
                    Math.Abs(shackle.R - shackle.G) < 28)
                    return true;
            }
        }
        return false;
    }

    private static bool IsGold(Color pixel) =>
        pixel.R > 172 && pixel.G > 112 && pixel.B * 2 < pixel.G && pixel.R - pixel.G < 95;

    private static unsafe Color Read(BitmapData data, int x, int y)
    {
        var pixel = (byte*)data.Scan0 + y * data.Height / Area.ReferenceHeight * data.Stride +
            x * data.Width / Area.ReferenceWidth * 4;
        return Color.FromArgb(pixel[2], pixel[1], pixel[0]);
    }

    private static bool IsBrightCyan(int r, int g, int b) => r < 105 && g > 145 && b > 170 && b - r > 95;
}
