using System.IO;
using BetterBTD.Core.AutoTasks.Runtime;
using BetterBTD.Core.AutoTasks.Strategies;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.GameElements;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Core.ScriptExecution.Runtime;
using BetterBTD.Services.Tasks.AutoTasks;
using BetterBTD.Services.Diagnostics;
using BetterBTD.Services.Settings;

namespace BetterBTD.Core.AutoTasks;

public sealed class AutoTaskRunner
{
    private static readonly TimeSpan BattleStabilityDuration = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MaximumBattleObservationGap = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan PreScriptRestoreObservationTimeout = TimeSpan.FromSeconds(3);
    private readonly IAutoTaskStrategyRegistry _strategyRegistry;
    private readonly AutoTaskRuntimeServices _defaultRuntimeServices;
    private readonly AutoTaskRuntimeScriptPreviewService _scriptPreviewService;
    private readonly Func<bool> _isRuntimeLoggingEnabled;

    private AutoTaskExecutionSession? _currentSession;
    private IAutoTaskScriptExecutor? _currentScriptExecutor;
    private int _stuckTrackingGeneration;

    public AutoTaskRunner()
        : this(
            AutoTaskStrategyRegistry.Instance,
            AutoTaskRuntimeServiceFactory.CreateDefault(),
            AutoTaskRuntimeScriptPreviewService.Instance,
            () => ConfigurationService.Instance.Current.RuntimeLoggingEnabled)
    {
    }

    internal AutoTaskRunner(
        IAutoTaskStrategyRegistry strategyRegistry,
        AutoTaskRuntimeServices defaultRuntimeServices,
        AutoTaskRuntimeScriptPreviewService scriptPreviewService,
        Func<bool>? isRuntimeLoggingEnabled = null)
    {
        _strategyRegistry = strategyRegistry ?? throw new ArgumentNullException(nameof(strategyRegistry));
        _defaultRuntimeServices = defaultRuntimeServices ?? throw new ArgumentNullException(nameof(defaultRuntimeServices));
        _scriptPreviewService = scriptPreviewService ?? throw new ArgumentNullException(nameof(scriptPreviewService));
        _isRuntimeLoggingEnabled = isRuntimeLoggingEnabled ?? (() => true);
    }

    public AutoTaskExecutionSession? CurrentSession => _currentSession;

    public bool RequestPause()
    {
        var sessionPaused = _currentSession?.RequestPause() == true;
        var scriptPaused = _currentScriptExecutor?.RequestPause() == true;
        return sessionPaused || scriptPaused;
    }

    public bool Resume()
    {
        var sessionResumed = _currentSession?.Resume() == true;
        var scriptResumed = _currentScriptExecutor?.Resume() == true;
        if (sessionResumed || scriptResumed)
        {
            Interlocked.Increment(ref _stuckTrackingGeneration);
        }

        return sessionResumed || scriptResumed;
    }

