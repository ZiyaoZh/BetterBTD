using BetterBTD.Core.AutoTasks.Runtime;
using BetterBTD.Models.AutoTasks;
using WpfPoint = System.Windows.Point;

namespace BetterBTD.Core.AutoTasks;

public sealed class AutoTaskPauseSettingsSnapshot
{
    public bool? DragAndDropSelected { get; init; }

    public WpfPoint? DragAndDropCoordinate { get; init; }

    public bool? AutoStartEnabled { get; init; }

    public WpfPoint? AutoStartCoordinate { get; init; }

    public bool? DisableFineTuningEnabled { get; init; }

    public WpfPoint? DisableFineTuningCoordinate { get; init; }

    public bool? GameHintsEnabled { get; init; }

    public WpfPoint? GameHintsCoordinate { get; init; }

    public WpfPoint? ResumeCoordinate { get; init; }

    public long SourceFrameSequence { get; init; }

    public DateTimeOffset CapturedAt { get; init; } = DateTimeOffset.UtcNow;

    public bool HasCompleteRequiredSettings =>
        DragAndDropSelected.HasValue && DragAndDropCoordinate.HasValue &&
        AutoStartEnabled.HasValue && AutoStartCoordinate.HasValue &&
        DisableFineTuningEnabled.HasValue && DisableFineTuningCoordinate.HasValue &&
        GameHintsEnabled.HasValue && GameHintsCoordinate.HasValue;
}

public sealed class AutoTaskPreScriptCheckResult
{
    public bool Succeeded { get; init; }

    public string Checkpoint { get; init; } = string.Empty;

    public string Message { get; init; } = string.Empty;

    public int Attempt { get; init; }

    public int AdjustedSettingCount { get; init; }

    public static AutoTaskPreScriptCheckResult Ok(string message, int adjustedSettingCount) => new()
    {
        Succeeded = true,
        Checkpoint = "PreScriptSettingsCheck",
        Message = message,
        AdjustedSettingCount = adjustedSettingCount
    };

    public static AutoTaskPreScriptCheckResult Fail(string checkpoint, string message, int attempt) => new()
    {
        Succeeded = false,
        Checkpoint = checkpoint,
        Message = message,
        Attempt = attempt
    };
}

public interface IAutoTaskPauseSettingsRuntime
{
    Task<AutoTaskPauseSettingsSnapshot?> ReadPauseSettingsAsync(CancellationToken cancellationToken = default);

    Task<bool?> GetIsInLevelAsync(CancellationToken cancellationToken = default);

    void PressEscape();

    void ClickScriptCoordinate(WpfPoint coordinate);
}

public sealed class AutoTaskPreScriptSettingsChecker : IAutoTaskPreScriptSettingsChecker
{
    private const int DefaultPollIntervalMilliseconds = 100;
    private const int DefaultOpenPauseAttemptTimeoutMilliseconds = 2000;
    private const int DefaultToggleConfirmTimeoutMilliseconds = 1500;
    private const int DefaultClosePauseAttemptTimeoutMilliseconds = 1500;
    private const int DefaultMaxAttempts = 3;

    private readonly IAutoTaskPauseSettingsRuntime _runtime;
    private readonly int _pollIntervalMilliseconds;
    private readonly int _openPauseAttemptTimeoutMilliseconds;
    private readonly int _toggleConfirmTimeoutMilliseconds;
    private readonly int _closePauseAttemptTimeoutMilliseconds;
    private readonly int _maxAttempts;

    public AutoTaskPreScriptSettingsChecker(
        IAutoTaskPauseSettingsRuntime runtime,
        int pollIntervalMilliseconds = DefaultPollIntervalMilliseconds,
        int openPauseAttemptTimeoutMilliseconds = DefaultOpenPauseAttemptTimeoutMilliseconds,
        int toggleConfirmTimeoutMilliseconds = DefaultToggleConfirmTimeoutMilliseconds,
        int closePauseAttemptTimeoutMilliseconds = DefaultClosePauseAttemptTimeoutMilliseconds,
        int maxAttempts = DefaultMaxAttempts)
    {
        _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        _pollIntervalMilliseconds = Math.Max(0, pollIntervalMilliseconds);
        _openPauseAttemptTimeoutMilliseconds = Math.Max(1, openPauseAttemptTimeoutMilliseconds);
        _toggleConfirmTimeoutMilliseconds = Math.Max(1, toggleConfirmTimeoutMilliseconds);
        _closePauseAttemptTimeoutMilliseconds = Math.Max(1, closePauseAttemptTimeoutMilliseconds);
        _maxAttempts = Math.Max(1, maxAttempts);
    }

    public async Task<AutoTaskPreScriptCheckResult> EnsureRequiredSettingsAsync(
        AutoTaskExecutionSession session,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);

        var openOutcome = await EnsurePauseMenuOpenAsync(session, cancellationToken).ConfigureAwait(false);
        if (openOutcome.Failure is not null)
        {
            return openOutcome.Failure;
        }

        var pauseSnapshot = openOutcome.Snapshot!;
        var adjustedCount = 0;

