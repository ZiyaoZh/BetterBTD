using BetterBTD.Models.AutoTasks;

namespace BetterBTD.Models.RobotControl;

public enum RobotTaskRunState
{
    Stopped,
    Starting,
    Listening,
    BusyWithUiAutomation,
    BusyWithRobotAction,
    Stopping
}

public enum RobotActionExecutionStatus
{
    Rejected,
    Running,
    Completed,
    Failed,
    Cancelled,
    TimedOut
}

public enum RobotActionParameterType
{
    String,
    Integer,
    Boolean,
    Enum,
    Object
}

public static class RobotActionErrorCodes
{
    public const string Ok = "Ok";
    public const string Busy = "Busy";
    public const string InvalidAction = "InvalidAction";
    public const string InvalidParameter = "InvalidParameter";
    public const string InvalidGameState = "InvalidGameState";
    public const string UiAutomationRequired = "UiAutomationRequired";
    public const string NotImplemented = "NotImplemented";
    public const string TaskNotRunning = "TaskNotRunning";
    public const string Failed = "Failed";
    public const string Cancelled = "Cancelled";
    public const string TimedOut = "TimedOut";
}

public sealed class RobotActionParameterDescriptor
{
    public required string Key { get; init; }

    public string DisplayName { get; init; } = string.Empty;

    public RobotActionParameterType Type { get; init; } = RobotActionParameterType.String;

    public bool IsRequired { get; init; } = true;

    public IReadOnlyList<string> AllowedValues { get; init; } = Array.Empty<string>();
}

public sealed class RobotActionMetadata
{
    public bool IsImplemented { get; init; } = true;

    public required string Key { get; init; }

    public required string DisplayName { get; init; }

    public string Description { get; init; } = string.Empty;

    public IReadOnlyList<RobotActionParameterDescriptor> Parameters { get; init; } =
        Array.Empty<RobotActionParameterDescriptor>();

    public IReadOnlyList<GameUiStateId> AllowedUiStates { get; init; } = Array.Empty<GameUiStateId>();

    public int TimeoutMs { get; init; } = 15000;
}

public sealed class RobotActionRequest
{
    public string RequestId { get; init; } = string.Empty;

    public string Action { get; init; } = string.Empty;

    public IReadOnlyDictionary<string, object?> Parameters { get; init; } =
        new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
}

public sealed class RobotActionPrecheckResult
{
    public bool CanExecute { get; init; }

    public string Code { get; init; } = RobotActionErrorCodes.Ok;

    public string Message { get; init; } = string.Empty;

    public IReadOnlyDictionary<string, object?> Data { get; init; } =
        new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);

    public static RobotActionPrecheckResult Success(string message = "")
    {
        return new RobotActionPrecheckResult
        {
            CanExecute = true,
            Code = RobotActionErrorCodes.Ok,
            Message = message
        };
    }

    public static RobotActionPrecheckResult Reject(
        string code,
        string message,
        IReadOnlyDictionary<string, object?>? data = null)
    {
        return new RobotActionPrecheckResult
        {
            CanExecute = false,
            Code = string.IsNullOrWhiteSpace(code) ? RobotActionErrorCodes.Failed : code,
            Message = message ?? string.Empty,
            Data = data ?? new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        };
    }
}

public sealed class RobotActionResult
{
    public required RobotActionExecutionStatus Status { get; init; }

    public string Code { get; init; } = RobotActionErrorCodes.Ok;

    public string Message { get; init; } = string.Empty;

    public IReadOnlyDictionary<string, object?> Data { get; init; } =
        new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);

    public static RobotActionResult Completed(
        string message,
        IReadOnlyDictionary<string, object?>? data = null)
    {
        return new RobotActionResult
        {
            Status = RobotActionExecutionStatus.Completed,
            Code = RobotActionErrorCodes.Ok,
            Message = message ?? string.Empty,
            Data = data ?? new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        };
    }

    public static RobotActionResult Failed(
        string code,
        string message,
        IReadOnlyDictionary<string, object?>? data = null)
    {
        return new RobotActionResult
        {
            Status = RobotActionExecutionStatus.Failed,
            Code = string.IsNullOrWhiteSpace(code) ? RobotActionErrorCodes.Failed : code,
            Message = message ?? string.Empty,
            Data = data ?? new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        };
    }
}

