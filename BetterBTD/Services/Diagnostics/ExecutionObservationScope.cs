using System.Runtime.InteropServices;
using OpenCvSharp;

namespace BetterBTD.Services.Diagnostics;

internal sealed class ExecutionObservationScope : IDisposable
{
    private static readonly AsyncLocal<ExecutionObservationScope?> Ambient = new();
    private readonly ExecutionObservationScope? _parent;
    private string _step = "Execution";
    private Evidence? _evidence;

    private ExecutionObservationScope(ExecutionObservationScope? parent) => _parent = parent;

    public static ExecutionObservationScope? Current => Ambient.Value;

    public static ExecutionObservationScope? Begin(bool enabled, bool isolated = false)
    {
        if (!enabled && isolated)
            Ambient.Value = null;
        if (!enabled || (Current is not null && !isolated))
            return null;

        return Ambient.Value = new ExecutionObservationScope(Current);
    }

    // Evidence crosses the bounded navigation channel with the snapshot that consumed it.
    // Managed pixels let discarded channel entries release their data without a native lease.
    internal sealed record Evidence(byte[]? Pixels, int Width, int Height, MatType Type,
        long Sequence, DateTimeOffset CapturedAt, string Result);

    public Evidence? GetEvidence() => _evidence;
    public void UseEvidence(Evidence? evidence) => _evidence = evidence;

    public void Reset(string step)
    {
        _step = step;
        _evidence = null;
    }

    public void Capture(Mat frame, long sequence, DateTimeOffset capturedAt)
    {
        if (_evidence is { Pixels: not null } previous && previous.Sequence == sequence &&
            previous.CapturedAt == capturedAt)
            return;

        var stride = checked(frame.Width * frame.ElemSize());
        var pixels = GC.AllocateUninitializedArray<byte>(checked(stride * frame.Height));
        if (frame.IsContinuous())
            Marshal.Copy(frame.Data, pixels, 0, pixels.Length);
        else
            for (var y = 0; y < frame.Height; y++)
                Marshal.Copy(frame.Ptr(y), pixels, y * stride, stride);

        _evidence = new Evidence(pixels, frame.Width, frame.Height, frame.Type(), sequence, capturedAt,
            "Recognition started");
    }

    public void Describe(string result)
    {
        if (_evidence is { } evidence)
            _evidence = evidence with { Result = result };
    }

    public void FrameUnavailable()
    {
        const string message = "Frame acquisition failed";
        if (_evidence is { Pixels: not null } previous)
        {
            if (!previous.Result.StartsWith(message, StringComparison.Ordinal))
                Describe($"{message}; last valid observation: {previous.Result}");
        }
        else
            _evidence = new Evidence(null, 0, 0, default, 0, default, message);
    }

    public string WriteTo(string directory)
    {
        var evidence = _evidence;
        var metadata = $"ObservationStep={_step}{Environment.NewLine}ObservationResult={evidence?.Result ?? "No observation in this step"}";
        if (evidence?.Pixels is not { } pixels)
            return metadata;

        metadata += $"{Environment.NewLine}SourceFrameSequence={evidence.Sequence}{Environment.NewLine}CapturedAt={evidence.CapturedAt:O}";
        try
        {
            using var frame = Mat.FromPixelData(evidence.Height, evidence.Width, evidence.Type, pixels);
            var saved = Cv2.ImWrite(Path.Combine(directory, "observation.png"), frame);
            return metadata + Environment.NewLine + (saved ? "ObservationImage=observation.png" : "ObservationImage=Encoding failed");
        }
        catch (Exception ex) when (ex is OpenCVException or IOException or UnauthorizedAccessException)
        {
            return $"{metadata}{Environment.NewLine}ObservationImage={ex.Message}";
        }
    }

    public void Dispose()
    {
        _evidence = null;
        Ambient.Value = _parent;
    }
}
