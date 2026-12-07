using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using Btd6.AutoVision;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.GameElements;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Core.AutoTasks.Runtime;
using BetterBTD.Services.Tasks.AutoTasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterBTD.ViewModels;

public sealed record RuntimeHudField(string Label, string Value);

public sealed record RuntimeNavigationNode(string Label, bool IsTarget);

public sealed class TaskRuntimeWindowViewModel : ObservableObject, IDisposable
{
    private static readonly Brush PendingStateBrush = CreateBrush("#FF8A93A6");
    private static readonly Brush RunningStateBrush = CreateBrush("#FF57A6FF");
    private static readonly Brush CompletedStateBrush = CreateBrush("#FF49B675");
    private static readonly Brush FailedStateBrush = CreateBrush("#FFE35D6A");
    private static readonly Brush CancelledStateBrush = CreateBrush("#FFE8A344");
    private static readonly Brush PendingCardBrush = CreateBrush("#1A8A93A6");
    private static readonly Brush RunningCardBrush = CreateBrush("#1857A6FF");
    private static readonly Brush CompletedCardBrush = CreateBrush("#1649B675");
    private static readonly Brush FailedCardBrush = CreateBrush("#1AE35D6A");
    private static readonly Brush CancelledCardBrush = CreateBrush("#1AE8A344");
    private static readonly Brush PendingTitleBrush = CreateBrush("#FF8F9CAF");
    private static readonly Brush RunningTitleBrush = CreateBrush("#FFF3F6FB");
    private static readonly Brush CompletedTitleBrush = CreateBrush("#FFD6DDEA");
    private static readonly Brush FailedTitleBrush = CreateBrush("#FFFFB2BA");
    private static readonly Brush CancelledTitleBrush = CreateBrush("#FFFFD39A");

    private readonly LocalizationService _localizationService;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _runtimeDurationTimer;
    private readonly TimeProvider _timeProvider;
    private readonly Func<TaskRuntimeWindowViewModel, CancellationToken, Task<bool>> _preflightAsync;
    private readonly Func<TaskRuntimeWindowViewModel, Task> _startExecutionAsync;
    private readonly Action _requestStop;
    private readonly object _progressDispatchSync = new();

    private string _windowTitle = string.Empty;
    private string _taskDisplayName = string.Empty;
    private string _taskSummaryText = string.Empty;
    private const string MissingValue = "—";
    private GameUiSnapshot? _observedSnapshot;
    private GameUiSnapshot? _targetSnapshot;
    private VisionControl? _navigationTarget;
    private IReadOnlyList<RuntimeHudField> _hudFields = [];
    private IReadOnlyList<RuntimeNavigationNode> _navigationNodes = [];
    private string _navigationRootText = MissingValue;
    private string _currentPhaseText = string.Empty;
    private string _currentActivityText = string.Empty;
    private string _activityStatusText = string.Empty;
    private string _completedStageCountText = string.Empty;
    private string _runtimeDurationText = string.Empty;
    private bool _isRunning;
    private bool _isStopRequested;
    private bool _isRuntimeDurationActive;
    private bool _isDisposed;
    private int _operationIntervalMs = 200;
    private DateTimeOffset? _runtimeStartedAt;
    private ScriptExecutionStepItem? _focusedStep;
    private ScriptExecutionStepItem? _selectedStep;
    private string _sequenceSignature = string.Empty;
    private AutoTaskProgressSnapshot? _pendingProgressSnapshot;
    private bool _isProgressFlushScheduled;
    private bool _acceptProgressSnapshots;
    private CancellationTokenSource? _preflightCancellationSource;
    private CancellationTokenSource? _navigationObservationCancellationSource;

