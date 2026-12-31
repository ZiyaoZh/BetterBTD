using System.Drawing.Imaging;
using System.Text.Json;
using System.Text.Json.Serialization;

internal sealed class FeaturedInstas
{
    private sealed record TemplateFile(
        [property: JsonPropertyName("size")] int Size,
        [property: JsonPropertyName("templates")] TemplateEntry[] Templates);

    private sealed record TemplateEntry(
        [property: JsonPropertyName("tower")] string Tower,
        [property: JsonPropertyName("rgbBase64")] string RgbBase64);

    private sealed record NormalizedTemplate(string Tower, float[] Vector);

    // 4 fixed Featured Insta card slots in 1920x1080 client coordinates when the
    // "CHOOSE FEATURED INSTA" claimable panel is expanded.
    private static readonly Area[] Slots =
    [
        new(1393, 362, 83, 84),
        new(1518, 362, 83, 84),
        new(1393, 475, 83, 84),
        new(1518, 475, 83, 84)
    ];

    private const double MinMatchScore = 0.55;
    private const double MinScoreMargin = 0.05;
    private const double FastAcceptScore = 0.78;
    private const double FastAcceptMargin = 0.12;
    private const double MinGlowRatio = 0.12;
    private static readonly int[] SearchOffsets = [0, -3, 3];

    private readonly int size;
    private readonly int[] validPixelIndices;
    private readonly NormalizedTemplate[] templates;

    private FeaturedInstas(int size, int[] validPixelIndices, NormalizedTemplate[] templates)
    {
        this.size = size;
        this.validPixelIndices = validPixelIndices;
        this.templates = templates;
    }

    public static FeaturedInstas? TryLoad(string path)
    {
        if (!File.Exists(path))
            return null;

        var file = JsonSerializer.Deserialize<TemplateFile>(File.ReadAllBytes(path));
        if (file is null || file.Size <= 0 || file.Templates is not { Length: > 0 })
            return null;

        int size = file.Size;
        int badgeMinX = size * 56 / 100;
        int badgeMaxY = size * 40 / 100;
        List<int> valid = [];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            if (x >= badgeMinX && y <= badgeMaxY)
                continue;
            valid.Add(y * size + x);
        }

        int[] validIndices = valid.ToArray();
        List<NormalizedTemplate> normalized = [];
        int expectedBytes = size * size * 3;
        foreach (var entry in file.Templates)
        {
            if (string.IsNullOrWhiteSpace(entry.Tower) || string.IsNullOrWhiteSpace(entry.RgbBase64))
                continue;
            var rgb = Convert.FromBase64String(entry.RgbBase64);
            if (rgb.Length != expectedBytes)
                continue;
            var vec = BuildNormalizedVector(rgb, validIndices);
            if (vec is not null)
                normalized.Add(new NormalizedTemplate(entry.Tower, vec));
        }

