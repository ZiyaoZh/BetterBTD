internal static class CardLock
{
    public static bool IsPresent(Func<double, double, Color> read, int centerX, int centerY)
    {
        var keyhole = read(centerX, centerY + 2);
        if (keyhole.R is < 53 or > 140 || keyhole.R <= keyhole.G + 12 ||
            keyhole.G <= keyhole.B + 24 || keyhole.B >= 45)
            return false;
        int gold = 0;
        for (int y = centerY - 13; y <= centerY + 18; y += 3)
        for (int x = centerX - 25; x <= centerX + 25; x += 3)
        {
            var pixel = read(x, y);
            if (pixel.R >= 175 && pixel.G >= 115 && pixel.G - pixel.B >= 95 && pixel.R > pixel.G)
                gold++;
        }
        return gold >= 74;
    }
}
