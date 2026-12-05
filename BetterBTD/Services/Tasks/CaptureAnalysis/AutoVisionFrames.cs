using Btd6.AutoVision;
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
    private static long _sequence;
    private static VisionSnapshot? _last;

    public static VisionSnapshot Read(Mat frame) => Read(frame, 0);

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

    public static VisionSnapshot Read(Mat frame, long sourceFrameSequence) => Analyze(frame, sourceFrameSequence, false);

    private static VisionSnapshot Analyze(Mat frame, long sourceFrameSequence, bool stabilize)
    {
        lock (Gate)
        {
            if (stabilize && sourceFrameSequence <= _observationSequence && _observation is not null)
                return _observation;
            if (!stabilize && sourceFrameSequence > 0 && _sequence == sourceFrameSequence && _last is not null)
                return _last;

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
            if (stabilize)
            {
                _observation = NavigationReader.Value.Observe(bitmap, Environment.TickCount64);
                _observationSequence = sourceFrameSequence;
                return _observation;
            }
            var snapshot = Reader.Value.Read(bitmap);
            if (sourceFrameSequence > _sequence)
            {
                _sequence = sourceFrameSequence;
                _last = snapshot;
            }
            return snapshot;
        }
    }
}
