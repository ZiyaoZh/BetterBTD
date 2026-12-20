using System.Windows;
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
    private volatile DeploymentSnapshot? _snapshot;
    private volatile bool _paused;
    private bool _reading;
    private bool _entered;
    private long? _session;
    private readonly bool _preview;

    private DeploymentOverlay(DeploymentPlan plan, bool preview)
    {
        _plan = plan;
        _preview = preview;
        _timer.Tick += Refresh;
        _timer.Start();
    }

    public static DeploymentOverlay? Open(DeploymentPlan plan, bool preview)
    {
        return Application.Current?.Dispatcher.Invoke(() =>
        {
            if (preview && _current is { _preview: false }) return null;
            _current?.Dispose();
            return _current = new DeploymentOverlay(plan, preview);
        });
    }

    public static void ClearPreview() => Application.Current?.Dispatcher.Invoke(() =>
    {
        if (_current is { _preview: true }) _current.Dispose();
    });

    public void Update(DeploymentSnapshot snapshot, bool paused)
    {
        _snapshot = snapshot;
        _paused = paused;
    }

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
            if (_paused || vision is not { Status: "recognized", PageId: "battle", PopupId: null } ||
                info.ValidUntil <= DateTimeOffset.UtcNow || !mask.TryShowTargetOverlay(out Models.GameWindowInfo window) ||
                !GameCaptureService.Instance.TryGetCurrentWindowInfo(out var captured) || captured.Handle != window.Handle)
            {
                mask.RemoveElement(_id);
                return;
            }
            _entered = true;
            mask.ShowElement(new DeploymentOverlayElement(_id, DeploymentMarker.Build(_plan, _snapshot).ToArray(),
                window.ClientWidth, window.ClientHeight));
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