public sealed class RobotActionProgress
{
    public IReadOnlyDictionary<string, object?> Data { get; set; } = new Dictionary<string, object?>();

    public string OperationId { get; init; } = string.Empty;

    public string Action { get; init; } = string.Empty;

    public RobotActionExecutionStatus Status { get; init; } = RobotActionExecutionStatus.Running;

    public double? ProgressPercent { get; init; }

    public string Message { get; init; } = string.Empty;

    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.UtcNow;
}

public sealed record RobotControlSnapshot(
    string Id, string? InstanceId, System.Drawing.Rectangle Bounds,
    string Availability, bool CanClick, System.Text.Json.JsonElement? Value)
{
    internal static RobotControlSnapshot From(Btd6.AutoVision.VisionControl control)
    {
        var bounds = control.Bounds;
        var clickable = control.CanClick && control.Availability != "locked" &&
            bounds.Width > 0 && bounds.Height > 0 &&
            bounds.X + bounds.Width / 2d is >= 0 and < 1920 &&
            bounds.Y + bounds.Height / 2d is >= 0 and < 1080;
        return new(control.Id, control.InstanceId, bounds, control.Availability, clickable,
            control.Value.ValueKind == System.Text.Json.JsonValueKind.Undefined ? null : control.Value);
    }
}

public sealed record RobotLobbySnapshot(string? Map, string? Difficulty, string? Mode, string? Partition,
    IReadOnlyDictionary<string, string?> Slots, int? Joined, int? Capacity, bool? ReadyAvailable,
    bool? Loading, IReadOnlyList<string> HostEvidence)
{
    internal static RobotLobbySnapshot From(IReadOnlyList<RobotControlSnapshot> controls)
    {
        RobotControlSnapshot? Find(string id) => controls.FirstOrDefault(c => c.Id == id);
        string? Value(string id) => Find(id)?.Value is { ValueKind: System.Text.Json.JsonValueKind.String } value
            ? value.GetString() : null;

        var slots = Enumerable.Range(1, 4).ToDictionary(i => $"slot{i}", i => Value($"slot{i}"));
        var complete = slots.Values.All(v => v is "waiting" or "occupied" or "closed");
        var host = controls.Where(c => c.CanClick && c.Id is "changeMap" or "public" or
            "closeSlot3" or "closeSlot4" or "enableSlot3" or "enableSlot4").Select(c => c.Id).ToArray();
        return new(Value("currentMap"), Value("difficulty"), Value("mode"), Value("partition"), slots,
            complete ? slots.Values.Count(v => v == "occupied") : null,
            complete ? slots.Values.Count(v => v != "closed") : null, Find("ready")?.CanClick,
            controls.Count == 0 ? true : complete ? false : null, host);
    }
}

public sealed class RobotGameStateSnapshot
{
    public DateTimeOffset? ValidUntil { get; init; }
    public bool IsFresh => ValidUntil > DateTimeOffset.UtcNow;
    public int? Gold { get; init; }
    public int? Round { get; init; }
    public bool? IsPlacingMonkey { get; init; }
    public bool? IsPaused { get; init; }
    public bool? IsCoop { get; init; }
    public RobotLobbySnapshot? Lobby { get; init; }

    public IReadOnlyList<RobotControlSnapshot> Controls { get; init; } = [];

    public DateTimeOffset CapturedAt { get; init; } = DateTimeOffset.UtcNow;

    public long? SourceFrameSequence { get; init; }

    public string? VisionStatus { get; init; }

    public string? PageId { get; init; }

    public string? PopupId { get; init; }

    public GameUiStateId UiState { get; init; } = GameUiStateId.Unknown;

    public double Confidence { get; init; }

    public string Summary { get; init; } = string.Empty;

