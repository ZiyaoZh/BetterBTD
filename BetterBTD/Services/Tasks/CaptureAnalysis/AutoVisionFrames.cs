using Btd6.AutoVision;
using BetterBTD.Services.Diagnostics;
using BetterBTD.Services.Start.Capture;
using OpenCvSharp;
using System.Drawing;
using System.Drawing.Imaging;

namespace BetterBTD.Services.Tasks.CaptureAnalysis;

internal static class AutoVisionFrames
{
    private static readonly Lazy<VisionReader> Reader = new(() => new VisionReader());
    private static readonly object Gate = new();
    private static readonly Lazy<VisionReader> NavigationReader = new(() => new VisionReader());
    private static long _observationSequence;
    private static VisionSnapshot? _observation;
    private static long? _pixelSequence;
    private static System.Windows.Point _pixelCoordinate;
    private static (System.Drawing.Point Position, Color Color) _pixel;
    private static long _sequence;
    private static VisionSnapshot? _last;

    public static VisionSnapshot Read(Mat frame) => Analyze(frame, 0, false);

    public static void ResetObservation()
    {
        lock (Gate)
        {
            if (NavigationReader.IsValueCreated)
                NavigationReader.Value.Reset();
            _observationSequence = 0;
            _observation = null;
        }
    }

    public static VisionSnapshot Observe(Mat frame, long sourceFrameSequence) => Analyze(frame, sourceFrameSequence, true);

    public static VisionSnapshot? ReadLatest(out DateTimeOffset capturedAt)
    {
        lock (Gate)
        {
            if (!GameCaptureService.Instance.TryReadFrame(_sequence, out var frame, out var sequence, out capturedAt))
                return null;
            if (frame is null)
                return _last;

            using (frame)
            {
                ExecutionObservationScope.Current?.Capture(frame, sequence, capturedAt);
                _last = Analyze(frame, sequence, false);
                _sequence = sequence;
                return _last;
            }
        }
    }

    private static VisionSnapshot Analyze(Mat frame, long sourceFrameSequence, bool stabilize)
    {
        lock (Gate)
        {
            if (stabilize && sourceFrameSequence <= _observationSequence && _observation is not null)
                return _observation;

            if (stabilize)
            {
                _observation = WithBitmap(frame, bitmap => NavigationReader.Value.Observe(bitmap, Environment.TickCount64));
                _observationSequence = sourceFrameSequence;
                return _observation;
            }
            return WithBitmap(frame, Reader.Value.Read);
        }
    }

    public static (System.Drawing.Point Position, Color Color)? ReadLatestPixel(System.Windows.Point coordinate)
    {
        lock (Gate)
        {
            var cachedSequence = coordinate == _pixelCoordinate ? _pixelSequence : null;
            if (!GameCaptureService.Instance.TryReadFrame(cachedSequence, out var frame, out var sequence, out var capturedAt))
                return null;

            if (frame is not null)
            {
                using (frame)
                {
                    ExecutionObservationScope.Current?.Capture(frame, sequence, capturedAt);
                    _pixel = ReadPixel(frame, coordinate);
                    _pixelCoordinate = coordinate;
                    _pixelSequence = sequence;
                }
            }
            return _pixel;
        }
    }

    internal static (System.Drawing.Point Position, Color Color) ReadPixel(Mat frame, System.Windows.Point coordinate) =>
        WithBitmap(frame, bitmap => VisionReader.ReadPixel(bitmap, coordinate.X, coordinate.Y));

    private static T WithBitmap<T>(Mat frame, Func<Bitmap, T> read)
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
