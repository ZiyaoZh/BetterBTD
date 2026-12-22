using System.Windows;
using BetterBTD.Models.ScriptExecution;
using System.Windows.Threading;
using BetterBTD.Core.ScriptExecution;
using BetterBTD.Services.Tasks.CaptureAnalysis;
using BetterBTD.Views.Windows.Overlay;

namespace BetterBTD.Services.Start.Capture;

// Only the dispatcher owns the element and timer. Progress supplies immutable snapshots.
internal sealed class DeploymentOverlay : IDisposable
{
    private static DeploymentOverlay? _current;
    private readonly Guid _id = Guid.NewGuid();
    private readonly DeploymentPlan _plan;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly DeploymentRun? _run;
    private readonly ScriptExecutionSession? _execution;
    private DeploymentOverlayElement? _element;
    private DateTimeOffset? _visibleUntil;
    private Task<byte[]>? _png;

    internal static async Task<byte[]?> CaptureAsync(CancellationToken token)
    {
        var overlay = Volatile.Read(ref _current);
        if (overlay == null) return null;
        return await overlay._timer.Dispatcher.InvokeAsync(overlay.ReadPngAsync,
            DispatcherPriority.Background, token).Task.Unwrap().WaitAsync(token).ConfigureAwait(false);
    }

    private bool CanExport => _current == this && _visibleUntil > DateTimeOffset.UtcNow &&
        (_execution == null || _execution.RunState == ScriptExecutionRunState.Running) &&
        GameCaptureService.Instance.IsRunning;

    private async Task<byte[]?> ReadPngAsync()
    {
        if (!CanExport || _element == null) return null;
        var element = _element;
        var bytes = await (_png ??= element.RenderPngAsync());
        return CanExport && element == _element ? bytes : null;
    }

    private bool _reading;
    private bool _entered;
    private long? _session;

    private DeploymentOverlay(DeploymentPlan plan, DeploymentRun? run, ScriptExecutionSession? execution)
    {
        _plan = plan;
        _run = run;
        _execution = execution;
        _timer.Tick += Refresh;
        _timer.Start();
    }

    public static DeploymentOverlay? OpenPreview(DeploymentPlan plan) => Open(plan, null, null);

    public static DeploymentOverlay? Follow(DeploymentRun run, ScriptExecutionSession execution) =>
        Open(run.Plan, run, execution);

    private static DeploymentOverlay? Open(DeploymentPlan plan, DeploymentRun? run, ScriptExecutionSession? execution)
    {
        return Application.Current?.Dispatcher.Invoke(() =>
        {
            if (run == null && _current?._run != null) return null;
            _current?.Dispose();
            return _current = new DeploymentOverlay(plan, run, execution);
        });
    }

    public static void ClearPreview() => Application.Current?.Dispatcher.Invoke(() =>
    {
        if (_current is { _run: null }) _current.Dispose();
    });

    private async void Refresh(object? sender, EventArgs args)
    {
        if (_reading) return;
        _reading = true;
        try
        {
            var (vision, info) = await Task.Run(() =>
            {
                var frame = CaptureVisionSession.Shared.ReadLatest(out var metadata);
                return (frame, metadata);
            });
            if (_current != this) return;
            var mask = MaskWindowService.Instance;
            if (vision != null) _session ??= info.Session;
            if (!GameCaptureService.Instance.IsRunning || (vision != null && _session != info.Session) ||
                (_entered && vision is { Status: "recognized", PageId: not ("battle" or "pause") }) ||
                vision?.PopupId is "victory" or "defeat")
            {
                Dispose();
                return;
            }
            if (_execution is { RunState: not ScriptExecutionRunState.Running } ||
                vision is not { Status: "recognized", PageId: "battle", PopupId: null } ||
                info.ValidUntil <= DateTimeOffset.UtcNow || !mask.TryShowTargetOverlay(out Models.GameWindowInfo window) ||
                !GameCaptureService.Instance.TryGetCurrentWindowInfo(out var captured) || captured.Handle != window.Handle)
            {
                _visibleUntil = null;
                mask.RemoveElement(_id);
                return;
            }
            _entered = true;
            var markers = DeploymentMarker.Build(_plan, _run?.Snapshot()).ToArray();
            if (_element == null || !_element.Matches(markers, window.ClientWidth, window.ClientHeight))
            {
                _element = new DeploymentOverlayElement(_id, markers, window.ClientWidth, window.ClientHeight);
                _png = null;
            }
            _visibleUntil = markers.Length == 0 ? null : info.ValidUntil;
            mask.ShowElement(_element);
        }
        finally
        {
            _reading = false;
        }
    }

    public void Dispose() => _timer.Dispatcher.Invoke(() =>
    {
        _timer.Stop();
        _timer.Tick -= Refresh;
        MaskWindowService.Instance.RemoveElement(_id);
        if (_current == this) _current = null;
    });
}
