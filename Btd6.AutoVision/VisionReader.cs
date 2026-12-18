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
    /// <summary>Samples a 1920 × 1080 script coordinate, rounded to the nearest pixel and clamped to the frame.</summary>
    public static (Point Position, Color Color) ReadPixel(Bitmap frame, double x, double y)
    {
        ArgumentNullException.ThrowIfNull(frame);
        var px = (int)Math.Clamp(Math.Round(x / Area.ReferenceWidth * frame.Width), 0, frame.Width - 1);
        var py = (int)Math.Clamp(Math.Round(y / Area.ReferenceHeight * frame.Height), 0, frame.Height - 1);
        return (new Point(px, py), frame.GetPixel(px, py));
    }

    /// <summary>Reads the XP balance and the selected upgrade price on a normalized inventory frame.</summary>
    public static (int Balance, int Cost)? ReadUpgradeXp(Bitmap image)
    {
        if (image.Size != new Size(1280, 720)) return null;
        if (BattleNumbers.ReadXp(image, true) is not int balance ||
            BattleNumbers.ReadXp(image, false) is not int cost || cost <= 0) return null;
        return (balance, cost);
    }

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
