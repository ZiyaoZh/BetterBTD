using BetterBTD.Models.AutoTasks;
using BetterBTD.Core.GameControl;
using BetterBTD.Services.Tasks.Input;
using BetterBTD.Services.ChildSession;

namespace BetterBTD.Core.AutoTasks;

public sealed class AutoTaskCoordinator
{
    private static readonly Lazy<AutoTaskCoordinator> InstanceHolder = new(() => new AutoTaskCoordinator());

    private readonly object _syncRoot = new();
    private readonly AutoTaskRunner _runner;
    private readonly GameControlLeaseCoordinator _gameControlLeaseCoordinator;
    private readonly GameInputArbiter _gameInputArbiter;
    private readonly Action _releaseAllKeys;

    private bool _isRunning;
    private AutoTaskExecutionSession? _currentSession;
    private CancellationTokenSource? _currentCancellationSource;

    private AutoTaskCoordinator()
        : this(
            new AutoTaskRunner(),
            GameControlLeaseCoordinator.Instance,
            ScriptInputSimulationService.Instance.ReleaseAllKeys,
            new GameInputArbiter())
    {
    }

    internal AutoTaskCoordinator(
        AutoTaskRunner runner,
        GameControlLeaseCoordinator? gameControlLeaseCoordinator = null,
        Action? releaseAllKeys = null,
        GameInputArbiter? gameInputArbiter = null)
    {
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        _gameControlLeaseCoordinator = gameControlLeaseCoordinator ?? GameControlLeaseCoordinator.Instance;
        _releaseAllKeys = releaseAllKeys ?? ScriptInputSimulationService.Instance.ReleaseAllKeys;
        _gameInputArbiter = gameInputArbiter ?? new GameInputArbiter();
    }

    public static AutoTaskCoordinator Instance => InstanceHolder.Value;

    public event EventHandler<AutoTaskProgressSnapshot>? ProgressChanged;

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

    public AutoTaskProgressSnapshot? CurrentProgress
    {
        get
        {
            lock (_syncRoot)
            {
                return _currentSession?.GetSnapshot();
            }
        }
    }

    public bool RequestPause()
    {
        return _runner.RequestPause();
    }

    public bool Resume()
    {
        return _runner.Resume();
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

    public Task<AutoTaskExecutionResult> ExecuteAsync(
        AutoTaskRequest request,
        AutoTaskExecutionOptions? options = null,
        CancellationToken cancellationToken = default)
        => ExecuteCoreAsync(request, options, false, cancellationToken);

    internal Task<AutoTaskExecutionResult> ExecuteRobotTaskAsync(
        AutoTaskRequest request,
        AutoTaskExecutionOptions options,
        CancellationToken cancellationToken)
        => ExecuteCoreAsync(request, options, true, cancellationToken);

    private async Task<AutoTaskExecutionResult> ExecuteCoreAsync(
        AutoTaskRequest request,
        AutoTaskExecutionOptions? options,
        bool joinRobotTask,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        ChildSessionRuntimeState.EnsurePrimaryCanControl();

        var leaseOwnerId = $"auto-task-{Guid.NewGuid():N}";
        if (!_gameInputArbiter.TryAcquire(
                leaseOwnerId,
                GameInputPriority.Navigation,
                out var inputLease))
        {
            throw new InvalidOperationException("Another auto task already owns game input.");
        }

        using var ownedInputLease = inputLease;
        using var inputContext = GameInputArbiterContext.Push(
            new InputArbiterContextState(_gameInputArbiter, inputLease));

        var acquired = joinRobotTask
            ? _gameControlLeaseCoordinator.TryJoinRobotTask(out var gameControlLease)
            : _gameControlLeaseCoordinator.TryAcquire(GameControlOwnerKind.AutoTask, leaseOwnerId, out gameControlLease);
        if (!acquired)
        {
            throw new InvalidOperationException(
                "Another BetterBTD game-control operation is already running or input control is unavailable.");
        }

        using var ownedGameControlLease = gameControlLease;
        using var gameControlContext = GameControlLeaseContext.Push(gameControlLease.OwnerId);

        CancellationTokenSource linkedCancellationSource;
        lock (_syncRoot)
        {
            if (_isRunning)
            {
                throw new InvalidOperationException("Another auto task is already running.");
            }

            linkedCancellationSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _currentCancellationSource = linkedCancellationSource;
            _isRunning = true;
        }

        try
        {
            var executionTask = _runner.ExecuteAsync(request, options, linkedCancellationSource.Token);
            var session = _runner.CurrentSession;
            AttachCurrentSession(session);

            var result = await executionTask.ConfigureAwait(false);
            return result;
        }
        finally
        {
            DetachCurrentSession();

            lock (_syncRoot)
            {
                _currentCancellationSource?.Dispose();
                _currentCancellationSource = null;
                _currentSession = null;
                _isRunning = false;
            }

            try
            {
                _releaseAllKeys();
                gameControlLease.ConfirmInputReleased();
            }
            catch
            {
                gameControlLease.MarkPoisoned();
                throw;
            }
        }
    }

    private void AttachCurrentSession(AutoTaskExecutionSession? session)
    {
        if (session is null)
        {
            return;
        }

        lock (_syncRoot)
        {
            _currentSession = session;
            _currentSession.ProgressChanged += OnCurrentSessionProgressChanged;
        }

        ProgressChanged?.Invoke(this, session.GetSnapshot());
    }

    private void DetachCurrentSession()
    {
        AutoTaskExecutionSession? session;
        lock (_syncRoot)
        {
            session = _currentSession;
            _currentSession = null;
        }

        if (session is not null)
        {
            session.ProgressChanged -= OnCurrentSessionProgressChanged;
        }
    }

    private void OnCurrentSessionProgressChanged(object? sender, AutoTaskProgressSnapshot snapshot)
    {
        ProgressChanged?.Invoke(this, snapshot);
    }
}
