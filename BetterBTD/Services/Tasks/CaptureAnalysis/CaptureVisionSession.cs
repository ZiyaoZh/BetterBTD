using Btd6.AutoVision;
using BetterBTD.Services.Diagnostics;
using BetterBTD.Services.Start.Capture;
using OpenCvSharp;
using System.Drawing;
using ScriptPoint = System.Windows.Point;

namespace BetterBTD.Services.Tasks.CaptureAnalysis;

internal delegate bool TryReadCaptureFrame(long? cachedSequence, out Mat? frame, out CaptureFrameInfo info);

internal sealed class CaptureVisionSession(TryReadCaptureFrame readFrame)
{
    public static CaptureVisionSession Shared { get; } = new(GameCaptureService.Instance.TryReadFrame);

    private readonly object _gate = new();
    private readonly Lazy<VisionReader> _reader = new(() => new VisionReader());
    private long? _session;
    private long? _readSequence;
    private VisionSnapshot? _read;
    private long? _observedSequence;
    private VisionSnapshot? _observed;
    private long? _pixelSequence;
    private ScriptPoint _pixelCoordinate;
    private (System.Drawing.Point Position, Color Color) _pixel;

    public void ResetObservation()
    {
        lock (_gate)
        {
            if (_reader.IsValueCreated)
                _reader.Value.Reset();
            _observed = null;
            _observedSequence = null;
        }
    }

    public VisionSnapshot? ReadLatest(out CaptureFrameInfo info) => Analyze(false, out info);

    public VisionSnapshot? ObserveLatest(out CaptureFrameInfo info) => Analyze(true, out info);

    private VisionSnapshot? Analyze(bool stabilize, out CaptureFrameInfo info)
    {
        lock (_gate)
        {
            if (!TryRead(stabilize ? _observedSequence : _readSequence, out var frame, out info))
                return null;
            using (frame)
            {
                if (frame is null)
                    return stabilize ? _observed : _read;

                if (stabilize)
                {
                    _observed = AutoVisionFrames.WithBitmap(frame,
                        bitmap => _reader.Value.Observe(bitmap, Environment.TickCount64));
                    _observedSequence = info.Sequence;
                    return _observed;
                }

                _read = AutoVisionFrames.WithBitmap(frame, _reader.Value.Read);
                _readSequence = info.Sequence;
                return _read;
            }
        }
    }

    public (System.Drawing.Point Position, Color Color)? ReadLatestPixel(ScriptPoint coordinate)
    {
        lock (_gate)
        {
            var cachedSequence = coordinate == _pixelCoordinate ? _pixelSequence : null;
            if (!TryRead(cachedSequence, out var frame, out var info))
                return null;
            using (frame)
            {
                if (frame is not null)
                {
                    _pixel = AutoVisionFrames.ReadPixel(frame, coordinate);
                    _pixelCoordinate = coordinate;
                    _pixelSequence = info.Sequence;
                }
                return _pixel;
            }
        }
    }

    private bool TryRead(long? cachedSequence, out Mat? frame, out CaptureFrameInfo info)
    {
        var available = readFrame(cachedSequence, out frame, out info);
        long? session = available ? info.Session : null;
        if (_session != session)
        {
            ResetObservation();
            _read = null;
            _readSequence = null;
            _pixelSequence = null;
            _session = session;
        }

        var debug = ExecutionObservationScope.Current;
        if (!available)
            debug?.FrameUnavailable();
        else if (frame is not null)
            debug?.Capture(frame, info.Sequence, info.CapturedAt);
        return available;
    }
}