    public TaskRuntimeWindowViewModel(
        LocalizationService localizationService,
        string taskDisplayName,
        string taskSummaryText,
        int operationIntervalMs,
        Func<TaskRuntimeWindowViewModel, Task> startExecutionAsync,
        Action requestStop,
        TimeProvider? timeProvider = null,
        Func<TaskRuntimeWindowViewModel, CancellationToken, Task<bool>>? preflightAsync = null)
    {
        _localizationService = localizationService ?? throw new ArgumentNullException(nameof(localizationService));
        _dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _preflightAsync = preflightAsync ?? ((_, _) => Task.FromResult(true));
        _startExecutionAsync = startExecutionAsync ?? throw new ArgumentNullException(nameof(startExecutionAsync));
        _requestStop = requestStop ?? throw new ArgumentNullException(nameof(requestStop));
        _operationIntervalMs = Math.Clamp(operationIntervalMs, 20, 5000);
        _runtimeDurationTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _runtimeDurationTimer.Tick += OnRuntimeDurationTimerTick;

        UpdateTaskMetadata(taskDisplayName, taskSummaryText);
        UpdateObservationDisplay();
        _currentPhaseText = _localizationService.T("Tasks.Runtime.NotStarted");
        _currentActivityText = _localizationService.T("Tasks.Runtime.NotStarted");
        _activityStatusText = _localizationService.T("Tasks.Runtime.NotStarted");
        var runtimeMetricPlaceholder = _localizationService.T("Tasks.Runtime.Metrics.NotStarted");
        _completedStageCountText = runtimeMetricPlaceholder;
        _runtimeDurationText = runtimeMetricPlaceholder;

        StartCommand = new AsyncRelayCommand(StartExecutionAsync, CanStartExecution);
        StopCommand = new RelayCommand(StopExecution, CanStopExecution);

        SetSequencePlaceholder(_localizationService.T("Tasks.Runtime.ScriptPending"));
    }

    public ObservableCollection<ScriptExecutionStepItem> Steps { get; } = [];

    public IAsyncRelayCommand StartCommand { get; }

    public IRelayCommand StopCommand { get; }

    public string WindowTitle
    {
        get => _windowTitle;
        private set => SetProperty(ref _windowTitle, value);
    }

    public string TaskDisplayName
    {
        get => _taskDisplayName;
        private set => SetProperty(ref _taskDisplayName, value);
    }

    public string TaskSummaryText
    {
        get => _taskSummaryText;
        private set => SetProperty(ref _taskSummaryText, value);
    }

    public IReadOnlyList<RuntimeHudField> HudFields => _hudFields;

    public IReadOnlyList<RuntimeNavigationNode> NavigationNodes => _navigationNodes;

    public string NavigationRootText => _navigationRootText;

    public string InformationTitle => _localizationService.T("Tasks.Runtime.Status");

    public string NavigationTitle => _localizationService.T("Tasks.Runtime.Navigation");

    public string CurrentPhaseText
    {
        get => _currentPhaseText;
        private set => SetProperty(ref _currentPhaseText, value);
    }

    public string CurrentActivityText
    {
        get => _currentActivityText;
        private set => SetProperty(ref _currentActivityText, value);
    }

    public string ActivityStatusText
    {
        get => _activityStatusText;
        private set => SetProperty(ref _activityStatusText, value);
    }