        var checks = new (
            string Name,
            bool DesiredValue,
            Func<AutoTaskPauseSettingsSnapshot, bool?> ReadValue,
            Func<AutoTaskPauseSettingsSnapshot, WpfPoint?> ReadCoordinate)[]
        {
            ("Drag & Drop", true, static s => s.DragAndDropSelected, static s => s.DragAndDropCoordinate),
            ("Auto Start", true, static s => s.AutoStartEnabled, static s => s.AutoStartCoordinate),
            ("Disable Nudge Mode", false, static s => s.DisableFineTuningEnabled, static s => s.DisableFineTuningCoordinate),
            ("Game Hints", false, static s => s.GameHintsEnabled, static s => s.GameHintsCoordinate)
        };

        foreach (var check in checks)
        {
            var currentValue = check.ReadValue(pauseSnapshot);
            if (currentValue == check.DesiredValue)
            {
                continue;
            }

            var toggleOutcome = await EnsureSettingValueAsync(
                session,
                pauseSnapshot,
                check.Name,
                check.DesiredValue,
                check.ReadValue,
                check.ReadCoordinate,
                cancellationToken).ConfigureAwait(false);

            if (toggleOutcome.Failure is not null)
            {
                return toggleOutcome.Failure;
            }

            pauseSnapshot = toggleOutcome.Snapshot!;
            adjustedCount++;
        }

        var closeFailure = await ClosePauseMenuAsync(session, pauseSnapshot, cancellationToken).ConfigureAwait(false);
        if (closeFailure is not null)
        {
            return closeFailure;
        }