    public static RobotGameStateSnapshot From(GameUiSnapshot? snapshot)
    {
        if (snapshot is null)
        {
            return new RobotGameStateSnapshot
            {
                UiState = GameUiStateId.Unknown,
                Confidence = 0d,
                Summary = "No game UI state has been captured yet."
            };
        }

        var vision = snapshot.Vision is { Status: "recognized" } recognized ? recognized : null;
        var page = vision?.PageId;
        var controls = vision is not null
            ? vision.Controls.Select(RobotControlSnapshot.From).ToArray() : [];
        var battle = page == "battle" && snapshot.Vision?.PopupId is null;
        var stage = battle && snapshot.StageState?.CapturedAt == snapshot.CapturedAt ? snapshot.StageState : null;
        return new RobotGameStateSnapshot
        {
            ValidUntil = snapshot.ValidUntil,
            Gold = stage?.Gold,
            Round = stage?.Round,
            IsPlacingMonkey = stage?.IsPlacingMonkey,
            IsPaused = page == "pause" ? true : battle ? false : null,
            IsCoop = page is "coop_lobby" or "coop_maps" || vision?.PopupId is "coop_intro" or "coop_exit_confirm" or "coop_reconnecting" or "coop_rejoin_confirm" or "coop_abandon_confirm" ||
                controls.Any(c => c.Id is "coopPanel" or "closeCoopPanel" or "giveCash" or "playerDisconnected")
                ? true : null,
            Lobby = page == "coop_lobby" && snapshot.Vision?.PopupId is null ? RobotLobbySnapshot.From(controls) : null,
            CapturedAt = snapshot.CapturedAt,
            SourceFrameSequence = snapshot.SourceFrameSequence > 0 ? snapshot.SourceFrameSequence : null,
            VisionStatus = snapshot.Vision?.Status,
            PageId = snapshot.Vision?.PageId,
            PopupId = snapshot.Vision?.PopupId,
            Controls = controls,
            UiState = snapshot.State,
            Confidence = snapshot.State == GameUiStateId.Unknown ? 0d : 1d,
            Summary = snapshot.Summary
        };
    }
}

public sealed class RobotOperationSnapshot
{
    public IReadOnlyDictionary<string, object?> Data { get; set; } = new Dictionary<string, object?>();

    public bool CancellationRequested { get; set; }

    public string OperationId { get; set; } = string.Empty;

    public string Action { get; set; } = string.Empty;

    public RobotActionExecutionStatus Status { get; set; } = RobotActionExecutionStatus.Running;

    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset LastUpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public string Code { get; set; } = RobotActionErrorCodes.Ok;

    public string Message { get; set; } = string.Empty;

    public double? ProgressPercent { get; set; }

    public RobotGameStateSnapshot GameState { get; set; } = new();

    public RobotOperationSnapshot Clone()
    {
        return new RobotOperationSnapshot
        {
            Data = Data,
            CancellationRequested = CancellationRequested,
            OperationId = OperationId,
            Action = Action,
            Status = Status,
            StartedAt = StartedAt,
            LastUpdatedAt = LastUpdatedAt,
            Code = Code,
            Message = Message,
            ProgressPercent = ProgressPercent,
            GameState = GameState
        };
    }
}

public sealed class RobotTaskStatusSnapshot
{
    public bool IsRunning { get; init; }

    public RobotTaskRunState RunState { get; init; } = RobotTaskRunState.Stopped;

    public string ListeningUrl { get; init; } = string.Empty;

    public RobotOperationSnapshot? CurrentOperation { get; init; }

    public RobotActionResponse? LastResult { get; init; }

    public RobotGameStateSnapshot GameState { get; init; } = new();

    public DateTimeOffset LastUpdatedAt { get; init; } = DateTimeOffset.UtcNow;
}

public sealed class RobotActionResponse
{
    public string RequestId { get; init; } = string.Empty;

    public string OperationId { get; init; } = string.Empty;

    public string Action { get; init; } = string.Empty;

    public bool Accepted { get; init; }

    public RobotActionExecutionStatus Status { get; init; } = RobotActionExecutionStatus.Rejected;

    public string Code { get; init; } = RobotActionErrorCodes.Ok;

    public string Message { get; init; } = string.Empty;

    public IReadOnlyDictionary<string, object?> Data { get; init; } =
        new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);

    public RobotGameStateSnapshot State { get; init; } = new();
}
