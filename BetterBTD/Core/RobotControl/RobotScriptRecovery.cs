using BetterBTD.Core.ScriptExecution;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.RobotControl;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Services.Start.Capture;
using BetterBTD.Services.Tasks.RobotControl;

namespace BetterBTD.Core.RobotControl;

// One live deployment per coordinator. Images never enter operation history or event streams.
internal sealed class RobotScriptRecovery
{
    private readonly object _gate = new();
    private sealed record Failure(string OperationId, string ScriptId, long Session, DeploymentRun Run,
        int Index, string? Kind, string Ticket, DateTimeOffset Expires, object? Screenshot);
    private Failure? _failure;
    private int? _round;
    private long _sequence;
    private bool _invalid;
    private string? _successor;
    private (string Parent, string Child, string Request, DateTimeOffset Expires)? _receipt;
    private Timer? _expiry;

    internal void Clear()
    {
        lock (_gate)
        {
            _failure = null;
            _receipt = null;
            _expiry?.Dispose();
            _expiry = null;
        }
    }

    internal void Capture(GameCaptureService capture, long session, string operationId, string scriptId,
        DeploymentRun run, ScriptExecutionFailureDetails failure)
    {
        object? image = null;
        try
        {
            if (capture.TryReadFrame(null, out var frame, out var info) && frame != null)
            {
                using (frame)
                    if (info.Session == session) image = RobotTaskHttpServer.EncodeScreenshot(frame, info);
            }
        }
        catch (Exception e) when (e is OpenCvSharp.OpenCVException or InvalidOperationException or ArgumentException)
        {
            System.Diagnostics.Trace.TraceWarning("Recovery frame unavailable: {0}", e.GetType().Name);
        }
        Save(operationId, scriptId, session, run, failure.StepIndex, image);
    }

    internal void Save(string operationId, string scriptId, long session, DeploymentRun run, int index, object? image)
    {
        lock (_gate)
        {
            _failure = new(operationId, scriptId, session, run, index, run.RetryKind(index),
                Guid.NewGuid().ToString("N"), DateTimeOffset.UtcNow.AddSeconds(90), image);
            _invalid = false;
            _round = null;
            _sequence = 0;
            _successor = null;
            _expiry?.Dispose();
            _expiry = new Timer(_ =>
            {
                lock (_gate)
                    if (_failure?.OperationId == operationId) Clear();
            }, null, TimeSpan.FromSeconds(90), Timeout.InfiniteTimeSpan);
        }
    }

    internal void Observe(RobotGameStateSnapshot state)
    {
        lock (_gate)
        {
            if (_failure == null || _successor != null || !state.IsFresh ||
                state.SourceFrameSequence is not long seq || seq <= _sequence) return;
            _sequence = seq;
            if (state.PageId is "home" or "social" or "coop_maps" or "coop_lobby" or "defeat" or
                "victory" or "victory_stats" or "loading" || state.PopupId == "coop_intro")
                _invalid = true;
            if (state.PageId == "battle" && state.Round is int round)
            {
                if (round < _round) _invalid = true;
                _round = round;
            }
        }
    }

    internal object? Describe(string id, bool image)
    {
        lock (_gate)
        {
            if (_receipt is { } receipt && receipt.Parent == id && receipt.Expires > DateTimeOffset.UtcNow)
                return new { operationId = id, successor = receipt.Child, requestId = receipt.Request };
            if (_failure is not { } f || f.OperationId != id) return null;
            if (DateTimeOffset.UtcNow >= f.Expires) { _failure = null; return null; }
            return new { f.OperationId, f.ScriptId, f.Run.Plan.PlanRevision, f.Index, f.Kind, f.Expires,
                ticket = _invalid || _successor != null || f.Kind == null ? null : f.Ticket,
                successor = _successor, screenshot = image ? f.Screenshot : null };
        }
    }

    internal bool TryResume(string ticket, string scriptId, string revision, long session,
        RobotGameStateSnapshot state, string? successor, out DeploymentRun? run, string requestId = "")
    {
        lock (_gate)
        {
            run = null;
            if (_failure is not { Kind: not null } f || _invalid || _successor != null ||
                f.Ticket != ticket || f.ScriptId != scriptId || f.Session != session ||
                f.Run.Plan.PlanRevision != revision || f.Expires <= DateTimeOffset.UtcNow ||
                state is not { IsFresh: true, UiState: GameUiStateId.InLevel, PageId: "battle",
                    PopupId: null, IsCoop: true, Round: not null, SourceFrameSequence: not null } ||
                state.IsPlacingMonkey == true || state.Round < _round || state.SourceFrameSequence < _sequence ||
                f.Run.RetryKind(f.Index) != f.Kind) return false;
            if (successor != null)
            {
                if (!f.Run.PrepareRetry(f.Index)) return false;
                _successor = successor;
                _receipt = (f.OperationId, successor, requestId, f.Expires);
            }
            run = f.Run;
            return true;
        }
    }
}