        var summary = adjustedCount == 0
            ? "Verified pause menu settings before first script execution; no changes were needed."
            : $"Verified and adjusted {adjustedCount} pause menu setting(s) before first script execution.";
        return AutoTaskPreScriptCheckResult.Ok(summary, adjustedCount);
    }

    private async Task<(AutoTaskPauseSettingsSnapshot? Snapshot, AutoTaskPreScriptCheckResult? Failure)> EnsurePauseMenuOpenAsync(
        AutoTaskExecutionSession session,
        CancellationToken cancellationToken)
    {
        var existing = await _runtime.ReadPauseSettingsAsync(cancellationToken).ConfigureAwait(false);
        if (existing is { HasCompleteRequiredSettings: true })
        {
            return (existing, null);
        }

        for (var attempt = 1; attempt <= _maxAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var current = await _runtime.ReadPauseSettingsAsync(cancellationToken).ConfigureAwait(false);
            if (current is { HasCompleteRequiredSettings: true })
            {
                return (current, null);
            }

            if (current is null)
            {
                await session.ReachCheckpointAsync(
                    "PreScriptCheckOpenPause",
                    AutoTaskActivityKind.Preparing,
                    $"Pressing Escape to open pause menu for pre-script settings check (attempt {attempt}).",
                    attempt,
                    cancellationToken).ConfigureAwait(false);
                _runtime.PressEscape();
            }

            var detected = await WaitForConditionAsync(
                session,
                _openPauseAttemptTimeoutMilliseconds,
                async token =>
                {
                    var snapshot = await _runtime.ReadPauseSettingsAsync(token).ConfigureAwait(false);
                    return snapshot is { HasCompleteRequiredSettings: true } ? snapshot : null;
                },
                cancellationToken).ConfigureAwait(false);

            if (detected is not null)
            {
                return (detected, null);
            }

            if (attempt < _maxAttempts && _pollIntervalMilliseconds > 0)
            {
                await session.DelayAsync(_pollIntervalMilliseconds, cancellationToken).ConfigureAwait(false);
            }
        }

        return (null, AutoTaskPreScriptCheckResult.Fail(
            "PreScriptCheckOpenPause",
            "Failed to open the pause menu and read required game settings before script execution.",
            _maxAttempts));
    }

    private async Task<(AutoTaskPauseSettingsSnapshot? Snapshot, AutoTaskPreScriptCheckResult? Failure)> EnsureSettingValueAsync(
        AutoTaskExecutionSession session,
        AutoTaskPauseSettingsSnapshot initialSnapshot,
        string settingName,
        bool desiredValue,
        Func<AutoTaskPauseSettingsSnapshot, bool?> readValue,
        Func<AutoTaskPauseSettingsSnapshot, WpfPoint?> readCoordinate,
        CancellationToken cancellationToken)
    {
        var latestSnapshot = initialSnapshot;
        var targetLabel = desiredValue ? "On" : "Off";

        for (var attempt = 1; attempt <= _maxAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var current = await _runtime.ReadPauseSettingsAsync(cancellationToken).ConfigureAwait(false) ?? latestSnapshot;
            latestSnapshot = current;

            if (readValue(current) == desiredValue)
            {
                return (current, null);
            }

            if (readCoordinate(current) is not { } coordinate)
            {
                if (attempt < _maxAttempts && _pollIntervalMilliseconds > 0)
                {
                    await session.DelayAsync(_pollIntervalMilliseconds, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                return (null, AutoTaskPreScriptCheckResult.Fail(
                    "PreScriptCheckToggleSetting",
                    $"Failed to locate the '{settingName}' control on the pause page.",
                    attempt));
            }

            var previousSequence = current.SourceFrameSequence;
            await session.ReachCheckpointAsync(
                "PreScriptCheckToggleSetting",
                AutoTaskActivityKind.Preparing,
                $"Setting '{settingName}' to {targetLabel} (attempt {attempt}).",
                attempt,
                cancellationToken).ConfigureAwait(false);

            _runtime.ClickScriptCoordinate(coordinate);

            if (_pollIntervalMilliseconds > 0)
            {
                await session.DelayAsync(_pollIntervalMilliseconds, cancellationToken).ConfigureAwait(false);
            }

            var confirmed = await WaitForConditionAsync(
                session,
                _toggleConfirmTimeoutMilliseconds,
                async token =>
                {
                    var snapshot = await _runtime.ReadPauseSettingsAsync(token).ConfigureAwait(false);
                    if (snapshot is null)
                    {
                        return null;
                    }

                    if (previousSequence > 0 && snapshot.SourceFrameSequence > 0 &&
                        snapshot.SourceFrameSequence <= previousSequence)
                    {
                        return null;
                    }

                    latestSnapshot = snapshot;
                    return readValue(snapshot) == desiredValue ? snapshot : null;
                },
                cancellationToken).ConfigureAwait(false);

            if (confirmed is not null)
            {
                return (confirmed, null);
            }

            if (attempt < _maxAttempts && _pollIntervalMilliseconds > 0)
            {
                await session.DelayAsync(_pollIntervalMilliseconds, cancellationToken).ConfigureAwait(false);
            }
        }

        return (null, AutoTaskPreScriptCheckResult.Fail(
            "PreScriptCheckToggleSetting",
            $"Failed to set pause menu option '{settingName}' to {targetLabel} after {_maxAttempts} attempts.",
            _maxAttempts));
    }

    private async Task<AutoTaskPreScriptCheckResult?> ClosePauseMenuAsync(
        AutoTaskExecutionSession session,
        AutoTaskPauseSettingsSnapshot latestPauseSnapshot,
        CancellationToken cancellationToken)
    {
        var pauseSnapshot = latestPauseSnapshot;

        for (var attempt = 1; attempt <= _maxAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var currentPause = await _runtime.ReadPauseSettingsAsync(cancellationToken).ConfigureAwait(false);
            if (currentPause is not null)
            {
                pauseSnapshot = currentPause;
            }
            else if (await _runtime.GetIsInLevelAsync(cancellationToken).ConfigureAwait(false) == true)
            {
                return null;
            }

            var useEscape = attempt == 1 || pauseSnapshot.ResumeCoordinate is null;
            await session.ReachCheckpointAsync(
                "PreScriptCheckClosePause",
                AutoTaskActivityKind.Preparing,
                useEscape
                    ? $"Pressing Escape to close pause menu after settings check (attempt {attempt})."
                    : $"Clicking Resume to close pause menu after settings check (attempt {attempt}).",
                attempt,
                cancellationToken).ConfigureAwait(false);

            if (useEscape)
            {
                _runtime.PressEscape();
            }
            else
            {
                _runtime.ClickScriptCoordinate(pauseSnapshot.ResumeCoordinate!.Value);
            }

            var restored = await WaitForConditionAsync(
                session,
                _closePauseAttemptTimeoutMilliseconds,
                async token =>
                    await _runtime.GetIsInLevelAsync(token).ConfigureAwait(false) == true ? true : (bool?)null,
                cancellationToken).ConfigureAwait(false);

            if (restored == true)
            {
                return null;
            }

            if (attempt < _maxAttempts && _pollIntervalMilliseconds > 0)
            {
                await session.DelayAsync(_pollIntervalMilliseconds, cancellationToken).ConfigureAwait(false);
            }
        }

        return AutoTaskPreScriptCheckResult.Fail(
            "PreScriptCheckClosePause",
            "Failed to close the pause menu and return to the battle screen after checking settings.",
            _maxAttempts);
    }

    private async Task<T?> WaitForConditionAsync<T>(
        AutoTaskExecutionSession session,
        int timeoutMilliseconds,
        Func<CancellationToken, Task<T?>> probe,
        CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow.AddMilliseconds(timeoutMilliseconds);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var result = await probe(cancellationToken).ConfigureAwait(false);
            if (result is not null)
            {
                return result;
            }

            if (DateTimeOffset.UtcNow >= deadline)
            {
                return default;
            }

            var remainingMs = (int)Math.Ceiling((deadline - DateTimeOffset.UtcNow).TotalMilliseconds);
            var delayMs = _pollIntervalMilliseconds > 0
                ? Math.Min(_pollIntervalMilliseconds, Math.Max(1, remainingMs))
                : 0;
            if (delayMs > 0)
            {
                await session.DelayAsync(delayMs, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await Task.Yield();
            }
        }
    }
}
