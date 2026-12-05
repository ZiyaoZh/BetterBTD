using System.Drawing.Imaging;

internal sealed class BattleMapConfirmationPopup() : GamePopup("battle_map_confirm")
{
    public Button Cancel { get; } = new("cancel", "取消");
    public MapConfirmButton Confirm { get; } = new();
    public DialogMessage Message { get; } = new();

    protected override IReadOnlyList<GameControl> DefineControls() => [Message, Cancel, Confirm];

    public Detection? Read(Bitmap bitmap, Detection? template)
    {
        if (BattleMapConfirmation.Locate(bitmap) is { } controls)
            return new("battle", "局内地图交互确认", controls, Id);

        if (template?.Popup != this)
            return null;
        return template with
        {
            Controls = template.Controls.Select(control => control.Label == Confirm.Label
                ? control with { State = BattleMapConfirmation.ConfirmState(bitmap, control.Bounds) }
                : control).ToArray()
        };
    }
}

internal sealed class DialogMessage() : GameControl("message", "弹窗正文", false)
{
    public override string Kind => "label";
    protected override object? ReadValue(VisualControl visual) => null;
}

internal sealed class MapConfirmButton() : Button("confirm", "确认")
{
    protected override ControlAvailability ReadAvailability(VisualControl visual) =>
        visual.State == "未知" ? ControlAvailability.Unknown : ControlAvailability.Available;
}

internal static class BattleMapConfirmation
{
    private const int ScanStep = 4;

    public static unsafe VisualControl[]? Locate(Bitmap bitmap)
    {
        // The overlay tints the battle HUD while the outer wooden frame stays bright.
        if (!InArea(bitmap, new(1572, 18, 50, 40), DimCyan, 7) ||
            !InArea(bitmap, new(1572, 18, 50, 40), DimWhite, 3) ||
            !InArea(bitmap, new(1790, 974, 80, 76), DimGreen, 7) ||
            !InArea(bitmap, new(6, 180, 11, 720), Wood, 18) ||
            !InArea(bitmap, new(1904, 180, 11, 720), Wood, 18))
            return null;

        var pixels = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height),
            ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try
        {
            for (int y = ScanStep; y < Area.ReferenceHeight - 50; y += ScanStep)
            {
                int left = ScanStep;
                for (int x = left; x <= Area.ReferenceWidth - ScanStep; x += ScanStep)
                {
                    if (PanelBlue(Pixel(x, y)))
                        continue;
                    int width = x - left;
                    if (width is >= 412 and <= 480 && ReadPanel(left, y, width) is { } controls)
                        return controls;
                    left = x + ScanStep;
                }
            }
        }
        finally
        {
            bitmap.UnlockBits(pixels);
        }
        return null;

        Color Pixel(int x, int y)
        {
            var row = (byte*)pixels.Scan0 + y * bitmap.Height / Area.ReferenceHeight * pixels.Stride;
            var pixel = row + x * bitmap.Width / Area.ReferenceWidth * 4;
            return Color.FromArgb(pixel[2], pixel[1], pixel[0]);
        }

        VisualControl[]? ReadPanel(int left, int y, int width)
        {
            // Both side strips are clear of text and run down to the row of buttons.
            bool SideStrips(int row) => PanelBlue(Pixel(left + 24, row)) &&
                PanelBlue(Pixel(left + width - 24, row));
            int top = y;
            while (top >= ScanStep && SideStrips(top - ScanStep))
                top -= ScanStep;
            int bottom = y;
            while (bottom < Area.ReferenceHeight - ScanStep && SideStrips(bottom))
                bottom += ScanStep;
            if (bottom - top is < 155 or > 220 || bottom + 53 > Area.ReferenceHeight)
                return null;

            const int buttonSize = 100;
            var cancel = new Area(left + width / 4 - buttonSize / 2, bottom - 49, buttonSize, buttonSize);
            var confirm = cancel with { X = cancel.X + width / 2 };
            if (Count(cancel, Orange) < 11 || Count(cancel, White) < 3 ||
                Count(confirm, Green) < 11)
                return null;
            var state = ReadConfirm(Count(confirm, White), Count(confirm, BrightGreen), Count(confirm, MutedCheck));
            var message = new Area(left + 30, top + 8, width - 60, cancel.Y - top - 12);
            if (state == "未知" || !HasMessage(message))
                return null;
            return [new("弹窗正文", message, null), new("取消", cancel, null), new("确认", confirm, state)];
        }

