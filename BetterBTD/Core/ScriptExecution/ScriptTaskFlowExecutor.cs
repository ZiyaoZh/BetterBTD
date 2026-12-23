using BetterBTD.Models.ScriptExecution;
using BetterBTD.Core.ScriptExecution.Humanization;
using BetterBTD.Core.ScriptExecution.Runtime;
using BetterBTD.Services.Tasks.ScriptExecution;
using BetterBTD.Core.ScriptExecution.Handlers;
using BetterBTD.Core.GameControl;
using BetterBTD.Services.ChildSession;
using BetterBTD.Services.Diagnostics;
using BetterBTD.Services.Settings;
using BetterBTD.Services.Start.Capture;
using System.Diagnostics;
using System.Linq;

namespace BetterBTD.Core.ScriptExecution;

public sealed class ScriptTaskFlowExecutor : IScriptTaskFlowExecutionEngine
{
    private static readonly Lazy<ScriptTaskFlowExecutor> InstanceHolder = new(() => new ScriptTaskFlowExecutor());

    private readonly object _syncRoot = new();
    private readonly ScriptTaskFlowService _scriptTaskFlowService;
    private readonly ScriptInstructionHandlerRegistry _handlerRegistry;
    private readonly GameControlLeaseCoordinator _gameControlLeaseCoordinator;

    private readonly Func<bool> _isRuntimeLoggingEnabled;
    private readonly IErrorLogUploadService _errorLogUploadService;
    private bool _isRunning;
    private ScriptExecutionSession? _currentSession;
    private CancellationTokenSource? _currentCancellationSource;

    private ScriptTaskFlowExecutor()
        : this(
            GameControlLeaseCoordinator.Instance,
            isRuntimeLoggingEnabled: null,
            errorLogUploadService: TencentClsErrorLogUploadService.Instance)
    {
    }

    internal ScriptTaskFlowExecutor(
        GameControlLeaseCoordinator gameControlLeaseCoordinator,
        Func<bool>? isRuntimeLoggingEnabled = null,
        IErrorLogUploadService? errorLogUploadService = null)
    {
        _isRuntimeLoggingEnabled = isRuntimeLoggingEnabled ?? (() => ConfigurationService.Instance.Current.RuntimeLoggingEnabled);
        _errorLogUploadService = errorLogUploadService ?? NullErrorLogUploadService.Instance;
        _scriptTaskFlowService = ScriptTaskFlowService.Instance;
        _handlerRegistry = ScriptInstructionHandlerRegistry.Instance;
        _gameControlLeaseCoordinator = gameControlLeaseCoordinator ??
            throw new ArgumentNullException(nameof(gameControlLeaseCoordinator));
    }

    public static ScriptTaskFlowExecutor Instance => InstanceHolder.Value;

    public bool IsRunning
    {
        get
        {
            lock (_syncRoot)
            {
                return _isRunning;
            }
        }
    }

    public ScriptExecutionProgressSnapshot? CurrentProgress
    {
        get
        {
            lock (_syncRoot)
            {
                return _currentSession?.GetSnapshot();
            }
        }
    }

    public event EventHandler<ScriptExecutionProgressSnapshot>? ProgressChanged;

    public event EventHandler<ScriptExecutionRuntimeLogEntry>? RuntimeLogEmitted;

    public bool RequestPause()
    {
        ScriptExecutionSession? session;
        lock (_syncRoot)
        {
            session = _currentSession;
        }

        return session?.RequestPause() == true;
    }

    public bool Resume()
    {
        ScriptExecutionSession? session;
        lock (_syncRoot)
        {
            session = _currentSession;
        }

        return session?.Resume() == true;
    }

    public bool RequestStop()
    {
        lock (_syncRoot)
        {
            if (_currentCancellationSource is null)
            {
                return false;
            }

            _currentCancellationSource.Cancel();
            return true;
        }
    }

    public Task<ScriptExecutionResult> ExecuteAsync(
        string filePath,
        ScriptExecutionOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        var taskFlow = _scriptTaskFlowService.LoadFromFile(filePath);
        return ExecuteAsync(taskFlow, options, cancellationToken);
    }