        return normalized.Count == 0 ? null : new FeaturedInstas(size, validIndices, normalized.ToArray());
    }

    public IEnumerable<VisualControl> ReadControls(Bitmap image)
    {
        var results = new List<VisualControl>(Slots.Length);
        var pixels = image.LockBits(new Rectangle(0, 0, image.Width, image.Height),
            ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try
        {
            var patchRgb = new byte[size * size * 3];
            foreach (var slot in Slots)
            {
                double bestScore = -1.0;
                double secondScore = -1.0;
                string? bestTower = null;
                bool fastAccepted = false;

                foreach (int dy in SearchOffsets)
                {
                    foreach (int dx in SearchOffsets)
                    {
                        SampleInnerPatch(pixels, image.Width, image.Height, slot, dx, dy, patchRgb);
                        var query = BuildNormalizedVector(patchRgb, validPixelIndices);
                        if (query is null)
                            continue;

                        double localBest = -1.0;
                        double localSecond = -1.0;
                        string? localTower = null;
                        foreach (var template in templates)
                        {
                            double score = Dot(query, template.Vector);
                            if (score > localBest)
                            {
                                localSecond = localBest;
                                localBest = score;
                                localTower = template.Tower;
                            }
                            else if (score > localSecond)
                            {
                                localSecond = score;
                            }
                        }

                        if (localBest > bestScore)
                        {
                            bestScore = localBest;
                            secondScore = localSecond;
                            bestTower = localTower;
                        }

                        if (dx == 0 && dy == 0 &&
                            localBest >= FastAcceptScore &&
                            localBest - localSecond >= FastAcceptMargin)
                        {
                            fastAccepted = true;
                            break;
                        }
                    }

                    if (fastAccepted)
                        break;
                }

                if (bestTower is null || bestScore < MinMatchScore || bestScore - secondScore < MinScoreMargin)
                    continue;

                bool selected = IsSelected(pixels, image.Width, image.Height, slot);
                results.Add(new VisualControl($"精选Insta:{bestTower}", slot, selected ? "已选中" : "未选中"));
            }
        }
        finally
        {
            image.UnlockBits(pixels);
        }

        return results;
    }

    private unsafe void SampleInnerPatch(BitmapData pixels, int imgW, int imgH, Area slot, int dx, int dy, byte[] destRgb)
    {
        // Inner card area excluding border (~6px inset on 1920x1080)
        double left = (slot.X + 6 + dx) * (double)imgW / Area.ReferenceWidth;
        double top = (slot.Y + 6 + dy) * (double)imgH / Area.ReferenceHeight;
        double width = (slot.W - 12) * (double)imgW / Area.ReferenceWidth;
        double height = (slot.H - 12) * (double)imgH / Area.ReferenceHeight;

        byte* scan0 = (byte*)pixels.Scan0;
        int stride = pixels.Stride;
        int offset = 0;

        for (int y = 0; y < size; y++)
        {
            double fy = top + (y + 0.5) * height / size;
            int y0 = Math.Clamp((int)Math.Floor(fy), 0, imgH - 1);
            int y1 = Math.Clamp(y0 + 1, 0, imgH - 1);
            double wy = Math.Clamp(fy - y0, 0.0, 1.0);
            byte* row0 = scan0 + y0 * stride;
            byte* row1 = scan0 + y1 * stride;

            for (int x = 0; x < size; x++)
            {
                double fx = left + (x + 0.5) * width / size;
                int x0 = Math.Clamp((int)Math.Floor(fx), 0, imgW - 1);
                int x1 = Math.Clamp(x0 + 1, 0, imgW - 1);
                double wx = Math.Clamp(fx - x0, 0.0, 1.0);

                byte* p00 = row0 + x0 * 4;
                byte* p10 = row0 + x1 * 4;
                byte* p01 = row1 + x0 * 4;
                byte* p11 = row1 + x1 * 4;

                double w00 = (1.0 - wx) * (1.0 - wy);
                double w10 = wx * (1.0 - wy);
                double w01 = (1.0 - wx) * wy;
                double w11 = wx * wy;

                // BitmapData Format32bppRgb stores B, G, R, X
                double r = p00[2] * w00 + p10[2] * w10 + p01[2] * w01 + p11[2] * w11;
                double g = p00[1] * w00 + p10[1] * w10 + p01[1] * w01 + p11[1] * w11;
                double b = p00[0] * w00 + p10[0] * w10 + p01[0] * w01 + p11[0] * w11;

                destRgb[offset++] = (byte)Math.Clamp((int)Math.Round(r), 0, 255);
                destRgb[offset++] = (byte)Math.Clamp((int)Math.Round(g), 0, 255);
                destRgb[offset++] = (byte)Math.Clamp((int)Math.Round(b), 0, 255);
            }
        }
    }

    private static unsafe bool IsSelected(BitmapData pixels, int imgW, int imgH, Area slot)
    {
        int ox0 = Math.Clamp((slot.X - 8) * imgW / Area.ReferenceWidth, 0, imgW - 1);
        int oy0 = Math.Clamp((slot.Y - 8) * imgH / Area.ReferenceHeight, 0, imgH - 1);
        int ox1 = Math.Clamp((slot.X + slot.W + 8) * imgW / Area.ReferenceWidth, 0, imgW - 1);
        int oy1 = Math.Clamp((slot.Y + slot.H + 8) * imgH / Area.ReferenceHeight, 0, imgH - 1);

        int ix0 = Math.Clamp((slot.X + 2) * imgW / Area.ReferenceWidth, 0, imgW - 1);
        int iy0 = Math.Clamp((slot.Y + 2) * imgH / Area.ReferenceHeight, 0, imgH - 1);
        int ix1 = Math.Clamp((slot.X + slot.W - 2) * imgW / Area.ReferenceWidth, 0, imgW - 1);
        int iy1 = Math.Clamp((slot.Y + slot.H - 2) * imgH / Area.ReferenceHeight, 0, imgH - 1);

        byte* scan0 = (byte*)pixels.Scan0;
        int stride = pixels.Stride;
        int total = 0;
        int glow = 0;

        for (int y = oy0; y <= oy1; y++)
        {
            byte* row = scan0 + y * stride;
            bool inInnerY = y >= iy0 && y <= iy1;
            for (int x = ox0; x <= ox1; x++)
            {
                if (inInnerY && x >= ix0 && x <= ix1)
                    continue;
                total++;
                byte* p = row + x * 4;
                int b = p[0];
                int g = p[1];
                int r = p[2];
                if (g > 180 && r > 140 && b < 130 && g - b > 60)
                    glow++;
            }
        }

        return total > 0 && (double)glow / total >= MinGlowRatio;
    }

    private static float[]? BuildNormalizedVector(byte[] rgb, int[] validIndices)
    {
        int len = validIndices.Length * 3;
        var vec = new float[len];
        double sum = 0.0;
        int dst = 0;
        foreach (int idx in validIndices)
        {
            int src = idx * 3;
            float r = rgb[src];
            float g = rgb[src + 1];
            float b = rgb[src + 2];
            vec[dst++] = r;
            vec[dst++] = g;
            vec[dst++] = b;
            sum += r + g + b;
        }

        float mean = (float)(sum / len);
        double normSq = 0.0;
        for (int i = 0; i < len; i++)
        {
            float v = vec[i] - mean;
            vec[i] = v;
            normSq += v * v;
        }

        // Reject uniform or blacked-out patches (stdDev < 8)
        double variance = normSq / len;
        if (variance < 64.0)
            return null;

        float invNorm = (float)(1.0 / Math.Sqrt(normSq));
        for (int i = 0; i < len; i++)
            vec[i] *= invNorm;

        return vec;
    }

    private static double Dot(float[] a, float[] b)
    {
        double sum = 0.0;
        for (int i = 0; i < a.Length; i++)
            sum += a[i] * b[i];
        return sum;
    }
}