        bool HasMessage(Area bounds)
        {
            // The outlined text breaks up the blue gradient, regardless of wording.
            int light = 0, dark = 0;
            for (int y = bounds.Y; y < bounds.Y + bounds.H; y += ScanStep)
            for (int x = bounds.X; x < bounds.X + bounds.W; x += ScanStep)
            {
                var color = Pixel(x, y);
                if (color.R < 48 && color.G < 60 && color.B < 80)
                    dark++;
                if (color.R >= 160 && color.G >= 182)
                    light++;
                if (light >= 5 && dark >= 10)
                    return true;
            }
            return false;
        }

        int Count(Area bounds, Func<Color, bool> match) => Sample(bounds, match, Pixel);
    }

    public static string? ConfirmState(Bitmap bitmap, Area bounds)
    {
        int Count(Func<Color, bool> match) => Sample(bounds, match, (x, y) =>
            bitmap.GetPixel(x * bitmap.Width / Area.ReferenceWidth, y * bitmap.Height / Area.ReferenceHeight));
        return ReadConfirm(Count(White), Count(BrightGreen), Count(MutedCheck));
    }

    private static string? ReadConfirm(int white, int brightGreen, int mutedCheck)
    {
        if (white >= 3 && brightGreen >= 11)
            return null;
        return mutedCheck >= 3 && brightGreen <= 2 ? "禁用" : "未知";
    }

    private static bool InArea(Bitmap bitmap, Area area, Func<Color, bool> match, int minimum) =>
        Sample(area, match, (x, y) => bitmap.GetPixel(x * bitmap.Width / Area.ReferenceWidth,
            y * bitmap.Height / Area.ReferenceHeight)) >= minimum;

    private static int Sample(Area area, Func<Color, bool> match, Func<int, int, Color> pixel)
    {
        const int steps = 7;
        int count = 0;
        for (int y = 1; y < steps - 1; y++)
        for (int x = 1; x < steps - 1; x++)
            if (match(pixel(area.X + area.W * (2 * x + 1) / (2 * steps),
                area.Y + area.H * (2 * y + 1) / (2 * steps))))
                count++;
        return count;
    }

    private static bool PanelBlue(Color c) => c.R is >= 69 and <= 115 && c.G is >= 124 and <= 169 &&
        c.B is >= 199 and <= 225 && c.G - c.R is >= 45 and <= 65;
    private static bool DimCyan(Color c) => c.R < 40 && c.G is >= 64 and <= 145 && c.B is >= 100 and <= 175;
    private static bool DimWhite(Color c) => c.R is >= 115 and <= 175 && Math.Abs(c.B - c.R) < 10 &&
        Math.Abs(c.G - c.R) < 10;
    private static bool DimGreen(Color c) => c.B < 35 && c.G is >= 94 and <= 161 && c.G - c.R >= 37;
    private static bool Wood(Color c) => c.R >= 150 && c.R - c.G >= 24 && c.G - c.B >= 24;
    private static bool Orange(Color c) => c.R >= 210 && c.G is >= 58 and <= 175 && c.B < 65;
    private static bool Green(Color c) => c.G >= 135 && c.G - c.R >= 60 && c.B < 65;
    private static bool BrightGreen(Color c) => Green(c) && c.G >= 195;
    private static bool White(Color c) => c.R >= 232 && c.G >= 232 && c.B >= 232;
    private static bool MutedCheck(Color c) => c.R is >= 145 and <= 190 && c.G is >= 160 and <= 205 &&
        c.B is >= 185 and <= 225;
}
