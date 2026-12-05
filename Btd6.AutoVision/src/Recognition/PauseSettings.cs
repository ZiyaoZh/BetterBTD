internal static class PauseSettings
{
    private static readonly int[] RowOffsets = [0, -9, 9, -18, 18];
    private static readonly int[] LeftColumnOffsets = [0, -9, 9];
    private static readonly int[] RightColumnOffsets = [0, -9, 9, 20, 32, 40];

    public static Dictionary<string, string?> Read(Bitmap bitmap)
    {
        var placement = ReadPlacement(bitmap);
        return new(StringComparer.Ordinal)
        {
            ["拖放"] = placement.DragAndDrop,
            ["放下和锁定"] = placement.DropAndLock,
            ["禁用微调模式"] = ReadSwitch(bitmap, 861, 927, 443, LeftColumnOffsets),
            ["自动开始"] = ReadSwitch(bitmap, 1290, 1357, 296, RightColumnOffsets),
            ["游戏提示"] = ReadSwitch(bitmap, 1290, 1357, 369, RightColumnOffsets),
            ["宠物声音"] = ReadSwitch(bitmap, 1290, 1357, 443, RightColumnOffsets)
        };
    }

    private static (string? DragAndDrop, string? DropAndLock) ReadPlacement(Bitmap bitmap)
    {
        bool dragAndDrop = false, dropAndLock = false;
        foreach (int dx in LeftColumnOffsets)
        foreach (int dy in RowOffsets)
        {
            int x = 857 + dx;
            int dragY = 296 + dy, lockY = 370 + dy;
            dragAndDrop |= HasColor(bitmap, x, dragY, Cyan) && HasColor(bitmap, x, lockY, Dark);
            dropAndLock |= HasColor(bitmap, x, dragY, Dark) && HasColor(bitmap, x, lockY, Cyan);
        }
        return (dragAndDrop, dropAndLock) switch
        {
            (true, false) => ("已选中", "未选中"),
            (false, true) => ("未选中", "已选中"),
            _ => (null, null)
        };
    }

    private static string? ReadSwitch(Bitmap bitmap, int left, int right, int row, int[] columnOffsets)
    {
        bool enabled = false, disabled = false;
        // The knob and the exposed track must agree. Leave an obscured or moving switch unread.
        foreach (int dx in columnOffsets)
        foreach (int dy in RowOffsets)
        {
            int y = row + dy;
            enabled |= HasColor(bitmap, left + dx, y, Green) && HasColor(bitmap, right + dx, y, Cyan);
            disabled |= HasColor(bitmap, left + dx, y, Cyan) && HasColor(bitmap, right + dx, y, Dark);
        }
        return (enabled, disabled) switch
        {
            (true, false) => "开启",
            (false, true) => "关闭",
            _ => null
        };
    }

    private static bool HasColor(Bitmap bitmap, int centerX, int centerY, Func<Color, bool> matches)
    {
        int count = 0;
        for (int y = centerY - 6; y <= centerY + 6; y += 6)
        for (int x = centerX - 6; x <= centerX + 6; x += 6)
        {
            var color = bitmap.GetPixel(x * bitmap.Width / Area.ReferenceWidth,
                y * bitmap.Height / Area.ReferenceHeight);
            if (matches(color))
                count++;
        }
        return count >= 6;
    }

    private static bool Cyan(Color c) => c.B >= 125 && c.G >= 90 && c.B >= c.R + 65 && c.G >= c.R + 50;
    private static bool Green(Color c) => c.G >= 155 && c.G >= c.R + 45 && c.G >= c.B + 75;
    private static bool Dark(Color c) => c.R < 100 && c.G < 100 && c.B < 105;
}
