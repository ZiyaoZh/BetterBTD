internal static class RaceTimes
{
    public static void Append(Bitmap bitmap, List<VisualControl> controls)
    {
        // The two seven-segment displays have different pitches. Sample at the
        // centres of their segments in the 1280 x 720 reference capture.
        Read("最佳时间", new(753, 422, 414, 82), [558, 586, 627, 655, 693, 721], 308, 8.5, 15.5, 606, 674, true);
        Read("本次用时", new(794, 531, 333, 83), [574, 597, 629, 652, 682, 705], 382, 6.5, 12.5, 613, 667, false);

        void Read(string label, Area bounds, ReadOnlySpan<int> centres, int y, double dx, double dy,
            int colon, int dot, bool best)
        {
            bool Lit(double x, double row)
            {
                int hits = 0;
                for (int j = -1; j <= 1; j++)
                for (int i = -1; i <= 1; i++)
                {
                    var pixel = bitmap.GetPixel((int)((x + i + 0.5) * bitmap.Width / 1280),
                        (int)((row + j + 0.5) * bitmap.Height / 720));
                    // Best times are white or cyan (new record). The second row is yellow.
                    if (best ? pixel.G > 190 && pixel.B > 155 : pixel.R > 165 && pixel.G > 150 && pixel.B < 120)
                        hits++;
                }
                return hits >= 5;
            }

            if (!Lit(colon, y - dy / 2) || !Lit(colon, y + dy) || !Lit(dot, y + dy))
                return;
            Span<char> time = stackalloc char[8];
            time[2] = ':';
            time[5] = '.';
            for (int i = 0; i < centres.Length; i++)
            {
                int x = centres[i];
                // Clockwise from the top, with the middle bar last.
                int mask = (Lit(x, y - dy) ? 1 : 0) | (Lit(x + dx, y - dy / 2) ? 2 : 0) |
                    (Lit(x + dx, y + dy / 2) ? 4 : 0) | (Lit(x, y + dy) ? 8 : 0) |
                    (Lit(x - dx, y + dy / 2) ? 16 : 0) | (Lit(x - dx, y - dy / 2) ? 32 : 0) |
                    (Lit(x, y) ? 64 : 0);
                ReadOnlySpan<int> digits = [0x3f, 0x06, 0x5b, 0x4f, 0x66, 0x6d, 0x7d, 0x07, 0x7f, 0x6f];
                int digit = digits.IndexOf(mask);
                if (digit < 0 || (i == 2 && digit > 5))
                    return;
                time[i + i / 2] = (char)('0' + digit);
            }
            controls.Add(new(label, bounds, new string(time)));
        }
    }
}
