using System.IO;
using BetterBTD.Core.AutoTasks;
using BetterBTD.Core.AutoTasks.Runtime;
using BetterBTD.Core.Config;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.MyScripts;
using BetterBTD.Core.ScriptExecution;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Services.Tasks.CaptureAnalysis;
using BetterBTD.Services.Tasks.Input;
using WpfPoint = System.Windows.Point;

namespace BetterBTD.Services.Tasks.AutoTasks;

public sealed class ManagedAutoTaskScriptResolver : IAutoTaskScriptResolver
{
    private static readonly Lazy<ManagedAutoTaskScriptResolver> InstanceHolder =
        new(() => new ManagedAutoTaskScriptResolver());

    private readonly ManagedScriptLibraryService _managedScriptLibraryService;

    private ManagedAutoTaskScriptResolver()
        : this(ManagedScriptLibraryService.Instance)
    {
    }

    internal ManagedAutoTaskScriptResolver(ManagedScriptLibraryService managedScriptLibraryService)
    {
        _managedScriptLibraryService = managedScriptLibraryService ?? throw new ArgumentNullException(nameof(managedScriptLibraryService));
    }

    public static ManagedAutoTaskScriptResolver Instance => InstanceHolder.Value;

    public Task<AutoTaskScriptResolution> ResolveAsync(
        AutoTaskScriptQuery query,
        AutoTaskRuntimeState state,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(state);

        cancellationToken.ThrowIfCancellationRequested();

        if (!string.IsNullOrWhiteSpace(query.PreferredFilePath) && File.Exists(query.PreferredFilePath))
        {
            return Task.FromResult(new AutoTaskScriptResolution
            {
                IsResolved = true,
                Query = query,
                FilePath = query.PreferredFilePath,
                Message = "Resolved by preferred script path."
            });
        }

        var resolvedSlotId = ResolveSlotId(query);
        string? managedFilePath;
        if (resolvedSlotId.Length > 0 &&
            (state.Request.BoundScriptPaths is { } bindings
                ? bindings.TryGetValue(resolvedSlotId, out managedFilePath)
                : _managedScriptLibraryService.TryResolveSlotBinding(resolvedSlotId, out _, out managedFilePath)))
        {
            return Task.FromResult(new AutoTaskScriptResolution
            {
                IsResolved = true,
                Query = query,
                FilePath = managedFilePath,
                Message = $"Resolved by managed script slot '{resolvedSlotId}'."
            });
        }

        return Task.FromResult(new AutoTaskScriptResolution
        {
            IsResolved = false,
            Query = query,
            Message = BuildUnresolvedMessage(query, resolvedSlotId)
        });
    }

    private static string ResolveSlotId(AutoTaskScriptQuery query)
    {
        if (!string.IsNullOrWhiteSpace(query.SlotId))
        {
            return query.SlotId.Trim();
        }

        return query.Kind switch
        {
            AutoTaskKind.Custom => ManagedScriptSlotIdFactory.CreateCustomDefaultSlotId(),
            AutoTaskKind.Collection when query.StageTarget is not null &&
                                         ManagedScriptCollectionModeCatalog.TryNormalizeKey(query.VariantKey, out var variantKey) =>
                ManagedScriptSlotIdFactory.CreateCollectionSlotId(variantKey, query.StageTarget.Map),
            AutoTaskKind.GoldBalloon when query.StageTarget is not null =>
                ManagedScriptSlotIdFactory.CreateGoldBalloonSlotId(query.StageTarget.Map),
            AutoTaskKind.BlackBorder when query.StageTarget is not null => ManagedScriptSlotIdFactory.CreateBlackBorderSlotId(
                query.StageTarget.Map,
                query.StageTarget.Difficulty,
                query.StageTarget.Mode),
            AutoTaskKind.Race => ManagedScriptSlotIdFactory.CreateRaceCurrentSlotId(),
            _ => string.Empty
        };
    }

    private static string BuildUnresolvedMessage(AutoTaskScriptQuery query, string slotId)
    {
        if (!string.IsNullOrWhiteSpace(query.PreferredFilePath))
        {
            return $"Preferred script path '{query.PreferredFilePath}' does not exist, and no managed binding was found.";
        }

        if (slotId.Length > 0)
        {
            return $"Managed script slot '{slotId}' is not configured.";
        }

        if (query.Kind == AutoTaskKind.Collection)
        {
            return "Collection task variant key is not configured.";
        }

        if (query.Kind == AutoTaskKind.GoldBalloon)
        {
            return "Gold balloon task could not determine the beginner-map script slot.";
        }

        return "Auto-task script resolution could not determine a managed script slot yet.";
    }
}

