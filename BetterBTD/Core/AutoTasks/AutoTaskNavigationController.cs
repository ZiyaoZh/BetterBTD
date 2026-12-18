using BetterBTD.Core.AutoTasks.Runtime;
using BetterBTD.Core.ScriptExecution.Runtime;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Services.Diagnostics;
using BetterBTD.Services.Tasks.AutoTasks;

namespace BetterBTD.Core.AutoTasks;

public sealed record AutoTaskNavigationControllerResult(
    ScriptExecutionResult ScriptResult,
    GameUiSnapshot? HandoffSnapshot);

public sealed class AutoTaskNavigationController
{
    private readonly INavigationObservationService _observations;
    private readonly IScriptTaskFlowWorker _worker;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _acknowledgementTimeout;
    private readonly TimeSpan _offLevelGracePeriod;
    private readonly bool _handlesSharedActivityResults;
    private readonly TimeSpan? _raceUnknownTimeout;
    private DateTimeOffset? _unknownSince;
    private readonly bool _handoffOnScriptCompletedInLevel;
    private readonly Func<GameUiSnapshot, bool>? _shouldCancelScriptInLevel;
    private readonly object _syncRoot = new();
    private readonly List<StageChallengeStateTransition> _transitions = [];
    private readonly Dictionary<long, TaskCompletionSource<ScriptWorkerEvent>> _pendingAcknowledgements = [];
    private long _requestSequence;
    private Guid _runId;
    private bool _startRequested;
    private DateTimeOffset? _offLevelSince;
    private string? _offLevelScreenKey;
    private ScriptWorkerEvent? _terminalEvent;

    public AutoTaskNavigationController(
        INavigationObservationService observations,
        IScriptTaskFlowWorker worker,
        TimeProvider? timeProvider = null,
        TimeSpan? acknowledgementTimeout = null,
        TimeSpan? offLevelGracePeriod = null,
        bool handlesSharedActivityResults = false,
        bool handoffOnScriptCompletedInLevel = false,
        Func<GameUiSnapshot, bool>? shouldCancelScriptInLevel = null,
        TimeSpan? raceUnknownTimeout = null)
    {
        _observations = observations ?? throw new ArgumentNullException(nameof(observations));
        _worker = worker ?? throw new ArgumentNullException(nameof(worker));
        _timeProvider = timeProvider ?? TimeProvider.System;
        _acknowledgementTimeout = acknowledgementTimeout ?? TimeSpan.FromSeconds(5);
        _offLevelGracePeriod = offLevelGracePeriod ?? TimeSpan.FromSeconds(3);
        _handlesSharedActivityResults = handlesSharedActivityResults;
        _raceUnknownTimeout = raceUnknownTimeout;
        _handoffOnScriptCompletedInLevel = handoffOnScriptCompletedInLevel;
        _shouldCancelScriptInLevel = shouldCancelScriptInLevel;

        if (_acknowledgementTimeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(acknowledgementTimeout));
        if (_offLevelGracePeriod < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(offLevelGracePeriod));
        State = StageChallengeState.Navigating;
    }

    public StageChallengeState State { get; private set; }

    public ScriptWorkerState WorkerState => _worker.State;

    public IReadOnlyList<StageChallengeStateTransition> Transitions
    {
        get
        {
            lock (_syncRoot)
                return [.. _transitions];
        }
    }

    public async Task<AutoTaskNavigationControllerResult> RunAsync(
        string scriptFilePath,
        ScriptExecutionOptions scriptOptions,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptFilePath);
        ArgumentNullException.ThrowIfNull(scriptOptions);
        ResetAttempt();

