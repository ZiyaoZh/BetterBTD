using System.Text.Json;
using System.Text.Json.Serialization;

namespace Btd6.AutoVision;

public sealed record VisionControl(string Id, string? InstanceId, Rectangle Bounds, string Availability,
    bool CanClick, JsonElement Value);

public sealed record VisionSnapshot(string Status, string? PageId, string? PopupId, IReadOnlyList<VisionControl> Controls)
{
    internal Detection? StableDetection { get; init; }
}

/// <summary>Processes caller-owned frames from one capture session. Call serially in capture order.</summary>
public sealed class VisionReader
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };
    private readonly Recognizer recognizer;
    private readonly RecognitionState state = new();

    public VisionReader(string? dataDirectory = null)
    {
        dataDirectory ??= Path.Combine(AppContext.BaseDirectory, "data");
        recognizer = new Recognizer(Path.Combine(dataDirectory, "recognition.json"),
            Path.Combine(dataDirectory, "recognition.bin.gz"));
    }

    public VisionSnapshot Read(Bitmap frame)
    {
        var detection = recognizer.Recognize(frame);
        string status = detection switch { null => "unknown", { Id: "loading" } => "loading", _ => "recognized" };
        return Snapshot(status, detection);
    }

    /// <summary>Pass monotonic time in milliseconds and a distinct frame for each observation.</summary>
    public VisionSnapshot Observe(Bitmap frame, long timestampMilliseconds)
    {
        var (status, detection) = state.Observe(recognizer.Recognize(frame), timestampMilliseconds);
        return Snapshot(status switch
        {
            "已识别" => "recognized",
            "正在加载" => "loading",
            "画面切换中" => "transitioning",
            "未识别" => "unknown",
            _ => throw new InvalidOperationException(status)
        }, detection) with { StableDetection = detection };
    }

    public void Reset() => state.Reset();

    private static VisionSnapshot Snapshot(string status, Detection? detection)
    {
        var controls = detection?.ActiveContainer?.Observe(detection).Select(control =>
            new VisionControl(control.Definition.Id, control.InstanceId,
                new Rectangle(control.Bounds.X, control.Bounds.Y, control.Bounds.W, control.Bounds.H),
                JsonNamingPolicy.CamelCase.ConvertName(control.Availability.ToString()), control.CanClick,
                JsonSerializer.SerializeToElement(control.Value, Json))).ToArray() ?? [];
        return new VisionSnapshot(status, detection?.Id, detection?.PopupId, controls);
    }
}