    public async Task<AutoTaskExecutionResult> ExecuteAsync(
        AutoTaskRequest request,
        AutoTaskExecutionOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        options ??= new AutoTaskExecutionOptions();
        if (options.WorkerAcknowledgementTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                "Worker acknowledgement timeout must be positive.");
        }
        if (options.ScriptOffLevelGracePeriod < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                "Script off-level grace period must be non-negative.");
        }

        var runtimeServices = options.RuntimeServices ?? _defaultRuntimeServices;
        var runtimeLoggingEnabled = _isRuntimeLoggingEnabled();
        using var observationScope = ExecutionObservationScope.Begin(runtimeLoggingEnabled);
        var result = await ExecuteCoreAsync(request, options, runtimeServices, cancellationToken)
            .ConfigureAwait(false);

        if (runtimeLoggingEnabled &&
            result.Status == AutoTaskExecutionStatus.Failed &&
            runtimeServices.FailureArtifactWriter is not null)
        {
            try
            {
                await runtimeServices.FailureArtifactWriter
                    .WriteAsync(result, CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"Failed to write auto-task failure artifacts: {ex}");
            }
        }

        return result;
    }

    private async Task<AutoTaskExecutionResult> ExecuteCoreAsync(
        AutoTaskRequest request,
        AutoTaskExecutionOptions options,
        AutoTaskRuntimeServices runtimeServices,
        CancellationToken cancellationToken)
    {
        var strategy = _strategyRegistry.GetRequiredStrategy(request.Kind);
        var stuckUiTracker = ShouldTrackStuckUi(request.Kind)
            ? new AutoTaskStuckUiTracker(options.StuckUiTimeout)
            : null;
        var observedStuckTrackingGeneration = Volatile.Read(ref _stuckTrackingGeneration);
        var session = new AutoTaskExecutionSession(
            string.IsNullOrWhiteSpace(request.Key) ? request.Kind.ToKey() : request.Key,
            request.Kind);
        var state = new AutoTaskRuntimeState(request)
        {
            NavigationCheckpoint = (message, token) => session.ReachCheckpointAsync(
                "Navigate", AutoTaskActivityKind.Navigating, message, null, token),
            NavigationTargetSelected = (source, target) => session.UpdateUiSnapshot(source, navigationTarget: target)
        };
        var navigationObservation = runtimeServices.NavigationObservation;
        IAsyncEnumerator<NavigationObservation>? navigationSnapshots = null;
        var lastNavigationSequence = navigationObservation?.LatestObservation?.Sequence ?? 0;
        var usesStageNavigation = GameUiActionExecutor.SupportsStageNavigation(request.Kind);
        var race = request.Kind == AutoTaskKind.Race ? RaceAutoTaskStrategy.GetRun(state) : null;
        var handlesSharedActivityResults = usesStageNavigation || race is not null;
        var handlingPopupRewardChain = false;
        var hasCompletedPreScriptSettingsCheck = false;
        (ScriptExecutionResult Result, AutoTaskScriptQuery Query, int StartStepIndex, long FrameSequence)? interruptedScript = null;
        DateTimeOffset? battleStableSince = null;
        DateTimeOffset previousBattleFrameAt = default;
        long previousBattleFrameSequence = 0;

        runtimeServices.GameUiState.ResetStabilizationState();
        _currentSession = session;
        _currentScriptExecutor = runtimeServices.ScriptExecutor;

        session.MarkStarted(state.Phase, "Auto task execution started.");
        if (race is not null)
            session.UpdateRaceStats(race.Stats);

        try
        {
            if (navigationObservation is not null)
            {
                navigationObservation.Start(cancellationToken);
                navigationSnapshots = navigationObservation
                    .SubscribeAsync(cancellationToken)
                    .GetAsyncEnumerator(cancellationToken);
            }

            async Task<GameUiSnapshot> ObserveNextUiSnapshotAsync(CancellationToken token)
            {
                if (navigationSnapshots is null)
                {
                    return await runtimeServices.GameUiState
                        .CaptureSnapshotAsync(token)
                        .ConfigureAwait(false);
                }

                while (await navigationSnapshots.MoveNextAsync().ConfigureAwait(false))
                {
                    var observation = navigationSnapshots.Current;
                    if (observation.Sequence <= lastNavigationSequence)
                    {
                        continue;
                    }

                    lastNavigationSequence = observation.Sequence;
                    ExecutionObservationScope.Current?.UseEvidence(observation.FrameEvidence);
                    return observation.Snapshot;
                }

                throw new InvalidOperationException("Navigation observation stream ended unexpectedly.");
            }

            while (options.MaxLoopIterations is null || state.LoopIteration < options.MaxLoopIterations.Value)
            {
                cancellationToken.ThrowIfCancellationRequested();

                state.IncrementLoopIteration();
                ExecutionObservationScope.Current?.Reset($"CaptureUiState (iteration {state.LoopIteration})");
                session.MarkLoopIteration(state.LoopIteration);

                await session
                    .ReachCheckpointAsync(
                        "CaptureUiState",
                        AutoTaskActivityKind.CapturingUi,
                        "Capturing current game UI state.",
                        null,
                        cancellationToken)
                    .ConfigureAwait(false);

                var previousNavigationSequence = lastNavigationSequence;
                var snapshot = await ObserveNextUiSnapshotAsync(cancellationToken).ConfigureAwait(false);

                state.RecordUiSnapshot(snapshot);
                session.UpdateUiSnapshot(snapshot, $"Detected UI state '{snapshot.State}'.");

                var currentStuckTrackingGeneration = Volatile.Read(ref _stuckTrackingGeneration);
                if (observedStuckTrackingGeneration != currentStuckTrackingGeneration)
                {
                    stuckUiTracker?.Reset();
                    battleStableSince = null;
                    observedStuckTrackingGeneration = currentStuckTrackingGeneration;
                }

                if (usesStageNavigation)
                {
                    SyncBattleOwnershipState(state, snapshot, interruptedScript is not null, handlingPopupRewardChain);
                }

                var scanProgress = state.TryGetProperty<BlackBorderScan>(BlackBorderAutoTaskStateKeys.Scan, out var scan)
                    ? scan.Progress : 0;
                var expectedBattle = race is not null
                    ? RaceAutoTaskStrategy.ObserveBattle(state, snapshot)
                    : usesStageNavigation && GameUiActionExecutor.HasExpectedStage(state, snapshot);
                var allowInLevelStuckExemption = race is not null ? expectedBattle :
                    !usesStageNavigation || GameUiActionExecutor.GetBattleOwnershipState(state) != StageBattleOwnershipState.ExitingUnlinked;
                if (stuckUiTracker?.Observe(snapshot, state.Phase, race?.Stats.Wins ?? state.CompletedStageCount, scanProgress, allowInLevelStuckExemption) == true)
                {
                    return BuildFailedResult(
                        session,
                        state,
                        "StuckUiTimeout",
                        $"UI state '{snapshot.State}' did not change for {options.StuckUiTimeout.TotalSeconds:F1} seconds. No verified navigation target became available.",
                        messageKey: race is not null && snapshot.State == GameUiStateId.ConfirmDialog
                            ? "Error.AutoTask.Race.UnknownDialog" : null);
                }

                if (expectedBattle)
                {
                    var isFresh = GameUiActionExecutor.IsFrameAfterLastInput(state, snapshot);
                    // The observation stream can drop frames when the runner is busy.
                    if (!isFresh || lastNavigationSequence > previousNavigationSequence + 1 ||
                        snapshot.SourceFrameSequence <= previousBattleFrameSequence ||
                        snapshot.CapturedAt <= previousBattleFrameAt ||
                        snapshot.CapturedAt - previousBattleFrameAt > MaximumBattleObservationGap)
                    {
                        battleStableSince = null;
                    }
                    if (isFresh)
                        battleStableSince ??= snapshot.CapturedAt;
                    previousBattleFrameSequence = snapshot.SourceFrameSequence;
                    previousBattleFrameAt = snapshot.CapturedAt;

                    if (!state.HasPendingScriptOutcome &&
                        state.Phase != AutoTaskPhase.SettlingResult &&
                        (battleStableSince is not { } stableSince ||
                         snapshot.CapturedAt - stableSince < BattleStabilityDuration))
                    {
                        await session.ReachCheckpointAsync(
                            "Wait",
                            AutoTaskActivityKind.Waiting,
                            "Waiting for UI change",
                            null,
                            cancellationToken).ConfigureAwait(false);
                        continue;
                    }
                }
                else
                {
                    battleStableSince = null;
                }

                AutoTaskScriptQuery? resumeScript = null;
                var resumeStepIndex = 0;
                var isSharedDismissiblePopup = handlesSharedActivityResults && GameUiActionExecutor.IsSharedDismissiblePopup(snapshot);
                var isBattleLevelUp = handlesSharedActivityResults && GameUiActionExecutor.IsBattleLevelUp(snapshot);
                if (isSharedDismissiblePopup || isBattleLevelUp)
                    handlingPopupRewardChain = true;

                AutoTaskDecision decision;
                if (race is not null)
                    state.RemoveProperty(RaceAutoTaskStateKeys.NavigationAction);
                if ((handlingPopupRewardChain || interruptedScript is not null) &&
                    ((interruptedScript is { } handoff && snapshot.SourceFrameSequence < handoff.FrameSequence) ||
                     !GameUiActionExecutor.IsFrameAfterLastInput(state, snapshot) ||
                     snapshot.Vision is not { Status: "recognized" }))
                {
                    decision = AutoTaskDecision.Wait("Waiting for a fresh frame after the blocking popup.", options.DefaultDecisionDelayMs);
                }
                else if ((handlingPopupRewardChain &&
                          (isSharedDismissiblePopup || isBattleLevelUp || snapshot.State == GameUiStateId.Reward)) ||
                         (interruptedScript is not null &&
                          (GameUiActionExecutor.IsBattleIntro(snapshot) || snapshot.State == GameUiStateId.StageSettings)))
                {
                    if (snapshot.State == GameUiStateId.StageSettings)
                    {
                        state.SetProperty(GameUiActionExecutor.ResumeUnexpectedPauseKey, true);
                        if (race is not null)
                            state.SetProperty(RaceAutoTaskStateKeys.NavigationAction, "resume");
                    }

                    decision = AutoTaskDecision.Navigate(
                        snapshot.State == GameUiStateId.StageSettings
                            ? "Resume from unexpected pause screen."
                            : "Handle the blocking popup or reward.");
                }
                else if (usesStageNavigation &&
                         GameUiActionExecutor.GetBattleOwnershipState(state) == StageBattleOwnershipState.ExitingUnlinked)
                {
                    handlingPopupRewardChain = false;
                    state.RemoveProperty(GameUiActionExecutor.ResumeUnexpectedPauseKey);
                    decision = snapshot.State == GameUiStateId.Loading ||
                               !GameUiActionExecutor.IsFrameAfterLastInput(state, snapshot) ||
                               snapshot.Vision is not { Status: "recognized" }
                        ? AutoTaskDecision.Wait(
                            "Waiting for a fresh frame while exiting the unlinked battle.",
                            options.DefaultDecisionDelayMs,
                            AutoTaskPhase.PreparingStage)
                        : AutoTaskDecision.Navigate(
                            snapshot.State == GameUiStateId.StageSettings
                                ? "Return to the main menu from the unlinked battle pause screen."
                                : "Exit the unlinked battle before starting stage navigation.",
                            AutoTaskPhase.PreparingStage);
                }
                else if (usesStageNavigation &&
                         GameUiActionExecutor.GetBattleOwnershipState(state) == StageBattleOwnershipState.EnteringStage &&
                         GameUiActionExecutor.IsWaitingForStageEntryFrame(state, snapshot))
                {
                    decision = AutoTaskDecision.Wait(
                        "Waiting for a fresh battle frame after stage entry.",
                        options.DefaultDecisionDelayMs,
                        AutoTaskPhase.WaitingForLevelLoad);
                }
                else
                {
                    handlingPopupRewardChain = false;
                    state.RemoveProperty(GameUiActionExecutor.ResumeUnexpectedPauseKey);
                    if (interruptedScript is { } interrupted)
                    {
                        interruptedScript = null;
                        if ((interrupted.Result.Status == ScriptExecutionStatus.Cancelled ||
                             race is not null && interrupted.Result.Status == ScriptExecutionStatus.Failed) &&
                            snapshot.State == GameUiStateId.InLevel)
                        {
                            resumeScript = interrupted.Query;
                            resumeStepIndex = Math.Max(interrupted.StartStepIndex, interrupted.Result.LastCompletedStepIndex + 1);
                        }
                        else
                        {
                            if (interrupted.Result.Status == ScriptExecutionStatus.Cancelled)
                                state.SetProperty(LoopStageAutoTaskStateKeys.InterruptedUiState, snapshot.State);
                            state.RecordScriptExecutionResult(interrupted.Result);
                        }
                    }

                    if (race is null)
                        UpdateStageCompletion(state, session, snapshot);
                    decision = resumeScript is not null
                        ? AutoTaskDecision.StartScript(resumeScript, "Resume the interrupted stage script.", AutoTaskPhase.ExecutingScript)
                        : await strategy.DecideNextAsync(state, snapshot, cancellationToken).ConfigureAwait(false);
                }

                if (race is not null)
                    session.UpdateRaceStats(race.Stats);
                if (decision.NextPhase.HasValue && state.Phase != decision.NextPhase.Value)
                {
                    state.Phase = decision.NextPhase.Value;
                    session.MarkPhase(state.Phase, decision.Description);
                }

                switch (decision.Kind)
                {
                    case AutoTaskDecisionKind.Wait:
                        await session
                            .ReachCheckpointAsync(
                                "Wait",
                                AutoTaskActivityKind.Waiting,
                                decision.Description,
                                null,
                                cancellationToken)
                            .ConfigureAwait(false);
                        await session
                            .DelayAsync(ResolveDelay(decision.DelayMs, options), cancellationToken)
                            .ConfigureAwait(false);
                        break;

                    case AutoTaskDecisionKind.Navigate:
                        await session
                            .ReachCheckpointAsync(
                                "Navigate",
                                AutoTaskActivityKind.Navigating,
                                decision.Description,
                                null,
                                cancellationToken)
                            .ConfigureAwait(false);

                        var navigationResult = await runtimeServices.UiActionExecutor
                            .ExecuteAsync(state, snapshot, cancellationToken)
                            .ConfigureAwait(false);

                        if (!navigationResult.Succeeded)
                        {
                            state.RecordNavigationFailure();
                            session.UpdateNavigationFailures(
                                state.ConsecutiveNavigationFailures,
                                navigationResult.Message);

                            if (state.ConsecutiveNavigationFailures >= options.MaxConsecutiveNavigationFailures)
                            {
                                return BuildFailedResult(
                                    session,
                                    state,
                                    "Navigate",
                                    navigationResult.Message);
                            }
                        }
                        else
                        {
                            state.ResetNavigationFailures();
                            session.UpdateNavigationFailures(0, navigationResult.Message);
                        }

                        await session
                            .DelayAsync(ResolveDelay(navigationResult.RecommendedDelayMs, options), cancellationToken)
                            .ConfigureAwait(false);
                        break;

                    case AutoTaskDecisionKind.StartScriptExecution:
                        if (handlesSharedActivityResults && !expectedBattle)
                        {
                            return BuildFailedResult(session, state, "StageEntry",
                                "The current battle could not be linked to the requested map and mode. Start from the map picker.");
                        }

                        if (decision.ScriptQuery is null)
                        {
                            return BuildFailedResult(
                                session,
                                state,
                                "ResolveScript",
                                "Strategy did not provide a script query.");
                        }

                        await session
                            .ReachCheckpointAsync(
                                "ResolveScript",
                                AutoTaskActivityKind.ResolvingScript,
                                decision.Description,
                                null,
                                cancellationToken)
                            .ConfigureAwait(false);

                        var scriptResolution = resumeScript is not null
                            ? state.ActiveScript
                            : await runtimeServices.ScriptResolver
                                .ResolveAsync(decision.ScriptQuery, state, cancellationToken)
                                .ConfigureAwait(false);

                        if (scriptResolution is not { IsResolved: true } || string.IsNullOrWhiteSpace(scriptResolution.FilePath))
                        {
                            return BuildFailedResult(
                                session,
                                state,
                                "ResolveScript",
                                string.IsNullOrWhiteSpace(scriptResolution?.Message)
                                    ? "Script resolver did not return a runnable script."
                                    : scriptResolution.Message);
                        }

                        if (resumeScript is null)
                        {
                            state.RecordScriptResolution(scriptResolution);
                            state.BeginStageAttempt();
                            if (usesStageNavigation)
                            {
                                GameUiActionExecutor.SetBattleOwnershipState(state, StageBattleOwnershipState.LinkedInBattle);
                            }
                            var scriptPreview = TryLoadScriptPreview(scriptResolution.FilePath);
                            session.UpdateActiveScript(
                                scriptResolution.FilePath,
                                scriptPreview.DisplayName,
                                scriptPreview.Steps,
                                "Resolved auto-task script.");
                        }

                        if (options.EnablePreScriptSettingsCheck &&
                            !hasCompletedPreScriptSettingsCheck &&
                            resumeScript is null &&
                            runtimeServices.PreScriptSettingsChecker is { } preScriptSettingsChecker)
                        {
                            ExecutionObservationScope.Current?.Reset("PreScriptSettingsCheck");
                            await session
                                .ReachCheckpointAsync(
                                    "PreScriptSettingsCheck",
                                    AutoTaskActivityKind.Preparing,
                                    "Checking game settings before first script execution.",
                                    null,
                                    cancellationToken)
                                .ConfigureAwait(false);

                            var checkResult = await preScriptSettingsChecker
                                .EnsureRequiredSettingsAsync(session, cancellationToken)
                                .ConfigureAwait(false);

                            if (!checkResult.Succeeded)
                            {
                                return BuildFailedResult(
                                    session,
                                    state,
                                    string.IsNullOrWhiteSpace(checkResult.Checkpoint)
                                        ? "PreScriptSettingsCheck"
                                        : checkResult.Checkpoint,
                                    string.IsNullOrWhiteSpace(checkResult.Message)
                                        ? "Pre-script game settings check failed."
                                        : checkResult.Message,
                                    attempt: checkResult.Attempt);
                            }

                            hasCompletedPreScriptSettingsCheck = true;
                            stuckUiTracker?.Reset();
                            battleStableSince = null;

                            if (navigationObservation is not null &&
                                navigationObservation.LatestObservation is { } latestAfterCheck &&
                                latestAfterCheck.Sequence > lastNavigationSequence)
                            {
                                if (latestAfterCheck.Snapshot.State == GameUiStateId.InLevel)
                                {
                                    lastNavigationSequence = latestAfterCheck.Sequence;
                                    state.RecordUiSnapshot(latestAfterCheck.Snapshot);
                                    session.UpdateUiSnapshot(latestAfterCheck.Snapshot, checkResult.Message);
                                }
                                else
                                {
                                    using var restoreTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                                    restoreTimeoutCts.CancelAfter(PreScriptRestoreObservationTimeout);
                                    try
                                    {
                                        while (true)
                                        {
                                            var restoredSnapshot = await ObserveNextUiSnapshotAsync(restoreTimeoutCts.Token)
                                                .ConfigureAwait(false);
                                            state.RecordUiSnapshot(restoredSnapshot);
                                            session.UpdateUiSnapshot(restoredSnapshot, $"Waiting for battle UI after pre-script settings check ('{restoredSnapshot.State}').");
                                            if (restoredSnapshot.State == GameUiStateId.InLevel ||
                                                GameUiActionExecutor.IsBattleIntro(restoredSnapshot))
                                            {
                                                break;
                                            }
                                        }
                                    }
                                    catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                                    {
                                        return BuildFailedResult(
                                            session,
                                            state,
                                            "PreScriptCheckRestoreBattle",
                                            "Timed out waiting for navigation observation to return to battle UI after pre-script settings check.");
                                    }
                                }
                            }
                        }

                        var scriptExecutionOptions = new ScriptExecutionOptions
                        {
                            StartStepIndex = resumeScript is null ? decision.ScriptQuery.StartStepIndex : resumeStepIndex,
                            EndStepIndexExclusive = decision.ScriptQuery.EndStepIndexExclusive,
                            IntervalStrategy = ScriptExecutionOperationIntervalStrategy.CommonOperationInterval,
                            CommonOperationIntervalMs = Math.Max(0, request.OperationIntervalMs),
                            ExperienceMode = options.ExperienceMode,
                            HumanizationProfile = options.ScriptHumanizationProfile,
                            RequireCaptureService = true,
                            RequireTargetWindow = true,
                            SuppressStandaloneErrorUpload = true
                        };

                        await session
                            .ReachCheckpointAsync(
                                "ExecuteScript",
                                AutoTaskActivityKind.ExecutingScript,
                                "Executing resolved auto-task script.",
                                null,
                                cancellationToken)
                            .ConfigureAwait(false);

                        EventHandler<ScriptExecutionProgressSnapshot>? scriptProgressHandler = (_, progressSnapshot) =>
                            session.UpdateActiveScriptProgress(progressSnapshot);

                        runtimeServices.ScriptExecutor.ProgressChanged += scriptProgressHandler;

                        ScriptExecutionResult scriptResult;
                        GameUiSnapshot? scriptInterruptedSnapshot;
                        try
                        {
                            if (navigationObservation is not null &&
                                runtimeServices.ScriptWorker is { } scriptWorker)
                            {
                                var isFreeplayUntilRound = request.Kind == AutoTaskKind.LoopStage &&
                                    request.LoopStageRunMode == LoopStageRunMode.FreeplayUntilRound;
                                var controllerResult = await ExecuteScriptViaNavigationControllerAsync(
                                        navigationObservation,
                                        scriptWorker,
                                        scriptResolution.FilePath,
                                        scriptExecutionOptions,
                                        options,
                                        handlesSharedActivityResults,
                                        race is not null,
                                        handoffOnScriptCompletedInLevel: isFreeplayUntilRound,
                                        shouldCancelScriptInLevel: isFreeplayUntilRound
                                            ? currentSnapshot => TryObserveFreeplayTargetRoundReached(state, currentSnapshot)
                                            : null,
                                        cancellationToken)
                                    .ConfigureAwait(false);
                                scriptResult = controllerResult.ScriptResult;
                                scriptInterruptedSnapshot = controllerResult.HandoffSnapshot;
                            }
                            else
                            {
                                return BuildFailedResult(
                                    session,
                                    state,
                                    "NavigationController",
                                    "Auto-task runtime is missing the navigation observation service or script worker.");
                            }
                        }
                        finally
                        {
                            runtimeServices.ScriptExecutor.ProgressChanged -= scriptProgressHandler;
                        }

                        var raceStepFailure = race is not null && scriptResult is
                            { Status: ScriptExecutionStatus.Failed, Failure.StepIndex: >= 0 };
                        if (handlesSharedActivityResults && !cancellationToken.IsCancellationRequested &&
                            scriptInterruptedSnapshot is { } blockingPopup &&
                            (((raceStepFailure || scriptResult.Status is ScriptExecutionStatus.Cancelled or ScriptExecutionStatus.Completed) &&
                              (GameUiActionExecutor.IsSharedDismissiblePopup(blockingPopup) ||
                               GameUiActionExecutor.IsBattleIntro(blockingPopup) ||
                               GameUiActionExecutor.IsBattleLevelUp(blockingPopup))) ||
                             ((raceStepFailure || scriptResult.Status == ScriptExecutionStatus.Cancelled) &&
                              blockingPopup.State == GameUiStateId.StageSettings)))
                        {
                            battleStableSince = null;
                            handlingPopupRewardChain = GameUiActionExecutor.IsSharedDismissiblePopup(blockingPopup) ||
                                GameUiActionExecutor.IsBattleLevelUp(blockingPopup);
                            interruptedScript = (scriptResult, decision.ScriptQuery,
                                scriptExecutionOptions.StartStepIndex, blockingPopup.SourceFrameSequence);
                            break;
                        }

                        if (scriptResult.Status == ScriptExecutionStatus.Cancelled)
                        {
                            if (scriptInterruptedSnapshot is not null && !cancellationToken.IsCancellationRequested)
                            {
                                state.SetProperty(
                                    LoopStageAutoTaskStateKeys.InterruptedUiState,
                                    scriptInterruptedSnapshot.State);
                                state.SetProperty(
                                    LoopStageAutoTaskStateKeys.ResumeStepIndex,
                                    Math.Max(0, scriptResult.LastCompletedStepIndex + 1));
                                state.RecordScriptExecutionResult(scriptResult);
                                state.Phase = AutoTaskPhase.SettlingResult;
                                session.MarkPhase(
                                    state.Phase,
                                    AutoTaskActivityKind.HandlingResult,
                                    $"Detected stage result UI '{scriptInterruptedSnapshot.State}'. Stopped the running script and continued the result flow.");
                                break;
                            }

                            session.MarkCancelled(AutoTaskPhase.ExecutingScript, "Underlying script execution was cancelled.");
                            return new AutoTaskExecutionResult
                            {
                                Status = AutoTaskExecutionStatus.Cancelled,
                                FinalProgress = session.GetSnapshot()
                            };
                        }

                        if (scriptResult.Status == ScriptExecutionStatus.Failed)
                        {
                            // Only instruction failures can be recovered by replaying the race.
                            // Re-observe first: the worker may have failed because the round just ended.
                            if (raceStepFailure)
                            {
                                state.RecordScriptExecutionResult(scriptResult);
                                battleStableSince = null;
                                break;
                            }
                            return BuildFailedResult(
                                session,
                                state,
                                "ExecuteScript",
                                scriptResult.Failure?.Message ?? scriptResult.Exception?.Message ?? "Underlying script execution failed.",
                                scriptResult.Exception,
                                scriptFailure: scriptResult);
                        }

                        state.RecordScriptExecutionResult(scriptResult);
                        state.Phase = AutoTaskPhase.SettlingResult;
                        session.MarkPhase(
                            state.Phase,
                            AutoTaskActivityKind.HandlingResult,
                            "Underlying script completed. Continue auto-task state flow.");
                        break;

                    case AutoTaskDecisionKind.Complete:
                        state.Phase = decision.NextPhase ?? AutoTaskPhase.Completed;
                        session.MarkCompleted(state.Phase, decision.Description);
                        return new AutoTaskExecutionResult
                        {
                            Status = AutoTaskExecutionStatus.Completed,
                            FinalProgress = session.GetSnapshot()
                        };

                    case AutoTaskDecisionKind.Fail:
                        return BuildFailedResult(
                            session,
                            state,
                            "Decision",
                            decision.Description,
                            scriptFailure: decision.FailureMessageKey == "Error.AutoTask.Race.ScriptFailures"
                                ? state.LastScriptExecutionResult : null,
                            messageKey: decision.FailureMessageKey,
                            messageArguments: decision.FailureMessageArguments);

                    default:
                        throw new InvalidOperationException($"Unsupported auto-task decision kind '{decision.Kind}'.");
                }
            }

            return BuildFailedResult(
                session,
                state,
                "LoopLimit",
                $"Auto-task exceeded the maximum loop count of {options.MaxLoopIterations}.");
        }
        catch (OperationCanceledException)
        {
            session.MarkCancelled(state.Phase, "Auto task execution cancelled.");
            return new AutoTaskExecutionResult
            {
                Status = AutoTaskExecutionStatus.Cancelled,
                FinalProgress = session.GetSnapshot()
            };
        }
        catch (Exception ex)
        {
            return BuildFailedResult(
                session,
                state,
                "UnhandledException",
                ex.Message,
                ex);
        }
        finally
        {
            if (navigationSnapshots is not null)
            {
                await navigationSnapshots.DisposeAsync().ConfigureAwait(false);
            }

            if (navigationObservation is not null)
            {
                await navigationObservation.StopAsync().ConfigureAwait(false);
            }

            runtimeServices.GameUiState.ResetStabilizationState();
            _currentScriptExecutor = null;
            _currentSession = null;
        }
    }

    private static int ResolveDelay(int delayMs, AutoTaskExecutionOptions options)
    {
        return delayMs > 0 ? delayMs : options.DefaultDecisionDelayMs;
    }

    private static async Task<AutoTaskNavigationControllerResult> ExecuteScriptViaNavigationControllerAsync(
        INavigationObservationService observations,
        IScriptTaskFlowWorker worker,
        string scriptFilePath,
        ScriptExecutionOptions scriptOptions,
        AutoTaskExecutionOptions executionOptions,
        bool handlesSharedActivityResults,
        bool isRace,
        bool handoffOnScriptCompletedInLevel,
        Func<GameUiSnapshot, bool>? shouldCancelScriptInLevel,
        CancellationToken cancellationToken)
    {
        var controller = new AutoTaskNavigationController(
            observations,
            worker,
            acknowledgementTimeout: executionOptions.WorkerAcknowledgementTimeout,
            offLevelGracePeriod: executionOptions.ScriptOffLevelGracePeriod,
            handlesSharedActivityResults: handlesSharedActivityResults,
            handoffOnScriptCompletedInLevel: handoffOnScriptCompletedInLevel,
            shouldCancelScriptInLevel: shouldCancelScriptInLevel,
            raceUnknownTimeout: isRace ? executionOptions.StuckUiTimeout : null);
        return await controller.RunAsync(scriptFilePath, scriptOptions, cancellationToken).ConfigureAwait(false);
    }

    private static bool TryObserveFreeplayTargetRoundReached(
        AutoTaskRuntimeState state,
        GameUiSnapshot snapshot)
    {
        if (state.TryGetProperty<bool>(LoopStageAutoTaskStateKeys.TargetRoundReached, out var reached) &&
            reached)
        {
            return true;
        }

        if (!state.TryGetProperty<LoopStageRoundProgressTracker>(
                LoopStageAutoTaskStateKeys.RoundProgressTracker,
                out var tracker) ||
            !tracker.Observe(snapshot.StageState?.Round))
        {
            return false;
        }

        state.SetProperty(LoopStageAutoTaskStateKeys.TargetRoundReached, true);
        return true;
    }

    private static void SyncBattleOwnershipState(
        AutoTaskRuntimeState state,
        GameUiSnapshot snapshot,
        bool hasInterruptedScript,
        bool handlingPopupRewardChain)
    {
        if (snapshot.Vision is not { Status: "recognized" } ||
            !GameUiActionExecutor.IsFrameAfterLastInput(state, snapshot))
        {
            return;
        }

        var ownership = GameUiActionExecutor.GetBattleOwnershipState(state);

        if (snapshot.State is GameUiStateId.MainMenu
            or GameUiStateId.MapGrid
            or GameUiStateId.MapSearch
            or GameUiStateId.CollectionEvent
            or GameUiStateId.CollectionEventClaimable
            or GameUiStateId.MapCategorySelect)
        {
            if (ownership != StageBattleOwnershipState.Unlinked)
            {
                GameUiActionExecutor.ResetBattleOwnership(state);
            }

            return;
        }

        if (ownership is StageBattleOwnershipState.LinkedInBattle or StageBattleOwnershipState.ExitingUnlinked &&
            GameUiActionExecutor.IsOutOfBattleMenuState(snapshot))
        {
            GameUiActionExecutor.ResetBattleOwnership(state);
            return;
        }

        if (ownership == StageBattleOwnershipState.Unlinked &&
            !hasInterruptedScript &&
            !handlingPopupRewardChain &&
            !state.HasPendingScriptOutcome &&
            !GameUiActionExecutor.HasPendingStageEntry(state) &&
            IsUnlinkedBattleScreen(snapshot))
        {
            GameUiActionExecutor.SetBattleOwnershipState(state, StageBattleOwnershipState.ExitingUnlinked);
        }
    }

    private static bool IsUnlinkedBattleScreen(GameUiSnapshot snapshot)
    {
        return snapshot.State is GameUiStateId.InLevel or GameUiStateId.StageSettings ||
               (snapshot.Vision is { } vision && GameUiStateService.IsBattleMapConfirmation(vision));
    }

    private static bool ShouldTrackStuckUi(AutoTaskKind kind)
    {
        return kind is AutoTaskKind.Collection
            or AutoTaskKind.GoldBalloon
            or AutoTaskKind.BlackBorder
            or AutoTaskKind.MonkeyXp
            or AutoTaskKind.LoopStage
            or AutoTaskKind.Race;
    }

    private static void UpdateStageCompletion(
        AutoTaskRuntimeState state,
        AutoTaskExecutionSession session,
        GameUiSnapshot snapshot)
    {
        if (snapshot.State == GameUiStateId.Defeat)
        {
            state.RecordStageFailure();
            return;
        }

        if (state.TryRecordStageCompletion(snapshot.State))
        {
            session.MarkCompletedStageCount(
                state.CompletedStageCount,
                $"Recorded completed stage from result UI '{snapshot.State}'.");
        }
    }

    private AutoTaskRuntimeScriptPreview TryLoadScriptPreview(string filePath)
    {
        try
        {
            return _scriptPreviewService.Load(filePath);
        }
        catch
        {
            return new AutoTaskRuntimeScriptPreview
            {
                DisplayName = Path.GetFileNameWithoutExtension(filePath),
                Steps = Array.Empty<string>()
            };
        }
    }

    private static AutoTaskExecutionResult BuildFailedResult(
        AutoTaskExecutionSession session,
        AutoTaskRuntimeState state,
        string checkpoint,
        string message,
        Exception? exception = null,
        int? attempt = null,
        ScriptExecutionResult? scriptFailure = null,
        string? messageKey = null,
        object?[]? messageArguments = null)
    {
        session.MarkFailed(state.Phase, message);

        return new AutoTaskExecutionResult
        {
            Status = AutoTaskExecutionStatus.Failed,
            FinalProgress = session.GetSnapshot(),
            Exception = exception,
            Failure = new AutoTaskFailureDetails
            {
                Phase = state.Phase,
                UiState = state.LastUiSnapshot?.State ?? GameUiStateId.Unknown,
                Checkpoint = checkpoint,
                Attempt = attempt ?? state.ConsecutiveNavigationFailures,
                Message = message,
                MessageKey = messageKey,
                MessageArguments = messageArguments ?? [],
                ScriptFailure = scriptFailure
            }
        };
    }
}