        using var lifetime = new CancellationTokenSource();
        var workerEventsTask = ObserveWorkerEventsAsync(lifetime.Token);
        try
        {
            await using var subscription = _observations.SubscribeAsync(cancellationToken)
                .GetAsyncEnumerator(cancellationToken);
            while (await subscription.MoveNextAsync().ConfigureAwait(false))
            {
                ExecutionObservationScope.Current?.UseEvidence(subscription.Current.FrameEvidence);
                var result = await ProcessObservationAsync(
                        subscription.Current,
                        scriptFilePath,
                        scriptOptions)
                    .ConfigureAwait(false);
                if (result is not null)
                    return result;
            }

            throw new InvalidOperationException("Navigation observation stream ended unexpectedly.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _ = await CancelWorkerAsync("External cancellation").ConfigureAwait(false);
            TransitionIfAllowed(StageChallengeState.Cancelled, "External cancellation", _observations.LatestObservation?.Sequence ?? 0);
            return new AutoTaskNavigationControllerResult(ResolveScriptResult(ScriptExecutionStatus.Cancelled), null);
        }
        catch (Exception ex)
        {
            _ = await CancelWorkerAsync("Controller failure").ConfigureAwait(false);
            TransitionIfAllowed(StageChallengeState.Failed, ex.GetBaseException().Message, _observations.LatestObservation?.Sequence ?? 0);
            return new AutoTaskNavigationControllerResult(ResolveScriptResult(ScriptExecutionStatus.Failed, ex), null);
        }
        finally
        {
            lifetime.Cancel();
            CancelPendingAcknowledgements();
            try
            {
                await workerEventsTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    private void ResetAttempt()
    {
        _runId = Guid.NewGuid();
        _requestSequence = 0;
        _startRequested = false;
        _unknownSince = null;
        _offLevelSince = null;
        _offLevelScreenKey = null;
        _terminalEvent = null;
        State = StageChallengeState.Navigating;
        lock (_syncRoot)
            _transitions.Clear();
    }

    private async Task ObserveWorkerEventsAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var workerEvent in _worker.SubscribeAsync(cancellationToken).ConfigureAwait(false))
            {
                if (workerEvent.RunId != _runId)
                    continue;

                if (workerEvent.RequestSequence is long requestSequence &&
                    TryTakeAcknowledgement(requestSequence, out var acknowledgement))
                {
                    acknowledgement.TrySetResult(workerEvent);
                }

                if (IsTerminal(workerEvent.State))
                {
                    _terminalEvent = workerEvent;
                    CompletePendingWithTerminalEvent(workerEvent);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private async Task<AutoTaskNavigationControllerResult?> ProcessObservationAsync(
        NavigationObservation observation,
        string scriptFilePath,
        ScriptExecutionOptions scriptOptions)
    {
        var uiState = observation.Snapshot.State;
        if (_raceUnknownTimeout is { } timeout)
        {
            if (uiState != GameUiStateId.Unknown)
                _unknownSince = null;
            else
            {
                _unknownSince ??= observation.CapturedAt;
                if (observation.CapturedAt - _unknownSince >= timeout)
                {
                    throw new TimeoutException("Lost the race screen during script execution.");
                }
            }
        }
        if (_terminalEvent?.Kind == ScriptWorkerEventKind.Failed)
        {
            TransitionIfAllowed(StageChallengeState.Failed, "Script worker failed.", observation.Sequence);
            return new AutoTaskNavigationControllerResult(
                ResolveScriptResult(ScriptExecutionStatus.Failed, _terminalEvent.Error),
                _raceUnknownTimeout.HasValue ? observation.Snapshot : null);
        }

        if (uiState == GameUiStateId.InLevel)
        {
            if (!_startRequested && _observations.LatestObservation is { } latest &&
                latest.Sequence > observation.Sequence)
                return null;
            return await ProcessInLevelAsync(observation, scriptFilePath, scriptOptions).ConfigureAwait(false);
        }

        if (_startRequested && observation.Snapshot.Vision is { } vision &&
            GameUiStateService.IsBattleMapConfirmation(vision))
        {
            _offLevelSince = null;
            _offLevelScreenKey = null;
            TransitionIfAllowed(StageChallengeState.InLevel, "The script owns the map interaction.", observation.Sequence);
            return null;
        }

        var navigationPopup = _handlesSharedActivityResults &&
            (GameUiActionExecutor.IsSharedDismissiblePopup(observation.Snapshot) ||
             GameUiActionExecutor.IsBattleIntro(observation.Snapshot) ||
             GameUiActionExecutor.IsBattleLevelUp(observation.Snapshot));
        var raceHandoff = _raceUnknownTimeout.HasValue &&
            uiState is GameUiStateId.StageSettings or GameUiStateId.Defeat or GameUiStateId.Victory
                or GameUiStateId.MainMenu or GameUiStateId.EventDetails;
        if (!_startRequested && (navigationPopup || raceHandoff))
            return new AutoTaskNavigationControllerResult(ResolveScriptResult(ScriptExecutionStatus.Cancelled), observation.Snapshot);
        if (uiState == GameUiStateId.Unknown || !_startRequested)
            return null;

        if (_worker.CurrentRunId == _runId && IsTerminal(_worker.State))
            return HandoffToNavigation(observation);

        var screenKey = ResolveOffLevelScreenKey(observation.Snapshot);
        if (!string.Equals(_offLevelScreenKey, screenKey, StringComparison.Ordinal))
        {
            _offLevelScreenKey = screenKey;
            _offLevelSince = observation.CapturedAt;
        }
        else
        {
            _offLevelSince ??= observation.CapturedAt;
        }

        TransitionIfAllowed(StageChallengeState.OffLevelGrace, $"Script is active while UI is '{uiState}'.", observation.Sequence);

        if (!navigationPopup && !raceHandoff && observation.CapturedAt - _offLevelSince < _offLevelGracePeriod)
            return null;

        TransitionIfAllowed(StageChallengeState.PausingForHandoff,
            navigationPopup ? "A navigation popup blocked the battle." : "Off-level grace period elapsed.",
            observation.Sequence);
        if (_worker.State == ScriptWorkerState.Running)
            await PostAndWaitAsync(ScriptWorkerCommandKind.Pause, "Pause for navigation handoff", scriptOptions).ConfigureAwait(false);

        return await CancelAndHandoffAsync(observation).ConfigureAwait(false);
    }

    private async Task<AutoTaskNavigationControllerResult?> ProcessInLevelAsync(
        NavigationObservation observation,
        string scriptFilePath,
        ScriptExecutionOptions scriptOptions)
    {
        _offLevelSince = null;
        _offLevelScreenKey = null;

        TransitionIfAllowed(StageChallengeState.InLevel, "In-level UI confirmed.", observation.Sequence);
        if (!_startRequested)
        {
            _startRequested = true;
            if (!await PostAndWaitAsync(
                    ScriptWorkerCommandKind.Start,
                    "First in-level observation; start script.",
                    scriptOptions,
                    scriptFilePath).ConfigureAwait(false))
            {
                TransitionIfAllowed(StageChallengeState.Failed, "Script start was not acknowledged.", observation.Sequence);
                return new AutoTaskNavigationControllerResult(ResolveScriptResult(ScriptExecutionStatus.Failed), null);
            }
            return null;
        }

        if (_worker.CurrentRunId == _runId && _worker.State == ScriptWorkerState.Completed)
        {
            if (_handoffOnScriptCompletedInLevel)
            {
                return HandoffToNavigation(observation);
            }

            TransitionIfAllowed(StageChallengeState.InLevel, "Script completed while the level remained active.", observation.Sequence);
            return null;
        }
        if (_worker.CurrentRunId == _runId &&
            _worker.State is (ScriptWorkerState.Cancelled or ScriptWorkerState.Failed))
        {
            TransitionIfAllowed(StageChallengeState.Failed, "Script became terminal unexpectedly while still in-level.", observation.Sequence);
            return new AutoTaskNavigationControllerResult(
                ResolveScriptResult(ScriptExecutionStatus.Failed),
                null);
        }

        if (_shouldCancelScriptInLevel?.Invoke(observation.Snapshot) == true)
        {
            TransitionIfAllowed(StageChallengeState.PausingForHandoff, "In-level stop condition was reached.", observation.Sequence);
            if (_worker.State == ScriptWorkerState.Running)
            {
                await PostAndWaitAsync(ScriptWorkerCommandKind.Pause, "Pause for in-level target-round handoff", scriptOptions).ConfigureAwait(false);
            }

            return await CancelAndHandoffAsync(observation).ConfigureAwait(false);
        }

        return null;
    }

    private async Task<AutoTaskNavigationControllerResult> CancelAndHandoffAsync(NavigationObservation observation)
    {
        if (!await CancelWorkerAsync("Return input to navigation").ConfigureAwait(false))
        {
            TransitionIfAllowed(StageChallengeState.Failed, "Script cancellation was not acknowledged.", observation.Sequence);
            return new AutoTaskNavigationControllerResult(
                ResolveScriptResult(
                    ScriptExecutionStatus.Failed,
                    new TimeoutException("Script cancellation was not acknowledged.")),
                null);
        }
        TransitionIfAllowed(StageChallengeState.NavigationFallback, "Script stopped and navigation resumed.", observation.Sequence);
        return new AutoTaskNavigationControllerResult(
            ResolveScriptResult(ScriptExecutionStatus.Cancelled),
            observation.Snapshot);
    }

    private AutoTaskNavigationControllerResult HandoffToNavigation(NavigationObservation observation)
    {
        TransitionIfAllowed(StageChallengeState.NavigationFallback, "Script is terminal outside the level; navigation resumed.", observation.Sequence);
        return new AutoTaskNavigationControllerResult(
            ResolveScriptResult(_worker.State switch
            {
                ScriptWorkerState.Completed => ScriptExecutionStatus.Completed,
                ScriptWorkerState.Cancelled => ScriptExecutionStatus.Cancelled,
                _ => ScriptExecutionStatus.Failed
            }),
            observation.Snapshot);
    }

    private async Task<bool> PostAndWaitAsync(
        ScriptWorkerCommandKind kind,
        string reason,
        ScriptExecutionOptions options,
        string? filePath = null)
    {
        var requestSequence = ++_requestSequence;
        var acknowledgement = new TaskCompletionSource<ScriptWorkerEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_syncRoot)
            _pendingAcknowledgements[requestSequence] = acknowledgement;

        var command = new ScriptWorkerCommand(
            kind,
            _runId,
            requestSequence,
            reason,
            CancellationToken.None,
            true,
            kind == ScriptWorkerCommandKind.Start ? new ScriptWorkerStartRequest(filePath!, options) : null);
        if (!_worker.TryPostCommand(command))
        {
            lock (_syncRoot)
                _pendingAcknowledgements.Remove(requestSequence);
            return false;
        }

        try
        {
            var workerEvent = await acknowledgement.Task.WaitAsync(_acknowledgementTimeout).ConfigureAwait(false);
            return kind switch
            {
                ScriptWorkerCommandKind.Start => workerEvent.Kind == ScriptWorkerEventKind.Started,
                ScriptWorkerCommandKind.Pause => workerEvent.Kind == ScriptWorkerEventKind.PauseAcknowledged,
                ScriptWorkerCommandKind.Resume => workerEvent.Kind == ScriptWorkerEventKind.ResumeAcknowledged,
                ScriptWorkerCommandKind.Cancel => IsTerminal(workerEvent.State),
                _ => false
            };
        }
        catch (TimeoutException)
        {
            lock (_syncRoot)
                _pendingAcknowledgements.Remove(requestSequence);
            return false;
        }
    }

    private async Task<bool> CancelWorkerAsync(string reason)
    {
        if (!_startRequested || _worker.CurrentRunId != _runId || IsTerminal(_worker.State))
            return true;

        return await PostAndWaitAsync(
                ScriptWorkerCommandKind.Cancel,
                reason,
                new ScriptExecutionOptions())
            .ConfigureAwait(false);
    }

    private ScriptExecutionResult ResolveScriptResult(ScriptExecutionStatus fallbackStatus, Exception? exception = null)
    {
        if (_worker.CurrentRunId == _runId && _worker.LastResult is { } result &&
            !(exception is TimeoutException && _raceUnknownTimeout.HasValue))
            return result;

        return new ScriptExecutionResult
        {
            Status = fallbackStatus,
            ExecutedStepCount = 0,
            LastCompletedStepIndex = -1,
            Exception = exception,
            Failure = fallbackStatus == ScriptExecutionStatus.Failed
                ? new ScriptExecutionFailureDetails
                {
                    Message = exception?.GetBaseException().Message ?? "Script worker did not provide a terminal result."
                }
                : null
        };
    }

    private bool TryTakeAcknowledgement(long requestSequence, out TaskCompletionSource<ScriptWorkerEvent> acknowledgement)
    {
        lock (_syncRoot)
        {
            if (_pendingAcknowledgements.Remove(requestSequence, out var value))
            {
                acknowledgement = value;
                return true;
            }
        }

        acknowledgement = null!;
        return false;
    }

    private void CompletePendingWithTerminalEvent(ScriptWorkerEvent workerEvent)
    {
        TaskCompletionSource<ScriptWorkerEvent>[] pending;
        lock (_syncRoot)
        {
            pending = [.. _pendingAcknowledgements.Values];
            _pendingAcknowledgements.Clear();
        }
        foreach (var acknowledgement in pending)
            acknowledgement.TrySetResult(workerEvent);
    }

    private void CancelPendingAcknowledgements()
    {
        TaskCompletionSource<ScriptWorkerEvent>[] pending;
        lock (_syncRoot)
        {
            pending = [.. _pendingAcknowledgements.Values];
            _pendingAcknowledgements.Clear();
        }
        foreach (var acknowledgement in pending)
            acknowledgement.TrySetCanceled();
    }

    private void TransitionIfAllowed(StageChallengeState next, string reason, long sequence)
    {
        if (State == next || !StageChallengeStateTransitions.CanTransition(State, next))
            return;

        var at = _timeProvider.GetUtcNow();
        lock (_syncRoot)
            _transitions.Add(StageChallengeStateTransitions.Create(State, next, reason, at, sequence));
        State = next;
    }

    private static string ResolveOffLevelScreenKey(GameUiSnapshot snapshot)
    {
        return snapshot.Vision is { Status: "recognized" } vision
            ? $"{vision.PageId}/{vision.PopupId}"
            : snapshot.State.ToString();
    }

    private static bool IsTerminal(ScriptWorkerState state)
    {
        return state is ScriptWorkerState.Completed or ScriptWorkerState.Cancelled or ScriptWorkerState.Failed;
    }
}
