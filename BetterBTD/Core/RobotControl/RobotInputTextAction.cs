using System.Text.Json;
using System.Windows.Input;
using BetterBTD.Core.Config;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.RobotControl;

namespace BetterBTD.Core.RobotControl;

internal sealed class RobotInputTextAction : IRobotGameAction
{
    private readonly RobotClickControlAction _click = new();

    public string Key => RobotGameActionCatalog.InputText;

    public RobotActionMetadata Metadata { get; } = new()
    {
        Key = RobotGameActionCatalog.InputText,
        DisplayName = "Input text",
        Description = "Replace a room code or map search query without submitting it.",
        Parameters =
        [
            new() { Key = "pageId", DisplayName = "Expected page ID" },
            new() { Key = "controlId", DisplayName = "Text field ID" },
            new() { Key = "text", DisplayName = "Single-line text" }
        ],
        TimeoutMs = 5000
    };

    internal static RobotActionPrecheckResult Validate(GameUiSnapshot snapshot, RobotActionRequest request,
        out string text)
    {
        var parameters = request.Parameters;
        text = parameters.GetValueOrDefault("text") switch
        {
            string s => s,
            JsonElement { ValueKind: JsonValueKind.String } json => json.GetString() ?? string.Empty,
            _ => string.Empty
        };
        if (string.IsNullOrWhiteSpace(text) || text.Length > 64 ||
            text.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029'))
            return RobotActionPrecheckResult.Reject(RobotActionErrorCodes.InvalidParameter,
                "Expected 1-64 characters of single-line text.");

        RobotActionParameterReader.TryGetString(parameters, "pageId", out var page);
        RobotActionParameterReader.TryGetString(parameters, "controlId", out var id);
        switch (page, id)
        {
            case ("coop_join", "code"):
                if (!text.All(char.IsAsciiLetterOrDigit))
                    return RobotActionPrecheckResult.Reject(RobotActionErrorCodes.InvalidParameter,
                        "Room codes must contain ASCII letters or digits only.");
                text = text.ToUpperInvariant();
                break;
            case ("maps" or "coop_maps", "searchQuery"):
                break;
            default:
                return RobotActionPrecheckResult.Reject(RobotActionErrorCodes.InvalidParameter,
                    "Expected coop_join/code, maps/searchQuery or coop_maps/searchQuery.");
        }

        return ResolveField(snapshot, request, out _);
    }

    private static RobotActionPrecheckResult ResolveField(GameUiSnapshot snapshot, RobotActionRequest request,
        out RobotControlSnapshot? field)
    {
        field = null;
        if (!string.IsNullOrEmpty(snapshot.Vision?.PopupId))
            return RobotActionPrecheckResult.Reject(RobotActionErrorCodes.InvalidGameState, "Popup covers text field.");
        return RobotClickControlAction.Resolve(snapshot, request, out field);
    }

    public Task<RobotActionPrecheckResult> CheckAsync(RobotActionContext context, RobotActionRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Validate(context.CurrentSnapshot, request, out _));
    }

    public async Task<RobotActionResult> ExecuteAsync(RobotActionContext context, RobotActionRequest request,
        IProgress<RobotActionProgress> progress, CancellationToken cancellationToken = default)
    {
        var check = Validate(context.CurrentSnapshot, request, out var text);
        if (!check.CanExecute)
            return RobotActionResult.Failed(check.Code, check.Message);

        var input = context.InputSimulation;
        if (!input.TryGetTargetWindowInfo(out var window))
            return RobotActionResult.Failed(RobotActionErrorCodes.InvalidGameState, "No game window.");
        var click = await _click.ExecuteAsync(context, request, progress, cancellationToken).ConfigureAwait(false);
        if (click.Status != RobotActionExecutionStatus.Completed)
            return click;

        var focused = context.ObservedSnapshot;
        cancellationToken.ThrowIfCancellationRequested();
        if (focused is null || !ResolveField(focused, request, out _).CanExecute || !input.IsTargetForeground(window.Handle))
            return RobotActionResult.Failed(RobotActionErrorCodes.InvalidGameState, "Text field or window changed.");

        input.PressCombination(ModifierKeys.Control, KeyId.A);
        var selected = await RobotClickControlAction.ObserveAfterClickAsync(context.GameUiState,
            focused.SourceFrameSequence, DateTimeOffset.UtcNow, cancellationToken).ConfigureAwait(false);
        context.ObservedSnapshot = selected;
        cancellationToken.ThrowIfCancellationRequested();
        if (!ResolveField(selected, request, out _).CanExecute || !input.IsTargetForeground(window.Handle))
            return RobotActionResult.Failed(RobotActionErrorCodes.InvalidGameState, "Text field or window changed.");
        input.EnterText(text);

        // Rendering may lag behind input. Retry observation only, never the keystrokes.
        var sentAt = DateTimeOffset.UtcNow;
        var sequence = selected.SourceFrameSequence;
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var observed = await RobotClickControlAction.ObserveAfterClickAsync(context.GameUiState,
                sequence, sentAt, cancellationToken).ConfigureAwait(false);
            context.ObservedSnapshot = observed;
            if (!ResolveField(observed, request, out var field).CanExecute)
                return RobotActionResult.Failed(RobotActionErrorCodes.InvalidGameState, "Text field changed after input.");
            if (field?.Value is { ValueKind: JsonValueKind.String } value && value.GetString() == "已输入")
                return RobotActionResult.Completed("Field is non-empty. Exact text was not verified.");
            sequence = observed.SourceFrameSequence;
        }
        return RobotActionResult.Failed(RobotActionErrorCodes.Failed, "Could not confirm non-empty text.");
    }
}