    public async Task<ScriptExecutionResult> ExecuteAsync(
        ScriptTaskFlow taskFlow,
        ScriptExecutionOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(taskFlow);
        ChildSessionRuntimeState.EnsurePrimaryCanControl();

        using var gameControlScope = _gameControlLeaseCoordinator.AcquireOrJoinForScriptExecution();
        using var inputArbiterLease = AcquireInputArbiterLease();
        using var linkedCancellationSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cancellationToken = linkedCancellationSource.Token;
        options ??= new ScriptExecutionOptions();
        var runtimeServices = options.RuntimeServices ?? ScriptExecutionRuntimeServiceFactory.CreateDefault(options.Deployment?.Cooperative == true);
        var executedStepCount = 0;
        var lastCompletedStepIndex = -1;
        var normalizedStartStepIndex = taskFlow.Steps.Count == 0
            ? 0
            : Math.Clamp(options.StartStepIndex, 0, taskFlow.Steps.Count);
        var normalizedEndStepIndexExclusive = options.EndStepIndexExclusive.HasValue
            ? Math.Clamp(options.EndStepIndexExclusive.Value, 0, taskFlow.Steps.Count)
            : taskFlow.Steps.Count;
        if (normalizedEndStepIndexExclusive < normalizedStartStepIndex)
        {
            throw new ArgumentException(
                "The script execution end step must be greater than or equal to the start step.",
                nameof(options));
        }
        var runtimeLoggingEnabled = _isRuntimeLoggingEnabled();
        var humanizationPolicy = options.HumanizationPolicy ?? ScriptHumanizationPolicy.Create(options.HumanizationProfile);
        using var observation = ExecutionObservationScope.Begin(runtimeLoggingEnabled, isolated: true);
        using var humanizationScope = ScriptInputHumanizationScope.Push(humanizationPolicy);
        var executionSession = new ScriptExecutionSession(taskFlow.SourceFilePath, enableFileLogging: runtimeLoggingEnabled)
        {
            CheckBattleNotice = options.CheckBattleNotice
        };

        EnterRunningState(executionSession, linkedCancellationSource);
        try
        {
            using var runtimeLogScope = ScriptExecutionRuntimeDiagnostics.PushLogger(executionSession.RuntimeLogger);
            ValidateRuntimePrerequisites(options, runtimeServices);
            executionSession.MarkStarted();
            if (humanizationPolicy.IsEnabled)
            {
                ScriptExecutionRuntimeDiagnostics.Info(
                    ScriptExecutionRuntimeLogCategory.Session,
                    $"Script execution humanization enabled | profile={humanizationPolicy.Profile}.");
            }

            var store = ScriptExperienceStore.Local;
            var cooperative = options.Deployment?.Cooperative == true;
            var experiencePath = cooperative || options.ExperienceMode == ScriptExperienceMode.Off
                ? null : store.GetPath(taskFlow);
            var experience = cooperative ? await store.LoadCooperativeAsync(taskFlow, cancellationToken).ConfigureAwait(false) :
                experiencePath is null ? null :
                await store.LoadAsync(experiencePath, options.ExperienceMode, cancellationToken).ConfigureAwait(false);

            var bounds = cooperative && experience is not null ? ScriptExperienceStore.UpgradeBounds(experience) : null;
            var deployment = options.Deployment;
            var state = deployment?.State ?? new ScriptExecutionState();
            if (deployment != null) deployment.Restore(taskFlow, normalizedStartStepIndex);
            else state.SeedMonkeyStates(taskFlow.Document.MonkeyObjects);
            if (deployment == null && normalizedStartStepIndex > 0 && normalizedStartStepIndex < taskFlow.Steps.Count)
            {
                var startStep = taskFlow.Steps[normalizedStartStepIndex];
                executionSession.MarkContextBuilding(
                    startStep.Index,
                    startStep.CommandType.ToString(),
                    $"Building runtime context from {normalizedStartStepIndex} prior step(s).");

                var contextBuildSummary = ScriptExecutionRuntimeContextBuilder.Build(
                    taskFlow,
                    state,
                    normalizedStartStepIndex);

                await executionSession
                    .ReachCheckpointAsync(
                        "BuildRuntimeContextCompleted",
                        $"Built runtime context from {contextBuildSummary.ReplayedStepCount} prior step(s); applied {contextBuildSummary.MutatedStepCount} runtime state update(s).",
                        null,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            var drawOverlay = options.Overlay ?? ConfigurationService.Instance.ScriptOverlayEnabled;
            if (drawOverlay)
                deployment ??= DeploymentRun.ForOverlay(taskFlow, state, normalizedStartStepIndex);
            using var overlay = drawOverlay && deployment != null
                ? DeploymentOverlay.Follow(deployment, executionSession) : null;

            foreach (var step in taskFlow.Steps
                         .Skip(normalizedStartStepIndex)
                         .TakeWhile(step => step.Index < normalizedEndStepIndexExclusive))
            {
                cancellationToken.ThrowIfCancellationRequested();
                observation?.Reset($"Step {step.Index + 1} ({step.CommandType})");
                executionSession.EnterStep(step.Index, step.CommandType.ToString());
                await executionSession
                    .ReachCheckpointAsync("BeforeInstruction", "Waiting to enter instruction handler.", null, cancellationToken)
                    .ConfigureAwait(false);

                var context = new ScriptInstructionExecutionContext
                {
                    TaskFlow = taskFlow,
                    Step = step,
                    State = state,
                    Options = options,
                    Deployment = deployment,
                    RuntimeServices = runtimeServices,
                    ExecutionSession = executionSession,
                    Experience = experience,
                    SoloUpgradeBounds = bounds,
                    HumanizationPolicy = humanizationPolicy
                };

                var skipped = deployment?.Begin() == true;
                if (!skipped)
                {
                    var handler = _handlerRegistry.GetRequiredHandler(step.CommandType);
                    await handler.HandleAsync(context, cancellationToken).ConfigureAwait(false);
                }
                deployment?.Complete(step, skipped);

                observation?.Reset("Instruction completed");
                executedStepCount++;
                lastCompletedStepIndex = step.Index;
                executionSession.MarkStepCompleted(executedStepCount, lastCompletedStepIndex);

                if (skipped) continue;
                var baseInstructionIntervalMs = ResolveInstructionInterval(step, options);
                var instructionIntervalMs = humanizationPolicy.SampleDelayMilliseconds(
                    baseInstructionIntervalMs,
                    ScriptDelayKind.InstructionInterval);
                if (instructionIntervalMs > 0)
                {
                    await executionSession
                        .ReachCheckpointAsync("InstructionInterval", $"Waiting {instructionIntervalMs} ms before next instruction.", null, cancellationToken)
                        .ConfigureAwait(false);
                    await executionSession.DelayAsync(instructionIntervalMs, cancellationToken).ConfigureAwait(false);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (experiencePath is not null && experience is not null)
            {
                await store.SaveAsync(experiencePath, experience, cancellationToken).ConfigureAwait(false);
            }

            executionSession.MarkCompleted(executedStepCount, lastCompletedStepIndex);
            var finalProgress = executionSession.GetSnapshot();

            return new ScriptExecutionResult
            {
                Status = ScriptExecutionStatus.Completed,
                ExecutedStepCount = executedStepCount,
                LastCompletedStepIndex = lastCompletedStepIndex,
                FinalProgress = finalProgress
            };
        }
        catch (OperationCanceledException)
        {
            executionSession.MarkCancelled(executedStepCount, lastCompletedStepIndex);
            return new ScriptExecutionResult
            {
                Status = ScriptExecutionStatus.Cancelled,
                ExecutedStepCount = executedStepCount,
                LastCompletedStepIndex = lastCompletedStepIndex,
                FinalProgress = executionSession.GetSnapshot()
            };
        }
        catch (Exception ex)
        {
            var progress = executionSession.GetSnapshot();
            executionSession.MarkFailed(executedStepCount, lastCompletedStepIndex, ex.Message);
            var instructionError = ex as ScriptExecutionException;
            var failure = new ScriptExecutionFailureDetails
            {
                StepIndex = instructionError?.StepIndex ?? progress.CurrentStepIndex,
                CommandType = instructionError?.CommandType ?? progress.CurrentCommandType,
                Checkpoint = instructionError?.Checkpoint ?? progress.CurrentCheckpoint,
                Attempt = instructionError?.Attempt ?? progress.CurrentAttempt,
                Message = ex.Message,
                MessageKey = instructionError?.MessageKey ?? ex.Data["LocalizationKey"] as string ?? string.Empty,
                MessageArguments = instructionError?.MessageArguments ?? ex.Data["LocalizationArguments"] as object?[] ?? []
            };
            options.OnFailure?.Invoke(failure);
            if (observation is not null)
            {
                var archived = executionSession.RuntimeLogger.ArchiveFailure(observation, failure, progress, ex);
                if (archived is not null && !options.SuppressStandaloneErrorUpload)
                {
                    var exceptionType = ex.GetBaseException().GetType().Name;
                    var metadata = new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["step_index"] = failure.StepIndex.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        ["command_type"] = failure.CommandType,
                        ["checkpoint"] = failure.Checkpoint,
                        ["attempt"] = failure.Attempt.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        ["exception_type"] = exceptionType
                    };

                    _errorLogUploadService.QueueUpload(new ErrorLogUploadRequest
                    {
                        Source = ErrorLogUploadSource.ScriptFailure,
                        OccurredAt = DateTimeOffset.UtcNow,
                        FingerprintKey = $"script|{failure.CommandType}|{failure.Checkpoint}|{exceptionType}",
                        Message = failure.Message,
                        LogText = archived.LogText,
                        ObservationImagePath = archived.ObservationImagePath,
                        Metadata = metadata
                    });
                }
            }

            return new ScriptExecutionResult
            {
                Status = ScriptExecutionStatus.Failed,
                ExecutedStepCount = executedStepCount,
                LastCompletedStepIndex = lastCompletedStepIndex,
                Exception = ex,
                FinalProgress = executionSession.GetSnapshot(),
                Failure = failure
            };
        }
        finally
        {
            try
            {
                runtimeServices.Input.ReleaseAllKeys();
                gameControlScope.ConfirmInputReleased();
            }
            catch (Exception ex)
            {
                gameControlScope.MarkPoisoned();
                Debug.WriteLine($"Script input release failed; the control lease was poisoned: {ex}");
                ScriptExecutionRuntimeDiagnostics.Error(
                    ScriptExecutionRuntimeLogCategory.Action,
                    $"Input release failed during script cleanup: {ex.GetBaseException().Message}");
            }
            finally
            {
                executionSession.DisposeRuntimeLogging();
                ExitRunningState();
            }
        }
    }

    private static InputArbiterLease AcquireInputArbiterLease()
    {
        var context = GameInputArbiterContext.Current;
        if (context is null)
        {
            return InputArbiterLease.None;
        }

        var ownerId = $"script-{Guid.NewGuid():N}";
        if (context.Arbiter.TryAcquire(
                ownerId,
                GameInputPriority.Script,
                out var lease,
                context.NavigationLease.OwnerId))
        {
            return lease;
        }

        throw ScriptExecutionException.WithLocalization(
            new InvalidOperationException("Unable to acquire the script input scope from the navigation controller."),
            "Editor.Runtime.Error.InputScopeUnavailable");
    }

    private static int ResolveInstructionInterval(ScriptTaskFlowStep step, ScriptExecutionOptions options)
    {
        return ScriptInstructionHandlerSupport.ResolveInstructionIntervalMilliseconds(step, options);
    }

    private static void ValidateRuntimePrerequisites(
        ScriptExecutionOptions options,
        ScriptExecutionRuntimeServices runtimeServices)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(runtimeServices);

        if (options.RequireCaptureService && !runtimeServices.Capture.IsRunning)
        {
            throw ScriptExecutionException.WithLocalization(
                new InvalidOperationException("Game capture service must be running before executing a script task flow."),
                "Editor.Runtime.Error.CaptureNotRunning");
        }

        if (options.RequireTargetWindow && !runtimeServices.Input.TryGetTargetWindowInfo(out _))
        {
            throw ScriptExecutionException.WithLocalization(
                new InvalidOperationException("Target game window is not available for script execution."),
                "Editor.Runtime.Error.TargetWindowUnavailable");
        }
    }

    private void EnterRunningState(
        ScriptExecutionSession executionSession,
        CancellationTokenSource cancellationSource)
    {
        ArgumentNullException.ThrowIfNull(executionSession);
        ArgumentNullException.ThrowIfNull(cancellationSource);

        lock (_syncRoot)
        {
            if (_isRunning)
            {
                throw ScriptExecutionException.WithLocalization(
                    new InvalidOperationException("Another script task flow is already running."),
                    "Editor.Runtime.Error.AlreadyRunning");
            }

            _isRunning = true;
            _currentSession = executionSession;
            _currentCancellationSource = cancellationSource;
            _currentSession.ProgressChanged += OnCurrentSessionProgressChanged;
            _currentSession.RuntimeLogAdded += OnCurrentSessionRuntimeLogAdded;
        }
    }

    private void ExitRunningState()
    {
        ScriptExecutionSession? session;
        lock (_syncRoot)
        {
            session = _currentSession;
            if (session is not null)
            {
                session.ProgressChanged -= OnCurrentSessionProgressChanged;
                session.RuntimeLogAdded -= OnCurrentSessionRuntimeLogAdded;
            }

            _currentSession = null;
            _currentCancellationSource = null;
            _isRunning = false;
        }
    }

    private void OnCurrentSessionProgressChanged(object? sender, ScriptExecutionProgressSnapshot snapshot)
    {
        ProgressChanged?.Invoke(this, snapshot);
    }

    private void OnCurrentSessionRuntimeLogAdded(object? sender, ScriptExecutionRuntimeLogEntry entry)
    {
        RuntimeLogEmitted?.Invoke(this, entry);
    }
}
