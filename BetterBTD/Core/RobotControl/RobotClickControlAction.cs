using BetterBTD.Core.AutoTasks.Runtime;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.RobotControl;

namespace BetterBTD.Core.RobotControl;

internal sealed class RobotClickControlAction : IRobotGameAction
{
    public string Key => RobotGameActionCatalog.ClickControl;

    public RobotActionMetadata Metadata { get; } = new()
    {
        Key = RobotGameActionCatalog.ClickControl,
        DisplayName = "Click control",
        Description = "Click one recognized control and observe the next frame.",
        Parameters =
        [
            new() { Key = "controlId", DisplayName = "Control ID" },
            new() { Key = "instanceId", DisplayName = "Instance ID", IsRequired = false },
            new() { Key = "pageId", DisplayName = "Expected page ID", IsRequired = false },
            new() { Key = "popupId", DisplayName = "Expected popup ID (empty for none)", IsRequired = false }
        ],
        TimeoutMs = 5000
    };

    public Task<RobotActionPrecheckResult> CheckAsync(
        RobotActionContext context, RobotActionRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Resolve(context.CurrentSnapshot, request, out _));
    }

    internal static RobotActionPrecheckResult Resolve(
        GameUiSnapshot snapshot, RobotActionRequest request, out RobotControlSnapshot? target)
    {
        target = null;
        var parameters = request.Parameters;
        if (!RobotActionParameterReader.TryGetString(parameters, "controlId", out var id) || id.Length == 0)
            return RobotActionPrecheckResult.Reject(RobotActionErrorCodes.InvalidParameter, "Missing controlId.");

        bool Matches(string key, string? actual) => !parameters.ContainsKey(key) ||
            (RobotActionParameterReader.TryGetString(parameters, key, out var expected) &&
             expected == (actual ?? string.Empty));

        var state = RobotGameStateSnapshot.From(snapshot);
        if (!Matches("pageId", state.PageId) || !Matches("popupId", state.PopupId))
            return RobotActionPrecheckResult.Reject(RobotActionErrorCodes.InvalidGameState, "Page or popup changed.");

        var candidates = state.Controls.Where(c => c.Id == id && Matches("instanceId", c.InstanceId)).Take(2).ToArray();
        if (candidates.Length > 1)
            return RobotActionPrecheckResult.Reject(RobotActionErrorCodes.InvalidParameter, "Ambiguous control. Specify a unique instanceId.");
        if (candidates.Length == 0 || !candidates[0].CanClick)
            return RobotActionPrecheckResult.Reject(RobotActionErrorCodes.InvalidGameState, "Control is absent or unavailable.");

        target = candidates[0];
        return RobotActionPrecheckResult.Success();
    }

    public async Task<RobotActionResult> ExecuteAsync(
        RobotActionContext context, RobotActionRequest request, IProgress<RobotActionProgress> progress,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        context.InputSimulation.PrepareTargetWindowForInput();
        var current = await context.GameUiState.CaptureSnapshotAsync(cancellationToken).ConfigureAwait(false);
        context.ObservedSnapshot = current;
        var initial = context.CurrentSnapshot.Vision;
        if (initial?.PageId != current.Vision?.PageId || initial?.PopupId != current.Vision?.PopupId)
            return RobotActionResult.Failed(RobotActionErrorCodes.InvalidGameState, "Page or popup changed before click.");

        var check = Resolve(current, request, out var control);
        if (control is null)
            return RobotActionResult.Failed(check.Code, check.Message);
        Resolve(context.CurrentSnapshot, request, out var original);
        if (original is null || original.InstanceId != control.InstanceId)
            return RobotActionResult.Failed(RobotActionErrorCodes.InvalidGameState, "Control instance changed before click.");

        var bounds = control.Bounds;
        cancellationToken.ThrowIfCancellationRequested();
        context.InputSimulation.ClickMouseAtScriptCoordinate(bounds.X + bounds.Width / 2d, bounds.Y + bounds.Height / 2d);
        context.ObservedSnapshot = await ObserveAfterClickAsync(
            context.GameUiState, current.SourceFrameSequence, DateTimeOffset.UtcNow, cancellationToken).ConfigureAwait(false);
        return RobotActionResult.Completed("Click sent. Inspect the observed state to verify its effect.");
    }

    internal static async Task<GameUiSnapshot> ObserveAfterClickAsync(
        IGameUiStateService service, long sequence, DateTimeOffset clickedAt, CancellationToken cancellationToken)
    {
        while (true)
        {
            await Task.Delay(60, cancellationToken).ConfigureAwait(false);
            var observed = await service.CaptureSnapshotAsync(cancellationToken).ConfigureAwait(false);
            if (observed.SourceFrameSequence > sequence && observed.CapturedAt > clickedAt)
                return observed;
        }
    }
}