public sealed class ScriptTaskFlowAutoTaskScriptExecutorAdapter : IAutoTaskScriptExecutor
{
    private static readonly Lazy<ScriptTaskFlowAutoTaskScriptExecutorAdapter> InstanceHolder =
        new(() => new ScriptTaskFlowAutoTaskScriptExecutorAdapter());

    private readonly ScriptTaskFlowExecutor _scriptTaskFlowExecutor;

    private ScriptTaskFlowAutoTaskScriptExecutorAdapter()
        : this(ScriptTaskFlowExecutor.Instance)
    {
    }

    internal ScriptTaskFlowAutoTaskScriptExecutorAdapter(ScriptTaskFlowExecutor scriptTaskFlowExecutor)
    {
        _scriptTaskFlowExecutor = scriptTaskFlowExecutor ?? throw new ArgumentNullException(nameof(scriptTaskFlowExecutor));
    }

    public static ScriptTaskFlowAutoTaskScriptExecutorAdapter Instance => InstanceHolder.Value;

    public event EventHandler<ScriptExecutionProgressSnapshot>? ProgressChanged
    {
        add => _scriptTaskFlowExecutor.ProgressChanged += value;
        remove => _scriptTaskFlowExecutor.ProgressChanged -= value;
    }

    public bool IsRunning => _scriptTaskFlowExecutor.IsRunning;

    public bool RequestPause()
    {
        return _scriptTaskFlowExecutor.RequestPause();
    }

    public bool Resume()
    {
        return _scriptTaskFlowExecutor.Resume();
    }

    public Task<ScriptExecutionResult> ExecuteAsync(
        string filePath,
        ScriptExecutionOptions options,
        CancellationToken cancellationToken = default)
    {
        return _scriptTaskFlowExecutor.ExecuteAsync(filePath, options, cancellationToken);
    }
}

public sealed class GameStageAutoTaskPauseSettingsRuntime : IAutoTaskPauseSettingsRuntime
{
    private readonly GameStageStateService _gameStageStateService;
    private readonly ScriptInputSimulationService _inputSimulationService;

    private GameStageAutoTaskPauseSettingsRuntime()
        : this(GameStageStateService.Instance, ScriptInputSimulationService.Instance)
    {
    }

    internal GameStageAutoTaskPauseSettingsRuntime(
        GameStageStateService gameStageStateService,
        ScriptInputSimulationService inputSimulationService)
    {
        _gameStageStateService = gameStageStateService ?? throw new ArgumentNullException(nameof(gameStageStateService));
        _inputSimulationService = inputSimulationService ?? throw new ArgumentNullException(nameof(inputSimulationService));
    }

    public static GameStageAutoTaskPauseSettingsRuntime Instance { get; } = new();

    public Task<AutoTaskPauseSettingsSnapshot?> ReadPauseSettingsAsync(CancellationToken cancellationToken = default)
    {
        return _gameStageStateService.GetPauseSettingsAsync(cancellationToken);
    }

    public Task<bool?> GetIsInLevelAsync(CancellationToken cancellationToken = default)
    {
        return _gameStageStateService.GetIsInLevelAsync(cancellationToken);
    }

    public void PressEscape()
    {
        _inputSimulationService.PrepareTargetWindowForInput();
        _inputSimulationService.PressKey(KeyId.Escape);
    }

    public void ClickScriptCoordinate(WpfPoint coordinate)
    {
        _inputSimulationService.PrepareTargetWindowForInput();
        _inputSimulationService.ClickMouseAtScriptCoordinate(coordinate);
    }
}

public static class AutoTaskRuntimeServiceFactory
{
    public static AutoTaskRuntimeServices CreateDefault()
    {
        return new AutoTaskRuntimeServices
        {
            GameUiState = GameUiStateService.Instance,
            NavigationObservation = NavigationObservationService.Instance,
            UiActionExecutor = GameUiActionExecutor.Instance,
            FailureArtifactWriter = AutoTaskFailureArtifactService.Instance,
            ScriptResolver = ManagedAutoTaskScriptResolver.Instance,
            ScriptExecutor = ScriptTaskFlowAutoTaskScriptExecutorAdapter.Instance,
            ScriptWorker = ScriptTaskFlowWorker.Instance,
            PreScriptSettingsChecker = new AutoTaskPreScriptSettingsChecker(GameStageAutoTaskPauseSettingsRuntime.Instance)
        };
    }
}
