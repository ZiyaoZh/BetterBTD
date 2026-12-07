using Btd6.AutoVision;
using OpenCvSharp;
using System.Drawing;
using System.Drawing.Imaging;

namespace BetterBTD.Services.Tasks.CaptureAnalysis;

internal static class AutoVisionFrames
{
    private static readonly Lazy<VisionReader> ImageReader = new(() => new VisionReader());

    // Diagnostic images can come from an independent preview window.
    public static VisionSnapshot Read(Mat frame)
    {
        lock (ImageReader)
            return WithBitmap(frame, ImageReader.Value.Read);
    }

    internal static (System.Drawing.Point Position, Color Color) ReadPixel(Mat frame, System.Windows.Point coordinate) =>
        WithBitmap(frame, bitmap => VisionReader.ReadPixel(bitmap, coordinate.X, coordinate.Y));

    internal static T WithBitmap<T>(Mat frame, Func<Bitmap, T> read)
    {
        using var bgra = new Mat();
        var pixels = frame;
        if (frame.Type() != MatType.CV_8UC4)
        {
            var conversion = frame.Channels() switch
            {
                1 => ColorConversionCodes.GRAY2BGRA,
                3 => ColorConversionCodes.BGR2BGRA,
                _ => throw new ArgumentException("Expected an 8-bit gray, BGR or BGRA frame.", nameof(frame))
            };
            Cv2.CvtColor(frame, bgra, conversion);
            pixels = bgra;
        }
        if (pixels.Type() != MatType.CV_8UC4 || pixels.Empty())
            throw new ArgumentException("Expected a non-empty 8-bit frame.", nameof(frame));

        // The caller owns the Mat for the duration of this synchronous read.
        using var bitmap = new Bitmap(pixels.Width, pixels.Height, checked((int)pixels.Step()),
            PixelFormat.Format32bppRgb, pixels.Data);
        return read(bitmap);
    }
}