    public bool IsRunning
    {
        get => _isRunning;
        private set
        {
            if (!SetProperty(ref _isRunning, value))
            {
                return;
            }

            StartCommand.NotifyCanExecuteChanged();
            StopCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(CanEditOperationInterval));
        }
    }

    public int OperationIntervalMs
    {
        get => _operationIntervalMs;
        set => SetProperty(ref _operationIntervalMs, Math.Clamp(value, 20, 5000));
    }

    public bool CanEditOperationInterval => !IsRunning;

    public ScriptExecutionStepItem? FocusedStep
    {
        get => _focusedStep;
        private set => SetProperty(ref _focusedStep, value);
    }

    public ScriptExecutionStepItem? SelectedStep
    {
        get => _selectedStep;
        set => SetProperty(ref _selectedStep, value);
    }

    public string SequenceTitle => _localizationService.T("Tasks.Runtime.Sequence");

    public string ActivityTitle => _localizationService.T("Tasks.Runtime.ActivityTitle");

    public string CurrentPhaseLabel => _localizationService.T("Tasks.Runtime.Activity.Phase");

    public string CurrentActivityLabel => _localizationService.T("Tasks.Runtime.Activity.Action");

    public string ActivityStatusLabel => _localizationService.T("Tasks.Runtime.Activity.Status");

    public string CompletedStageCountTitle => _localizationService.T("Tasks.Runtime.Metrics.CompletedStages");

    public string RuntimeDurationTitle => _localizationService.T("Tasks.Runtime.Metrics.RuntimeDuration");

    public string CompletedStageCountText
    {
        get => _completedStageCountText;
        private set => SetProperty(ref _completedStageCountText, value);
    }

    public string RuntimeDurationText
    {
        get => _runtimeDurationText;
        private set => SetProperty(ref _runtimeDurationText, value);
    }

    public string OperationIntervalLabel => _localizationService.T("Tasks.Runtime.OperationInterval");

    public string StartText => _localizationService.T("Tasks.Start");

    public string StopText => _localizationService.T("Tasks.Stop");

    public void UpdateTaskMetadata(string taskDisplayName, string taskSummaryText)
    {
        TaskDisplayName = string.IsNullOrWhiteSpace(taskDisplayName)
            ? _localizationService.T("Tasks.Runtime.UnknownTask")
            : taskDisplayName;
        TaskSummaryText = taskSummaryText?.Trim() ?? string.Empty;
        WindowTitle = $"{_localizationService.T("Tasks.Runtime.WindowTitle")} - {TaskDisplayName}";
    }

    public void PostProgressSnapshot(AutoTaskProgressSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var shouldScheduleFlush = false;
        lock (_progressDispatchSync)
        {
            if (!_acceptProgressSnapshots)
            {
                return;
            }

            _pendingProgressSnapshot = snapshot;
            if (_isProgressFlushScheduled)
            {
                return;
            }

            _isProgressFlushScheduled = true;
            shouldScheduleFlush = true;
        }

        if (!shouldScheduleFlush)
        {
            return;
        }

        if (_dispatcher.CheckAccess())
        {
            FlushPendingProgressSnapshots();
            return;
        }

        _ = _dispatcher.InvokeAsync(FlushPendingProgressSnapshots, DispatcherPriority.Render);
    }

    public void ApplyProgressSnapshot(AutoTaskProgressSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var isActiveRunState = snapshot.RunState is AutoTaskRunState.Running
            or AutoTaskRunState.PauseRequested
            or AutoTaskRunState.Paused;
        IsRunning = isActiveRunState;
        UpdateRuntimeMetrics(snapshot, isActiveRunState);
        var source = isActiveRunState && snapshot.NavigationTarget is not null ? snapshot.LastUiSnapshot : null;
        if (!ReferenceEquals(_targetSnapshot, source) || !ReferenceEquals(_navigationTarget, snapshot.NavigationTarget))
        {
            _targetSnapshot = source;
            _navigationTarget = source is null ? null : snapshot.NavigationTarget;
            UpdateObservationDisplay();
        }

        EnsureSequence(snapshot);
        UpdateSequenceProgress(snapshot);
        UpdateActivityDisplay(snapshot);
    }

    private async Task ObserveNavigationSnapshotsAsync(
        INavigationObservationService observations,
        CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var observation in observations.SubscribeAsync(cancellationToken).ConfigureAwait(false))
            {
                if (_isDisposed || cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                void Apply()
                {
                    if (_isDisposed || cancellationToken.IsCancellationRequested)
                    {
                        return;
                    }

                    ApplyNavigationObservation(observation);
                }

                if (_dispatcher.CheckAccess())
                {
                    Apply();
                }
                else
                {
                    await _dispatcher.InvokeAsync(Apply, DispatcherPriority.DataBind);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    internal void ApplyNavigationObservation(NavigationObservation observation)
    {
        ArgumentNullException.ThrowIfNull(observation);
        _observedSnapshot = observation.Snapshot;
        UpdateObservationDisplay();
    }

    public FailureArtifactLink FailureArtifacts { get; } = new();

    public void ApplyResult(AutoTaskExecutionResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        FailureArtifacts.DirectoryPath = result.FailureArtifactDirectory;
        ClearNavigationTarget();
        StopAcceptingProgressSnapshots();
        StopObservingNavigationSnapshots();
        IsRunning = false;
        CompletedStageCountText = result.FinalProgress.CompletedStageCount.ToString(CultureInfo.InvariantCulture);
        StopRuntimeDuration();
        EnsureSequence(result.FinalProgress);
        UpdateSequenceProgress(result.FinalProgress);

        var finalText = result.Status switch
        {
            AutoTaskExecutionStatus.Completed => _localizationService.T("Tasks.Runtime.Completed"),
            AutoTaskExecutionStatus.Cancelled => _localizationService.T("Tasks.Runtime.Cancelled"),
            AutoTaskExecutionStatus.Failed => string.Format(
                _localizationService.T("Tasks.Runtime.Failed"),
                result.Failure?.ScriptFailure is { } scriptFailure
                    ? _localizationService.FormatScriptFailure(scriptFailure)
                    : result.Failure?.Message ?? result.Exception?.Message ?? _localizationService.T("Tasks.Runtime.UnknownError")),
            _ => _localizationService.T("Tasks.Runtime.UnknownResult")
        };

        CurrentPhaseText = LocalizeEnum("Tasks.Runtime.Phase", result.FinalProgress.Phase);
        CurrentActivityText = LocalizeEnum("Tasks.Runtime.Activity", result.FinalProgress.CurrentActivity);
        ActivityStatusText = finalText;
    }

    public void ApplyUnexpectedException(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        ClearNavigationTarget();
        StopAcceptingProgressSnapshots();
        StopObservingNavigationSnapshots();
        IsRunning = false;
        StopRuntimeDuration();
        CurrentPhaseText = LocalizeEnum("Tasks.Runtime.Phase", AutoTaskPhase.Failed);
        CurrentActivityText = LocalizeEnum("Tasks.Runtime.Activity", AutoTaskActivityKind.None);
        ActivityStatusText = string.Format(_localizationService.T("Tasks.Runtime.UnexpectedError"), exception.Message);
    }

    public void HandleWindowClosing()
    {
        _preflightCancellationSource?.Cancel();
        StopObservingNavigationSnapshots();
        if (IsRunning)
        {
            StopExecution();
        }
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _preflightCancellationSource?.Cancel();
        StopObservingNavigationSnapshots();
        StopRuntimeDuration();
        _runtimeDurationTimer.Tick -= OnRuntimeDurationTimerTick;
    }

    private async Task StartExecutionAsync()
    {
        using var preflightCancellationSource = new CancellationTokenSource();
        _preflightCancellationSource = preflightCancellationSource;
        try
        {
            if (!await _preflightAsync(this, preflightCancellationSource.Token) ||
                preflightCancellationSource.IsCancellationRequested ||
                _isDisposed)
            {
                return;
            }

            PrepareForExecution();
            await _startExecutionAsync(this);
        }
        catch (OperationCanceledException) when (preflightCancellationSource.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            ApplyUnexpectedException(ex);
        }
        finally
        {
            if (ReferenceEquals(_preflightCancellationSource, preflightCancellationSource))
            {
                _preflightCancellationSource = null;
            }
        }
    }

    private bool CanStartExecution()
    {
        return !IsRunning;
    }

    private bool CanStopExecution()
    {
        return IsRunning && !_isStopRequested;
    }

    private void StopExecution()
    {
        if (_isStopRequested)
        {
            return;
        }

        _isStopRequested = true;
        StopCommand.NotifyCanExecuteChanged();
        StopRuntimeDuration();
        _requestStop();
        ActivityStatusText = _localizationService.T("Tasks.Runtime.StopRequested");
    }

    private void PrepareForExecution()
    {
        BeginAcceptingProgressSnapshots();
        _isStopRequested = false;
        _sequenceSignature = string.Empty;
        CompletedStageCountText = _localizationService.T("Tasks.Runtime.Metrics.NotStarted");
        BeginRuntimeDuration();
        SetSequencePlaceholder(_localizationService.T("Tasks.Runtime.ScriptPending"));
        _observedSnapshot = null;
        ClearNavigationTarget();
        StopObservingNavigationSnapshots();
        _navigationObservationCancellationSource = new CancellationTokenSource();
        _ = ObserveNavigationSnapshotsAsync(
            NavigationObservationService.Instance,
            _navigationObservationCancellationSource.Token);
        FocusedStep = Steps.FirstOrDefault();
        IsRunning = true;
        CurrentPhaseText = LocalizeEnum("Tasks.Runtime.Phase", AutoTaskPhase.PreparingStage);
        CurrentActivityText = LocalizeEnum("Tasks.Runtime.Activity", AutoTaskActivityKind.Preparing);
        ActivityStatusText = _localizationService.T("Tasks.Runtime.Starting");
    }

    private void BeginAcceptingProgressSnapshots()
    {
        lock (_progressDispatchSync)
        {
            _acceptProgressSnapshots = true;
            _pendingProgressSnapshot = null;
            _isProgressFlushScheduled = false;
        }
    }

    private void StopAcceptingProgressSnapshots()
    {
        lock (_progressDispatchSync)
        {
            _acceptProgressSnapshots = false;
            _pendingProgressSnapshot = null;
            _isProgressFlushScheduled = false;
        }
    }

    private void StopObservingNavigationSnapshots()
    {
        _navigationObservationCancellationSource?.Cancel();
        _navigationObservationCancellationSource?.Dispose();
        _navigationObservationCancellationSource = null;
    }

    private void UpdateRuntimeMetrics(AutoTaskProgressSnapshot snapshot, bool isActiveRunState)
    {
        CompletedStageCountText = snapshot.CompletedStageCount.ToString(CultureInfo.InvariantCulture);

        if (!isActiveRunState)
        {
            StopRuntimeDuration();
            return;
        }

        if (!_isRuntimeDurationActive || _isStopRequested)
        {
            return;
        }

        if (snapshot.StartedAt != default)
        {
            _runtimeStartedAt = snapshot.StartedAt;
        }

        UpdateRuntimeDuration();
    }

    private void BeginRuntimeDuration()
    {
        _runtimeStartedAt = _timeProvider.GetUtcNow();
        _isRuntimeDurationActive = true;
        RuntimeDurationText = FormatRuntimeDuration(TimeSpan.Zero);
        _runtimeDurationTimer.Start();
    }

    private void StopRuntimeDuration()
    {
        if (!_isRuntimeDurationActive)
        {
            return;
        }

        UpdateRuntimeDuration();
        _isRuntimeDurationActive = false;
        _runtimeDurationTimer.Stop();
    }

    private void OnRuntimeDurationTimerTick(object? sender, EventArgs e)
    {
        UpdateRuntimeDuration();
    }

    private void UpdateRuntimeDuration()
    {
        if (!_isRuntimeDurationActive || _runtimeStartedAt is not { } startedAt)
        {
            return;
        }

        var elapsed = _timeProvider.GetUtcNow() - startedAt;
        RuntimeDurationText = FormatRuntimeDuration(elapsed);
    }

    private static string FormatRuntimeDuration(TimeSpan duration)
    {
        var totalSeconds = Math.Max(0L, (long)Math.Floor(duration.TotalSeconds));
        var hours = totalSeconds / 3600;
        var minutes = totalSeconds % 3600 / 60;
        var seconds = totalSeconds % 60;

        return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00}", hours, minutes, seconds);
    }

    private void FlushPendingProgressSnapshots()
    {
        while (true)
        {
            AutoTaskProgressSnapshot? snapshot;
            lock (_progressDispatchSync)
            {
                if (!_acceptProgressSnapshots)
                {
                    _pendingProgressSnapshot = null;
                    _isProgressFlushScheduled = false;
                    return;
                }

                snapshot = _pendingProgressSnapshot;
                _pendingProgressSnapshot = null;
                if (snapshot is null)
                {
                    _isProgressFlushScheduled = false;
                    return;
                }
            }

            ApplyProgressSnapshot(snapshot);
        }
    }

    private void EnsureSequence(AutoTaskProgressSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        if (snapshot.ActiveScriptSteps.Count == 0)
        {
            if (Steps.Count == 0 || !string.Equals(_sequenceSignature, "placeholder", StringComparison.Ordinal))
            {
                SetSequencePlaceholder(_localizationService.T("Tasks.Runtime.ScriptPending"));
            }

            return;
        }

        var signature = $"{snapshot.ActiveScriptPath}\n{string.Join("\n", snapshot.ActiveScriptSteps)}";
        if (string.Equals(signature, _sequenceSignature, StringComparison.Ordinal))
        {
            return;
        }

        _sequenceSignature = signature;
        Steps.Clear();

        for (var index = 0; index < snapshot.ActiveScriptSteps.Count; index++)
        {
            var title = snapshot.ActiveScriptSteps[index];
            Steps.Add(new ScriptExecutionStepItem(index, title, title));
        }

        SetAllStepsToPending();
        FocusedStep = ResolveFocusedStep(snapshot.ActiveScriptProgress?.CurrentStepIndex ?? -1);
    }

    private void SetSequencePlaceholder(string title)
    {
        _sequenceSignature = "placeholder";
        Steps.Clear();
        var placeholder = new ScriptExecutionStepItem(0, title, title);
        Steps.Add(placeholder);
        ApplyStepVisual(
            placeholder,
            _localizationService.T("Tasks.Runtime.Step.Pending"),
            PendingStateBrush,
            PendingCardBrush,
            isCurrent: false,
            PendingTitleBrush);
    }

    private void SetAllStepsToPending()
    {
        foreach (var step in Steps)
        {
            ApplyStepVisual(
                step,
                _localizationService.T("Tasks.Runtime.Step.Pending"),
                PendingStateBrush,
                PendingCardBrush,
                isCurrent: false,
                PendingTitleBrush);
        }
    }

    private void UpdateSequenceProgress(AutoTaskProgressSnapshot snapshot)
    {
        if (string.Equals(_sequenceSignature, "placeholder", StringComparison.Ordinal))
        {
            return;
        }

        if (snapshot.ActiveScriptProgress is null)
        {
            SetAllStepsToPending();
            FocusedStep = Steps.FirstOrDefault();
            return;
        }

        var progress = snapshot.ActiveScriptProgress;
        for (var index = 0; index < Steps.Count; index++)
        {
            if (index <= progress.LastCompletedStepIndex)
            {
                ApplyStepVisual(
                    Steps[index],
                    _localizationService.T("Tasks.Runtime.Step.Completed"),
                    CompletedStateBrush,
                    CompletedCardBrush,
                    isCurrent: false,
                    CompletedTitleBrush);
                continue;
            }

            if (index == progress.CurrentStepIndex)
            {
                ApplyStepVisual(
                    Steps[index],
                    ResolveRunningStepState(progress.RunState),
                    RunningStateBrush,
                    RunningCardBrush,
                    isCurrent: true,
                    RunningTitleBrush);
                continue;
            }

            if (snapshot.RunState == AutoTaskRunState.Completed)
            {
                ApplyStepVisual(
                    Steps[index],
                    _localizationService.T("Tasks.Runtime.Step.Completed"),
                    CompletedStateBrush,
                    CompletedCardBrush,
                    isCurrent: false,
                    CompletedTitleBrush);
                continue;
            }

            ApplyStepVisual(
                Steps[index],
                _localizationService.T("Tasks.Runtime.Step.Pending"),
                PendingStateBrush,
                PendingCardBrush,
                isCurrent: false,
                PendingTitleBrush);
        }

        FocusedStep = ResolveFocusedStep(progress.CurrentStepIndex >= 0
            ? progress.CurrentStepIndex
            : progress.LastCompletedStepIndex);
    }

    private void ClearNavigationTarget()
    {
        _targetSnapshot = null;
        _navigationTarget = null;
        UpdateObservationDisplay();
    }

    private void UpdateObservationDisplay()
    {
        // Progress and periodic observations arrive independently. Render the newer frame so
        // a late input notification cannot take the tree back to the previous page.
        var snapshot = _observedSnapshot;
        if (_targetSnapshot is { } source && (snapshot is null || source.CapturedAt > snapshot.CapturedAt))
        {
            snapshot = source;
        }

        var vision = snapshot?.Vision;
        var root = vision?.Status switch
        {
            "transitioning" => _localizationService.T("Tasks.Runtime.Transitioning"),
            "loading" => LocalizeVisionId("Page", "loading"),
            "recognized" when vision.PageId is { } page => LocalizeVisionId("Page", page),
            _ => LocalizeEnum("CaptureTest.GameUiState", snapshot?.State ?? GameUiStateId.Unknown)
        };
        if (vision is { Status: "recognized", PopupId: { } popup })
        {
            root += " › " + LocalizeVisionId("Page", popup);
        }

        SetProperty(ref _navigationRootText, root, nameof(NavigationRootText));
        var isBattle = snapshot?.State == GameUiStateId.InLevel &&
            (vision is null || vision is { Status: "recognized", PageId: "battle", PopupId: null });
        UpdateHud(isBattle ? snapshot : null);
        UpdateNavigationNodes(vision, snapshot?.State == GameUiStateId.MapSearch);
    }

    private void UpdateHud(GameUiSnapshot? battle)
    {
        var controls = battle?.Vision?.Controls;
        var stage = battle?.StageState;
        var lives = ReadNumber(controls?.FirstOrDefault(c => c.Id == "lives")?.Value);
        var roundValue = controls?.FirstOrDefault(c => c.Id == "round")?.Value;
        var roundText = FormatValue(stage?.Round);
        if (stage?.Round is not null && roundValue is { ValueKind: JsonValueKind.Object } round &&
            round.TryGetProperty("total", out var total) && ReadNumber(total) is { } roundLimit)
        {
            roundText += " / " + FormatValue(roundLimit);
        }

        var left = stage?.LeftUpgradePanel;
        var right = stage?.RightUpgradePanel;
        var panel = left?.IsVisible == true ? left : right?.IsVisible == true ? right : null;
        var side = left?.IsVisible == true ? "Left" : right?.IsVisible == true ? "Right" :
            left?.IsVisible == false && right?.IsVisible == false ? "Closed" : null;
        var paths = panel is null ? MissingValue :
            $"{FormatValue(panel.TopPathLevel)} / {FormatValue(panel.MiddlePathLevel)} / {FormatValue(panel.BottomPathLevel)}";
        var hero = controls?.FirstOrDefault(c => c.Id == "heroLevel");
        RuntimeHudField[] fields =
        [
            new(_localizationService.T("Tasks.Runtime.Status.UiState"), NavigationRootText),
            new(_localizationService.T("Tasks.Runtime.Lives"), FormatValue(lives)),
            new(_localizationService.T("Tasks.Runtime.Status.Gold"), FormatValue(stage?.Gold)),
            new(_localizationService.T("Tasks.Runtime.Status.Round"), roundText),
            new(_localizationService.T("Tasks.Runtime.Panel"), side is null ? MissingValue : _localizationService.T($"Tasks.Runtime.{side}")),
            hero is null ? new(_localizationService.T("Tasks.Runtime.Paths"), paths) :
                new(_localizationService.T("Tasks.Runtime.HeroLevel"), FormatValue(ReadNumber(hero.Value)))
        ];
        if (!_hudFields.SequenceEqual(fields))
        {
            SetProperty(ref _hudFields, fields, nameof(HudFields));
        }
    }

    private void UpdateNavigationNodes(VisionSnapshot? vision, bool searchingMaps)
    {
        IReadOnlyList<VisionControl> controls = vision is { Status: "recognized" } ? vision.Controls : [];
        var source = _targetSnapshot?.Vision;
        var target = _navigationTarget;
        VisionControl? matched = null;
        if (target is not null && source?.PageId == vision?.PageId && source?.PopupId == vision?.PopupId)
        {
            matched = controls.FirstOrDefault(c => c.Id == target.Id && c.InstanceId == target.InstanceId &&
                c.Bounds == target.Bounds && c.CanClick == target.CanClick);
        }

        const int visibleLimit = 4;
        var visible = controls.OrderByDescending(c => ReferenceEquals(c, matched))
            .ThenByDescending(c => searchingMaps && c.Id == "map")
            .Take(visibleLimit)
            .ToHashSet(ReferenceEqualityComparer.Instance);

        var nodes = controls.Where(visible.Contains)
            .Select(c => new RuntimeNavigationNode(ControlLabel(c), ReferenceEquals(c, matched))).ToArray();
        if (!_navigationNodes.SequenceEqual(nodes))
        {
            SetProperty(ref _navigationNodes, nodes, nameof(NavigationNodes));
        }
    }

    private string ControlLabel(VisionControl control)
    {
        if (control.Id == "map" && VisionGameElements.TryGetMap(control.InstanceId, out var map))
        {
            return GameElementCatalog.GetMapDisplayName(map);
        }

        if (control.Id == "heroCard" && Enum.TryParse<HeroType>(control.InstanceId, true, out var hero))
        {
            return GameElementCatalog.GetHeroDisplayName(hero);
        }

        var label = LocalizeVisionId("Control", control.Id);
        return control.InstanceId is null ? label : $"{label} · {control.InstanceId}";
    }

    private string LocalizeVisionId(string kind, string id)
    {
        var key = $"Tasks.Runtime.{kind}.{id}";
        var label = _localizationService.T(key);
        return label == key ? id : label;
    }

    private static long? ReadNumber(JsonElement? value) =>
        value is { ValueKind: JsonValueKind.Number } number && number.TryGetInt64(out var result) ? result : null;

    private static string FormatValue(long? value) => value?.ToString(CultureInfo.InvariantCulture) ?? MissingValue;

    private static void ApplyStepVisual(
        ScriptExecutionStepItem step,
        string stateText,
        Brush stateBrush,
        Brush cardBackgroundBrush,
        bool isCurrent,
        Brush titleBrush)
    {
        step.StateText = stateText;
        step.StateBrush = stateBrush;
        step.CardBorderBrush = stateBrush;
        step.CardBackgroundBrush = cardBackgroundBrush;
        step.IsCurrent = isCurrent;
        step.TitleBrush = titleBrush;
        step.TitleWeight = isCurrent ? FontWeights.SemiBold : FontWeights.Normal;
    }

    private string ResolveRunningStepState(ScriptExecutionRunState runState)
    {
        return runState switch
        {
            ScriptExecutionRunState.PauseRequested => _localizationService.T("Tasks.Runtime.Step.PauseRequested"),
            ScriptExecutionRunState.Paused => _localizationService.T("Tasks.Runtime.Step.Paused"),
            _ => _localizationService.T("Tasks.Runtime.Step.Running")
        };
    }

    private ScriptExecutionStepItem? ResolveFocusedStep(int stepIndex)
    {
        return stepIndex < 0 || stepIndex >= Steps.Count
            ? Steps.FirstOrDefault()
            : Steps[stepIndex];
    }

    private void UpdateActivityDisplay(AutoTaskProgressSnapshot snapshot)
    {
        CurrentPhaseText = LocalizeEnum("Tasks.Runtime.Phase", snapshot.Phase);
        CurrentActivityText = LocalizeEnum("Tasks.Runtime.Activity", snapshot.CurrentActivity);

        if (snapshot.ConsecutiveNavigationFailures > 0)
        {
            ActivityStatusText = string.Format(
                CultureInfo.CurrentCulture,
                _localizationService.T("Tasks.Runtime.ActivityStatus.NavigationRetry"),
                snapshot.ConsecutiveNavigationFailures);
            return;
        }

        ActivityStatusText = snapshot.RunState switch
        {
            AutoTaskRunState.Idle => _localizationService.T("Tasks.Runtime.ActivityStatus.Idle"),
            AutoTaskRunState.Running when snapshot.CurrentActivity == AutoTaskActivityKind.Waiting =>
                _localizationService.T("Tasks.Runtime.ActivityStatus.Waiting"),
            AutoTaskRunState.Running => _localizationService.T("Tasks.Runtime.ActivityStatus.Running"),
            AutoTaskRunState.PauseRequested => _localizationService.T("Tasks.Runtime.ActivityStatus.PauseRequested"),
            AutoTaskRunState.Paused => _localizationService.T("Tasks.Runtime.ActivityStatus.Paused"),
            AutoTaskRunState.Completed => _localizationService.T("Tasks.Runtime.ActivityStatus.Completed"),
            AutoTaskRunState.Cancelled => _localizationService.T("Tasks.Runtime.ActivityStatus.Cancelled"),
            AutoTaskRunState.Failed => _localizationService.T("Tasks.Runtime.ActivityStatus.Failed"),
            _ => _localizationService.T("Tasks.Runtime.Unknown")
        };
    }

    private string LocalizeEnum<T>(string keyPrefix, T value) where T : struct, Enum
    {
        var key = $"{keyPrefix}.{value}";
        var localized = _localizationService.T(key);
        return string.Equals(localized, key, StringComparison.Ordinal)
            ? value.ToString()
            : localized;
    }

    private static Brush CreateBrush(string hex)
    {
        var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        brush.Freeze();
        return brush;
    }
}
