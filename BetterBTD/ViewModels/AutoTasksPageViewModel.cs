using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using BetterBTD.Core.AutoTasks;
using BetterBTD.Core.RobotControl;
using BetterBTD.Helpers;
using BetterBTD.Models;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.GameElements;
using BetterBTD.Models.MyScripts;
using BetterBTD.Services;
using BetterBTD.Services.Shared;
using BetterBTD.Services.Tasks.AutoTasks;
using BetterBTD.Services.Tasks.RobotControl;
using BetterBTD.Views.Windows;
using Microsoft.Win32;

namespace BetterBTD.ViewModels;

public sealed class AutoTasksPageViewModel : ObservableObject
{
    private const string AllMapsOptionCode = "__all__";

    private static readonly StageEntryTarget CollectionPlaceholderStageTarget = new()
    {
        Map = GameMapType.DarkCastle,
        Difficulty = StageDifficulty.Hard,
        Mode = StageMode.CHIMPS
    };

    private static readonly StageEntryTarget EasyStandardPlaceholderStageTarget = new()
    {
        Map = GameMapType.MonkeyMeadow,
        Difficulty = StageDifficulty.Easy,
        Mode = StageMode.Standard
    };

    private static readonly StageEntryTarget LoopStagePlaceholderStageTarget = new()
    {
        Map = GameMapType.MonkeyMeadow,
        Difficulty = StageDifficulty.Easy,
        Mode = StageMode.Standard
    };

    private static readonly StageEntryTarget RacePlaceholderStageTarget = new()
    {
        Map = GameMapType.MonkeyMeadow,
        Difficulty = StageDifficulty.Easy,
        Mode = StageMode.Standard
    };

    private static readonly StageEntryTarget OdysseyPlaceholderStageTarget = new()
    {
        Map = GameMapType.MonkeyMeadow,
        Difficulty = StageDifficulty.Easy,
        Mode = StageMode.Standard
    };

    private readonly LocalizationService _localizationService;
    private readonly AppDialogService _appDialogService;
    private readonly ImportProgressDialogService _importProgressDialogService;
    private readonly ConfigurationService _configurationService;
    private readonly GameCaptureService _gameCaptureService;
    private readonly MaskWindowService _maskWindowService;
    private readonly AutoTaskCoordinator _autoTaskCoordinator;
    private readonly AutoTaskDependencyPreflightService _autoTaskDependencyPreflightService;
    private readonly RobotTaskRuntime _robotTaskRuntime;
    private readonly ManagedScriptLibraryService _managedScriptLibraryService;
    private readonly CollectionScriptSubscriptionService _collectionScriptSubscriptionService;
    private readonly GoldBalloonScriptSubscriptionService _goldBalloonScriptSubscriptionService;
    private readonly BlackBorderScriptSubscriptionService _blackBorderScriptSubscriptionService;
    private readonly Dictionary<string, TaskRuntimeWindow> _runtimeWindowsByTaskKey = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, TaskRuntimeWindowViewModel> _runtimeViewModelsByTaskKey = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, TextFileEditorWindow> _textEditorWindowsByKey = new(StringComparer.OrdinalIgnoreCase);
    private CollectionScriptBindingWindow? _collectionScriptBindingWindow;
    private FeaturedInstaPriorityWindow? _featuredInstaPriorityWindow;
    private readonly Dictionary<AutoTaskKind, GoldBalloonScriptBindingWindow> _mapScriptBindingWindows = [];
    private BlackBorderScriptBindingWindow? _blackBorderScriptBindingWindow;
    private bool _isImportingAssets;

    private string _runningTaskKey = string.Empty;

    public AutoTasksPageViewModel()
        : this(
            LocalizationService.Instance,
            AppDialogService.Instance,
            ConfigurationService.Instance,
            GameCaptureService.Instance,
            MaskWindowService.Instance,
            AutoTaskCoordinator.Instance,
            AutoTaskDependencyPreflightService.Instance,
            RobotTaskRuntime.Instance,
            ManagedScriptLibraryService.Instance,
            CollectionScriptSubscriptionService.Instance,
            GoldBalloonScriptSubscriptionService.Instance,
            BlackBorderScriptSubscriptionService.Instance)
    {
    }

    internal AutoTasksPageViewModel(
        LocalizationService localizationService,
        AppDialogService appDialogService,
        ConfigurationService configurationService,
        GameCaptureService gameCaptureService,
        MaskWindowService maskWindowService,
        AutoTaskCoordinator autoTaskCoordinator,
        AutoTaskDependencyPreflightService autoTaskDependencyPreflightService,
        RobotTaskRuntime robotTaskRuntime,
        ManagedScriptLibraryService managedScriptLibraryService,
        CollectionScriptSubscriptionService collectionScriptSubscriptionService,
        GoldBalloonScriptSubscriptionService goldBalloonScriptSubscriptionService,
        BlackBorderScriptSubscriptionService blackBorderScriptSubscriptionService)
    {
        _localizationService = localizationService ?? throw new ArgumentNullException(nameof(localizationService));
        _appDialogService = appDialogService ?? throw new ArgumentNullException(nameof(appDialogService));
        _importProgressDialogService = ImportProgressDialogService.Instance;
        _configurationService = configurationService ?? throw new ArgumentNullException(nameof(configurationService));
        _gameCaptureService = gameCaptureService ?? throw new ArgumentNullException(nameof(gameCaptureService));
        _maskWindowService = maskWindowService ?? throw new ArgumentNullException(nameof(maskWindowService));
        _autoTaskCoordinator = autoTaskCoordinator ?? throw new ArgumentNullException(nameof(autoTaskCoordinator));
        _autoTaskDependencyPreflightService = autoTaskDependencyPreflightService ?? throw new ArgumentNullException(nameof(autoTaskDependencyPreflightService));
        _robotTaskRuntime = robotTaskRuntime ?? throw new ArgumentNullException(nameof(robotTaskRuntime));
        _managedScriptLibraryService = managedScriptLibraryService ?? throw new ArgumentNullException(nameof(managedScriptLibraryService));
        _collectionScriptSubscriptionService = collectionScriptSubscriptionService ?? throw new ArgumentNullException(nameof(collectionScriptSubscriptionService));
        _goldBalloonScriptSubscriptionService = goldBalloonScriptSubscriptionService ?? throw new ArgumentNullException(nameof(goldBalloonScriptSubscriptionService));
        _blackBorderScriptSubscriptionService = blackBorderScriptSubscriptionService ?? throw new ArgumentNullException(nameof(blackBorderScriptSubscriptionService));

        Tasks =
        [
            CreateCollectionTask(),
            CreateGoldBalloonTask(),
            new AutoTaskConfig
            {
                Key = AutoTaskKind.MonkeyXp.ToKey(),
                ShowStageTargetConfiguration = false,
                ShowScriptConfiguration = true
            },
            CreateBlackBorderTask(),
            CreateLoopStageTask(),
            CreateRaceTask(),
            CreateOdysseyTask(),
            CreateRobotControlTask()
        ];

        foreach (var task in Tasks)
        {
            task.PropertyChanged += OnTaskPropertyChanged;
        }

        ToggleTaskCommand = new RelayCommand<AutoTaskConfig?>(ToggleTask, CanToggleTask);
        OpenTutorialCommand = new RelayCommand<AutoTaskConfig?>(OpenTutorial);
        OpenTaskScriptConfigCommand = new RelayCommand<AutoTaskConfig?>(OpenTaskScriptConfig);
        OpenFeaturedInstaConfigCommand = new RelayCommand<AutoTaskConfig?>(OpenFeaturedInstaConfig);
        ExportSubscriptionCommand = new RelayCommand<AutoTaskConfig?>(ExportSubscription);
        ImportSubscriptionPackageCommand = new AsyncRelayCommand(ImportSubscriptionPackageAsync, CanImportAssets);
        ImportSingleScriptCommand = new AsyncRelayCommand(ImportSingleScriptAsync, CanImportAssets);
        SetRobotControlLocalListenUrlCommand = new RelayCommand<AutoTaskConfig?>(SetRobotControlLocalListenUrl);
        SetRobotControlLanListenUrlCommand = new RelayCommand<AutoTaskConfig?>(SetRobotControlLanListenUrl);

        _localizationService.LanguageChanged += (_, _) => RefreshLocalizedContent();
        RefreshLocalizedContent();
        foreach (var card in Tasks.Where(t => RobotAutoTaskAction.GetTasks().Contains(t.Key)))
        {
            if (_configurationService.Current.RobotTaskDefaults?.TryGetValue(card.Key, out var options) == true)
            {
                try
                {
                    ApplyCard(card, RobotTaskConfiguration.Merge(card, options, saving: true));
                }
                catch (JsonException ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Ignoring invalid defaults for {card.Key}: {ex.Message}");
                }
            }
        }
    }

    public ObservableCollection<AutoTaskConfig> Tasks { get; }

    public IRelayCommand<AutoTaskConfig?> ToggleTaskCommand { get; }

    public IRelayCommand<AutoTaskConfig?> OpenTutorialCommand { get; }

    public IRelayCommand<AutoTaskConfig?> OpenTaskScriptConfigCommand { get; }

    public IRelayCommand<AutoTaskConfig?> OpenFeaturedInstaConfigCommand { get; }

    public IRelayCommand<AutoTaskConfig?> ExportSubscriptionCommand { get; }

    public IAsyncRelayCommand ImportSubscriptionPackageCommand { get; }

    public IAsyncRelayCommand ImportSingleScriptCommand { get; }

    public IRelayCommand<AutoTaskConfig?> SetRobotControlLocalListenUrlCommand { get; }

    public IRelayCommand<AutoTaskConfig?> SetRobotControlLanListenUrlCommand { get; }

    public string PageTitle => _localizationService.T("Tasks.PageTitle");

    public string PageDescription => _localizationService.T("Tasks.PageDescription");

    public string ImportButtonText => _localizationService.T("Tasks.Import");

    public string ImportSubscriptionPackageText => _localizationService.T("Tasks.Import.SubscriptionPackage");

    public string ImportSingleScriptText => _localizationService.T("Tasks.Import.SingleScript");

    public string ImportProgressTitle => _localizationService.T("Tasks.Dialog.ImportProgress.Title");

    public string ImportSubscriptionProgressInitialMessage => _localizationService.T("Tasks.Dialog.ImportProgress.SubscriptionMessage.Initial");

    public string TutorialLinkText => _localizationService.T("Tasks.Tutorial");

    public string OperationIntervalLabel => _localizationService.T("Tasks.OperationInterval");

    public string OperationIntervalDescription => _localizationService.T("Tasks.OperationIntervalDesc");

    public string CollectionOptionLabel => _localizationService.T("Tasks.CollectionOptionLabel");

    public string CollectionOptionDescription => _localizationService.T("Tasks.CollectionOptionDescription");

    public string FeaturedInstaLabel => _localizationService.T("Tasks.FeaturedInsta.Label");

    public string FeaturedInstaButtonText => _localizationService.T("Tasks.FeaturedInsta.Button");

    public string BlackBorderCategoryLabel => _localizationService.T("Tasks.BlackBorderCategoryLabel");

    public string BlackBorderCategoryDescription => _localizationService.T("Tasks.BlackBorderCategoryDescription");

    public string MapLabel => _localizationService.T("Tasks.MapLabel");

    public string MapDescription => _localizationService.T("Tasks.MapDescription");

    public string ScriptConfigLabel => _localizationService.T("Tasks.ScriptConfigLabel");

    public string ScriptConfigDescription => _localizationService.T("Tasks.ScriptConfigDescription");

    public string ScriptConfigButtonText => _localizationService.T("Tasks.ScriptConfigButton");

    public string ScriptIdLabel => _localizationService.T("Tasks.ScriptIdLabel");

    public string ScriptIdDescription => _localizationService.T("Tasks.ScriptIdDescription");

    public string RaceTargetWinsLabel => _localizationService.T("Tasks.RaceTargetWinsLabel");

    public string RaceTargetWinsDescription => _localizationService.T("Tasks.RaceTargetWinsDescription");

    public string LoopStageModeLabel => _localizationService.T("Tasks.LoopStageModeLabel");

    public string LoopStageModeDescription => _localizationService.T("Tasks.LoopStageModeDescription");

    public string ExitAfterRoundLabel => _localizationService.T("Tasks.ExitAfterRoundLabel");

    public string ExitAfterRoundDescription => _localizationService.T("Tasks.ExitAfterRoundDescription");

    public string OdysseyScriptIdsLabel => _localizationService.T("Tasks.OdysseyScriptIdsLabel");

    public string OdysseyScriptIdsDescription => _localizationService.T("Tasks.OdysseyScriptIdsDescription");

    public string RobotControlListenUrlLabel => _localizationService.T("Tasks.RobotControl.ListenUrlLabel");

    public string RobotControlListenUrlDescription => _localizationService.T("Tasks.RobotControl.ListenUrlDescription");

    public string RobotControlLocalListenButtonText => _localizationService.T("Tasks.RobotControl.ListenLocalButton");

    public string RobotControlLanListenButtonText => _localizationService.T("Tasks.RobotControl.ListenLanButton");

    public string RobotControlAccessTokenLabel => _localizationService.T("Tasks.RobotControl.AccessTokenLabel");

    public string RobotControlAccessTokenDescription => _localizationService.T("Tasks.RobotControl.AccessTokenDescription");

    public string CollectionSubscriptionLabel => _localizationService.T("Tasks.CollectionSubscriptionLabel");

    public string CollectionSubscriptionDescription => _localizationService.T("Tasks.CollectionSubscriptionDescription");

    public string GoldBalloonSubscriptionLabel => _localizationService.T("Tasks.GoldBalloonSubscriptionLabel");

    public string GoldBalloonSubscriptionDescription => _localizationService.T("Tasks.GoldBalloonSubscriptionDescription");

    public string BlackBorderSubscriptionLabel => _localizationService.T("Tasks.BlackBorderSubscriptionLabel");

    public string BlackBorderSubscriptionDescription => _localizationService.T("Tasks.BlackBorderSubscriptionDescription");

    public string SubscriptionExportButtonText => _localizationService.T("Tasks.Subscription.Export");

    public string SubscriptionExportTypeLabel => _localizationService.T("Tasks.BlackBorderSubscription.ExportTypeLabel");

    public string SubscriptionExportMapLabel => _localizationService.T("Tasks.BlackBorderSubscription.ExportMapLabel");

    private AutoTaskConfig CreateCollectionTask()
    {
        return new AutoTaskConfig
        {
            Key = AutoTaskKind.Collection.ToKey(),
            ShowStageTargetConfiguration = false,
            ShowCollectionVariantConfiguration = true,
            ShowCollectionFeaturedInstaConfiguration = true,
            ShowScriptConfiguration = true,
            ShowCollectionSubscriptionActions = true
        };
    }

    private AutoTaskConfig CreateGoldBalloonTask()
    {
        return new AutoTaskConfig
        {
            Key = AutoTaskKind.GoldBalloon.ToKey(),
            ShowStageTargetConfiguration = false,
            ShowScriptConfiguration = true,
            ShowCollectionSubscriptionActions = true
        };
    }

    private AutoTaskConfig CreateBlackBorderTask()
    {
        return new AutoTaskConfig
        {
            Key = AutoTaskKind.BlackBorder.ToKey(),
            ShowStageTargetConfiguration = true,
            ShowBlackBorderVariantConfiguration = true,
            ShowScriptConfiguration = true,
            ShowBlackBorderSubscriptionActions = true
        };
    }

    private AutoTaskConfig CreateLoopStageTask()
    {
        return new AutoTaskConfig
        {
            Key = AutoTaskKind.LoopStage.ToKey(),
            ShowStageTargetConfiguration = false,
            ShowScriptIdConfiguration = true,
            ShowLoopStageModeConfiguration = true
        };
    }

    private AutoTaskConfig CreateRaceTask()
    {
        return new AutoTaskConfig
        {
            Key = AutoTaskKind.Race.ToKey(),
            ShowStageTargetConfiguration = false,
            ShowRaceConfiguration = true,
            ShowScriptIdConfiguration = true
        };
    }

    private AutoTaskConfig CreateOdysseyTask()
    {
        return new AutoTaskConfig
        {
            Key = AutoTaskKind.Odyssey.ToKey(),
            ShowStageTargetConfiguration = false,
            ShowOdysseyScriptIdConfiguration = true
        };
    }

    private AutoTaskConfig CreateRobotControlTask()
    {
        return new AutoTaskConfig
        {
            Key = RobotTaskConstants.TaskKey,
            ShowStageTargetConfiguration = false,
            ShowRobotControlConfiguration = true,
            RobotControlListenUrl = RobotTaskConstants.DefaultListenUrl,
            RobotControlAccessToken = RobotTaskConstants.GenerateDefaultAccessToken()
        };
    }

    private static void SetRobotControlLocalListenUrl(AutoTaskConfig? task)
    {
        if (task is null)
        {
            return;
        }

        task.RobotControlListenUrl = RobotTaskConstants.BuildListenUrl("127.0.0.1", task.RobotControlListenUrl);
    }

    private void SetRobotControlLanListenUrl(AutoTaskConfig? task)
    {
        if (task is null)
        {
            return;
        }

        if (!RobotTaskConstants.TryGetLocalLanIPv4Address(out var lanIpAddress))
        {
            ShowDialogByKey("Tasks.Dialog.RobotLanIpNotFound.Title", "Tasks.Dialog.RobotLanIpNotFound.Message");
            return;
        }

        task.RobotControlListenUrl = RobotTaskConstants.BuildListenUrl(lanIpAddress, task.RobotControlListenUrl);
    }

    private void ToggleTask(AutoTaskConfig? task)
    {
        if (task is null)
        {
            return;
        }

        if (IsRobotControlTask(task))
        {
            ToggleRobotTask(task);
            return;
        }

        if (task.IsRunning)
        {
            _ = _autoTaskCoordinator.RequestStop();
            return;
        }

        if (IsAnyTaskRunning())
        {
            ShowDialogByKey("Tasks.Dialog.TaskRunning.Title", "Tasks.Dialog.TaskRunning.Message");
            return;
        }

        if (IsRuntimeWindowOpenForDifferentTask(task))
        {
            ShowDialogByKey("Tasks.Dialog.TaskRunning.Title", "Tasks.Dialog.TaskRunning.Message");
            return;
        }

        OpenTaskRuntimeWindow(task);
    }

    private void ToggleRobotTask(AutoTaskConfig task)
    {
        if (task.IsRunning)
        {
            _ = StopRobotTaskAsync();
            return;
        }

        if (IsAnyTaskRunning())
        {
            ShowDialogByKey("Tasks.Dialog.TaskRunning.Title", "Tasks.Dialog.TaskRunning.Message");
            return;
        }

        if (IsAnyTaskRuntimeWindowOpen())
        {
            ShowDialogByKey("Tasks.Dialog.TaskRunning.Title", "Tasks.Dialog.TaskRunning.Message");
            return;
        }

        _ = StartRobotTaskAsync(task);
    }

    private static bool IsTaskUnavailable(string key) =>
        key == AutoTaskKind.Odyssey.ToKey();

    private bool CanToggleTask(AutoTaskConfig? task)
    {
        if (task is null || IsTaskUnavailable(task.Key))
        {
            return false;
        }

        if (task.IsRunning)
        {
            return true;
        }

        if (IsAnyTaskRunning())
        {
            return false;
        }

        if (IsRobotControlTask(task))
        {
            return !IsAnyTaskRuntimeWindowOpen();
        }

        return !IsRuntimeWindowOpenForDifferentTask(task);
    }

    private async Task StartRobotTaskAsync(AutoTaskConfig task)
    {
        try
        {
            var options = new RobotTaskRuntimeOptions
            {
                Configuration = new RobotTaskConfiguration(_managedScriptLibraryService, ReadCardAsync,
                    SaveCardAsync, BuildRequest, CheckRobotKeysAsync),
                ListenUrl = string.IsNullOrWhiteSpace(task.RobotControlListenUrl)
                    ? RobotTaskConstants.DefaultListenUrl
                    : task.RobotControlListenUrl.Trim(),
                AccessToken = task.RobotControlAccessToken?.Trim() ?? string.Empty,
                UiAutomationPollIntervalMs = Math.Max(100, task.OperationIntervalMs)
            };

            EnsureCaptureServiceRunning();
            await _robotTaskRuntime.StartAsync(options).ConfigureAwait(false);
            RunOnUiThread(() => SetRunningTask(task.Key));
        }
        catch (Exception ex)
        {
            ShowExceptionDialog("Tasks.Dialog.StartFailed.Title", ex, "Error.AutoTask.StartFailed.Message", "Error.AutoTask.StartFailed.Guidance", task);
            RunOnUiThread(ClearRunningTask);
        }
    }

    private static void ApplyCard(AutoTaskConfig card, AutoTaskConfig settings)
    {
        card.OperationIntervalMs = settings.OperationIntervalMs;
        card.ScriptId = settings.ScriptId;
        card.ExitAfterRound = settings.ExitAfterRound;
        card.RaceTargetWins = settings.RaceTargetWins;
        card.SelectedLoopStageModeOption = SelectOption(card.LoopStageModeOptions, settings.SelectedLoopStageModeOption?.Code);
        card.SelectedVariantOption = SelectOption(card.VariantOptions, settings.SelectedVariantOption?.Code);
        card.SelectedMapOption = SelectOption(card.MapOptions, settings.SelectedMapOption?.Code);
    }

    private async Task<AutoTaskConfig> ReadCardAsync(string key, CancellationToken token) =>
        await Application.Current.Dispatcher.InvokeAsync(() =>
            RobotTaskConfiguration.Merge(Tasks.Single(t => t.Key == key), JsonSerializer.SerializeToElement(new { })),
            System.Windows.Threading.DispatcherPriority.Normal, token);

    private async Task SaveCardAsync(AutoTaskConfig settings, CancellationToken token)
    {
        await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            _configurationService.SaveRobotTaskDefaults(settings.Key,
                JsonSerializer.SerializeToElement(RobotTaskConfiguration.Options(settings)));
            ApplyCard(Tasks.Single(t => t.Key == settings.Key), settings);
        }, System.Windows.Threading.DispatcherPriority.Normal, token);
    }

    private async Task CheckRobotKeysAsync(AutoTaskRequest request, CancellationToken cancellationToken)
    {
        var issues = await _autoTaskDependencyPreflightService
            .ValidateKeyBindingsAsync(request, _configurationService.Current.KeyBindings, cancellationToken)
            .ConfigureAwait(false);
        if (issues.Count > 0)
        {
            var keys = issues.Select(issue => issue.KeyBindingIssue.ConfigPropertyPath).Distinct();
            throw new InvalidOperationException($"Missing key bindings for '{request.Key}': {string.Join(", ", keys)}.");
        }
    }

    private async Task StopRobotTaskAsync()
    {
        try
        {
            await _robotTaskRuntime.StopAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            ShowExceptionDialog("Tasks.Dialog.ExecutionFailed.Title", ex, "Error.AutoTask.Generic.Message", "Error.AutoTask.Generic.Guidance");
        }
        finally
        {
            RunOnUiThread(ClearRunningTask);
        }
    }

    private void OpenTaskRuntimeWindow(AutoTaskConfig task)
    {
        var runtimeWindow = EnsureRuntimeWindow(task);

        RunOnUiThread(() =>
        {
            if (!runtimeWindow.IsVisible)
            {
                runtimeWindow.Show();
            }

            runtimeWindow.Activate();
        });
    }

    private AutoTaskRequest BuildRequest(AutoTaskConfig task)
    {
        var taskKind = ResolveTaskKind(task.Key);
        return taskKind switch
        {
            AutoTaskKind.Collection => BuildCollectionRequest(task),
            AutoTaskKind.GoldBalloon => BuildGoldBalloonRequest(task),
            AutoTaskKind.MonkeyXp => new AutoTaskRequest
            {
                Kind = AutoTaskKind.MonkeyXp,
                StageTarget = EasyStandardPlaceholderStageTarget,
                OperationIntervalMs = Math.Max(20, task.OperationIntervalMs),
                Key = task.Key
            },
            AutoTaskKind.BlackBorder => BuildBlackBorderRequest(task),
            AutoTaskKind.LoopStage => BuildLoopStageRequest(task),
            AutoTaskKind.Race => BuildRaceRequest(task),
            AutoTaskKind.Odyssey => BuildOdysseyRequest(task),
            _ => throw new InvalidOperationException($"Auto task '{taskKind}' is not supported on this page.")
        };
    }

    private AutoTaskRequest BuildCollectionRequest(AutoTaskConfig task)
    {
        var selectedVariantKey = task.SelectedVariantOption?.Code ?? ManagedScriptCollectionModeCatalog.Modes[0].Key;
        return new AutoTaskRequest
        {
            Kind = AutoTaskKind.Collection,
            StageTarget = CollectionPlaceholderStageTarget,
            VariantKey = selectedVariantKey,
            RequiredScriptSlotIds = GameElementCatalog.Maps
                .Where(map => map.Tier == MapDifficultyTier.Expert)
                .Select(map => ManagedScriptSlotIdFactory.CreateCollectionSlotId(selectedVariantKey, map.Type))
                .ToList(),
            OperationIntervalMs = Math.Max(20, task.OperationIntervalMs),
            Key = task.Key
        };
    }

    private AutoTaskRequest BuildGoldBalloonRequest(AutoTaskConfig task)
    {
        return new AutoTaskRequest
        {
            Kind = AutoTaskKind.GoldBalloon,
            StageTarget = EasyStandardPlaceholderStageTarget,
            RequiredScriptSlotIds = GameElementCatalog.Maps
                .Where(map => map.Tier == MapDifficultyTier.Beginner)
                .Select(map => ManagedScriptSlotIdFactory.CreateGoldBalloonSlotId(map.Type))
                .ToList(),
            OperationIntervalMs = Math.Max(20, task.OperationIntervalMs),
            Key = task.Key
        };
    }

    private AutoTaskRequest BuildBlackBorderRequest(AutoTaskConfig task)
    {
        var category = ParseEnumOrDefault(task.SelectedVariantOption?.Code, BlackBorderMapCategory.Beginner);
        var scopeTargets = BuildBlackBorderScopeTargets(category, task.SelectedMapOption?.Code);
        var firstTarget = scopeTargets.FirstOrDefault()
            ?? new StageEntryTarget
            {
                Map = BlackBorderTaskCatalog.GetMapsByCategory(category).First().Type,
                Difficulty = StageDifficulty.Easy,
                Mode = StageMode.Standard
            };
        var scopeMapCode = string.IsNullOrWhiteSpace(task.SelectedMapOption?.Code)
            ? AllMapsOptionCode
            : task.SelectedMapOption.Code;

        return new AutoTaskRequest
        {
            Kind = AutoTaskKind.BlackBorder,
            StageTarget = firstTarget,
            VariantKey = BuildBlackBorderScopeVariantKey(category, scopeMapCode),
            RequiredScriptSlotIds = scopeTargets
                .Select(target => ManagedScriptSlotIdFactory.CreateBlackBorderSlotId(
                    target.Map,
                    target.Difficulty,
                    target.Mode))
                .ToList(),
            OperationIntervalMs = Math.Max(20, task.OperationIntervalMs),
            Key = task.Key
        };
    }

    private AutoTaskRequest BuildLoopStageRequest(AutoTaskConfig task)
    {
        var scriptId = task.ScriptId?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(scriptId))
        {
            throw new InvalidOperationException("Loop-stage script ID is required.");
        }

        if (!_managedScriptLibraryService.TryGetManagedScriptFilePath(scriptId, out var filePath))
        {
            throw new InvalidOperationException($"Managed script ID '{scriptId}' was not found.");
        }

        return new AutoTaskRequest
        {
            Kind = AutoTaskKind.LoopStage,
            StageTarget = LoopStagePlaceholderStageTarget,
            OperationIntervalMs = Math.Max(20, task.OperationIntervalMs),
            PreferredScriptPath = filePath,
            LoopStageRunMode = ParseEnumOrDefault(
                task.SelectedLoopStageModeOption?.Code,
                LoopStageRunMode.Standard),
            ExitAfterRound = Math.Max(1, task.ExitAfterRound),
            VariantKey = scriptId,
            Key = task.Key
        };
    }

    private AutoTaskRequest BuildRaceRequest(AutoTaskConfig task)
    {
        var scriptId = task.ScriptId?.Trim() ?? string.Empty;
        if (!_managedScriptLibraryService.TryGetManagedScriptFilePath(scriptId, out var filePath))
        {
            throw new InvalidOperationException($"Managed script asset '{scriptId}' was not found.");
        }

        return new AutoTaskRequest
        {
            Kind = AutoTaskKind.Race,
            RaceTargetWins = Math.Max(0, task.RaceTargetWins),
            StageTarget = RacePlaceholderStageTarget,
            OperationIntervalMs = Math.Max(20, task.OperationIntervalMs),
            PreferredScriptPath = filePath,
            VariantKey = scriptId,
            Key = task.Key
        };
    }

    private AutoTaskRequest BuildOdysseyRequest(AutoTaskConfig task)
    {
        var rawScriptIds = new[]
        {
            task.ScriptId,
            task.ScriptId2,
            task.ScriptId3,
            task.ScriptId4,
            task.ScriptId5
        };

        var scriptIds = new List<string>(rawScriptIds.Length);
        var encounteredGap = false;
        foreach (var rawScriptId in rawScriptIds)
        {
            var scriptId = rawScriptId?.Trim() ?? string.Empty;
            if (scriptId.Length == 0)
            {
                encounteredGap = true;
                continue;
            }

            if (encounteredGap)
            {
                throw new InvalidOperationException("Odyssey script IDs must be filled in order without gaps.");
            }

            scriptIds.Add(scriptId);
        }

        if (scriptIds.Count < 3)
        {
            throw new InvalidOperationException("Odyssey requires at least 3 script IDs.");
        }

        var filePaths = new List<string>(scriptIds.Count);
        foreach (var scriptId in scriptIds)
        {
            if (!_managedScriptLibraryService.TryGetManagedScriptFilePath(scriptId, out var filePath))
            {
                throw new InvalidOperationException($"Managed script ID '{scriptId}' was not found.");
            }

            filePaths.Add(filePath);
        }

        return new AutoTaskRequest
        {
            Kind = AutoTaskKind.Odyssey,
            StageTarget = OdysseyPlaceholderStageTarget,
            OperationIntervalMs = Math.Max(20, task.OperationIntervalMs),
            PreferredScriptPaths = filePaths,
            VariantKey = string.Join(";", scriptIds),
            Key = task.Key
        };
    }

    private void OpenTutorial(AutoTaskConfig? task)
    {
        if (task is null || string.IsNullOrWhiteSpace(task.TutorialUrl))
        {
            return;
        }

        _ = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = task.TutorialUrl,
            UseShellExecute = true
        });
    }

    private void RefreshLocalizedContent()
    {
        var collectionVariantOptions = BuildCollectionVariantOptions();
        var blackBorderCategoryOptions = BuildBlackBorderCategoryOptions();
        var blackBorderExportTypeOptions = BuildBlackBorderExportTypeOptions();
        var loopStageModeOptions = BuildLoopStageModeOptions();

        foreach (var task in Tasks)
        {
            task.Title = _localizationService.T($"Tasks.{task.Key}.Title");
            task.Description = _localizationService.T(IsTaskUnavailable(task.Key) ? "Tasks.VisionUnavailable" : $"Tasks.{task.Key}.Description");
            task.TutorialUrl = DocumentationLinks.ForAutoTask(task.Key);
            task.RunningButtonText = task.IsRunning ? _localizationService.T("Tasks.Stop") : _localizationService.T("Tasks.Start");
            task.SubscriptionLabel = ResolveSubscriptionLabel(task.Key);
            task.SubscriptionDescription = ResolveSubscriptionDescription(task.Key);

            if (string.Equals(task.Key, AutoTaskKind.Collection.ToKey(), StringComparison.OrdinalIgnoreCase))
            {
                var previousVariantCode = task.SelectedVariantOption?.Code;
                task.VariantOptions = new ObservableCollection<LanguageOption>(collectionVariantOptions);
                task.SelectedVariantOption = SelectOption(task.VariantOptions, previousVariantCode)
                    ?? task.VariantOptions.FirstOrDefault();
            }
            else if (string.Equals(task.Key, AutoTaskKind.BlackBorder.ToKey(), StringComparison.OrdinalIgnoreCase))
            {
                var previousCategoryCode = task.SelectedVariantOption?.Code;
                var previousMapCode = task.SelectedMapOption?.Code;
                var previousExportTypeCode = task.SelectedSubscriptionExportTypeOption?.Code;
                var previousSubscriptionMapCode = task.SelectedSubscriptionMapOption?.Code;

                task.VariantOptions = new ObservableCollection<LanguageOption>(blackBorderCategoryOptions);
                task.SelectedVariantOption = SelectOption(task.VariantOptions, previousCategoryCode)
                    ?? task.VariantOptions.FirstOrDefault();
                RefreshBlackBorderMapOptions(task, previousMapCode);

                task.SubscriptionExportTypeOptions = new ObservableCollection<LanguageOption>(blackBorderExportTypeOptions);
                task.SelectedSubscriptionExportTypeOption = SelectOption(task.SubscriptionExportTypeOptions, previousExportTypeCode)
                    ?? task.SubscriptionExportTypeOptions.FirstOrDefault();
                task.SubscriptionMapOptions = new ObservableCollection<LanguageOption>(BuildAllMapOptions());
                task.SelectedSubscriptionMapOption = SelectOption(task.SubscriptionMapOptions, previousSubscriptionMapCode)
                    ?? task.SubscriptionMapOptions.FirstOrDefault();
                UpdateSubscriptionMapSelectionVisibility(task);
            }
            else if (string.Equals(task.Key, AutoTaskKind.LoopStage.ToKey(), StringComparison.OrdinalIgnoreCase))
            {
                var previousModeCode = task.SelectedLoopStageModeOption?.Code;
                task.LoopStageModeOptions = new ObservableCollection<LanguageOption>(loopStageModeOptions);
                task.SelectedLoopStageModeOption = SelectOption(task.LoopStageModeOptions, previousModeCode)
                    ?? task.LoopStageModeOptions.FirstOrDefault();
            }

            if (_runtimeViewModelsByTaskKey.TryGetValue(task.Key, out var runtimeViewModel))
            {
                runtimeViewModel.UpdateTaskMetadata(task.Title, BuildTaskRuntimeSummary(task));
            }
        }

        OnPropertyChanged(nameof(PageTitle));
        OnPropertyChanged(nameof(PageDescription));
        OnPropertyChanged(nameof(ImportButtonText));
        OnPropertyChanged(nameof(ImportSubscriptionPackageText));
        OnPropertyChanged(nameof(ImportSingleScriptText));
        OnPropertyChanged(nameof(ImportProgressTitle));
        OnPropertyChanged(nameof(ImportSubscriptionProgressInitialMessage));
        OnPropertyChanged(nameof(TutorialLinkText));
        OnPropertyChanged(nameof(OperationIntervalLabel));
        OnPropertyChanged(nameof(OperationIntervalDescription));
        OnPropertyChanged(nameof(CollectionOptionLabel));
        OnPropertyChanged(nameof(CollectionOptionDescription));
        OnPropertyChanged(nameof(FeaturedInstaLabel));
        OnPropertyChanged(nameof(FeaturedInstaButtonText));
        RefreshFeaturedInstaSummaries();
        OnPropertyChanged(nameof(BlackBorderCategoryLabel));
        OnPropertyChanged(nameof(BlackBorderCategoryDescription));
        OnPropertyChanged(nameof(MapLabel));
        OnPropertyChanged(nameof(MapDescription));
        OnPropertyChanged(nameof(ScriptConfigLabel));
        OnPropertyChanged(nameof(ScriptConfigDescription));
        OnPropertyChanged(nameof(ScriptConfigButtonText));
        OnPropertyChanged(nameof(ScriptIdLabel));
        OnPropertyChanged(nameof(ScriptIdDescription));
        OnPropertyChanged(nameof(RaceTargetWinsLabel));
        OnPropertyChanged(nameof(RaceTargetWinsDescription));
        OnPropertyChanged(nameof(LoopStageModeLabel));
        OnPropertyChanged(nameof(LoopStageModeDescription));
        OnPropertyChanged(nameof(ExitAfterRoundLabel));
        OnPropertyChanged(nameof(ExitAfterRoundDescription));
        OnPropertyChanged(nameof(OdysseyScriptIdsLabel));
        OnPropertyChanged(nameof(OdysseyScriptIdsDescription));
        OnPropertyChanged(nameof(RobotControlListenUrlLabel));
        OnPropertyChanged(nameof(RobotControlListenUrlDescription));
        OnPropertyChanged(nameof(RobotControlLocalListenButtonText));
        OnPropertyChanged(nameof(RobotControlLanListenButtonText));
        OnPropertyChanged(nameof(RobotControlAccessTokenLabel));
        OnPropertyChanged(nameof(RobotControlAccessTokenDescription));
        OnPropertyChanged(nameof(CollectionSubscriptionLabel));
        OnPropertyChanged(nameof(CollectionSubscriptionDescription));
        OnPropertyChanged(nameof(GoldBalloonSubscriptionLabel));
        OnPropertyChanged(nameof(GoldBalloonSubscriptionDescription));
        OnPropertyChanged(nameof(BlackBorderSubscriptionLabel));
        OnPropertyChanged(nameof(BlackBorderSubscriptionDescription));
        OnPropertyChanged(nameof(SubscriptionExportButtonText));
        OnPropertyChanged(nameof(SubscriptionExportTypeLabel));
        OnPropertyChanged(nameof(SubscriptionExportMapLabel));
    }

    private void OnTaskPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (sender is not AutoTaskConfig task)
        {
            return;
        }

        if (string.Equals(task.Key, AutoTaskKind.BlackBorder.ToKey(), StringComparison.OrdinalIgnoreCase))
        {
            switch (e.PropertyName)
            {
                case nameof(AutoTaskConfig.SelectedVariantOption):
                    RefreshBlackBorderMapOptions(task, task.SelectedMapOption?.Code);
                    UpdateRuntimeSummary(task);
                    break;
                case nameof(AutoTaskConfig.SelectedMapOption):
                    UpdateRuntimeSummary(task);
                    break;
                case nameof(AutoTaskConfig.SelectedSubscriptionExportTypeOption):
                    UpdateSubscriptionMapSelectionVisibility(task);
                    break;
            }
        }
        else if (string.Equals(task.Key, AutoTaskKind.Collection.ToKey(), StringComparison.OrdinalIgnoreCase) &&
                 e.PropertyName == nameof(AutoTaskConfig.SelectedVariantOption))
        {
            UpdateRuntimeSummary(task);
        }
        else if (task.ShowRaceConfiguration &&
                 e.PropertyName is nameof(AutoTaskConfig.ScriptId) or nameof(AutoTaskConfig.RaceTargetWins))
        {
            UpdateRuntimeSummary(task);
        }
        else if (string.Equals(task.Key, AutoTaskKind.LoopStage.ToKey(), StringComparison.OrdinalIgnoreCase) &&
                 e.PropertyName is nameof(AutoTaskConfig.ScriptId)
                     or nameof(AutoTaskConfig.SelectedLoopStageModeOption)
                     or nameof(AutoTaskConfig.ExitAfterRound))
        {
            UpdateRuntimeSummary(task);
        }
        else if (string.Equals(task.Key, AutoTaskKind.Odyssey.ToKey(), StringComparison.OrdinalIgnoreCase) &&
                 e.PropertyName is nameof(AutoTaskConfig.ScriptId)
                     or nameof(AutoTaskConfig.ScriptId2)
                     or nameof(AutoTaskConfig.ScriptId3)
                     or nameof(AutoTaskConfig.ScriptId4)
                     or nameof(AutoTaskConfig.ScriptId5))
        {
            UpdateRuntimeSummary(task);
        }
    }

    private IReadOnlyList<LanguageOption> BuildCollectionVariantOptions()
    {
        return
        [
            new LanguageOption
            {
                Code = "simple",
                DisplayName = _localizationService.T("Tasks.CollectionOption.Simple")
            },
            new LanguageOption
            {
                Code = "double-cash",
                DisplayName = _localizationService.T("Tasks.CollectionOption.DoubleCash")
            },
            new LanguageOption
            {
                Code = "fast-track",
                DisplayName = _localizationService.T("Tasks.CollectionOption.FastTrack")
            },
            new LanguageOption
            {
                Code = "double-cash-fast-track",
                DisplayName = _localizationService.T("Tasks.CollectionOption.DoubleCashFastTrack")
            }
        ];
    }

    private IReadOnlyList<LanguageOption> BuildLoopStageModeOptions()
    {
        return
        [
            new LanguageOption
            {
                Code = LoopStageRunMode.Standard.ToString(),
                DisplayName = _localizationService.T("Tasks.LoopStageMode.Standard")
            },
            new LanguageOption
            {
                Code = LoopStageRunMode.FreeplayUntilRound.ToString(),
                DisplayName = _localizationService.T("Tasks.LoopStageMode.FreeplayUntilRound")
            }
        ];
    }

    private IReadOnlyList<LanguageOption> BuildBlackBorderCategoryOptions()
    {
        return BlackBorderTaskCatalog.Categories
            .Select(category => new LanguageOption
            {
                Code = category.ToString(),
                DisplayName = _localizationService.T($"Tasks.BlackBorderCategory.{category}")
            })
            .ToList();
    }

    private IReadOnlyList<LanguageOption> BuildBlackBorderExportTypeOptions()
    {
        return
        [
            CreateExportTypeOption(BlackBorderSubscriptionExportType.BeginnerMaps),
            CreateExportTypeOption(BlackBorderSubscriptionExportType.IntermediateMaps),
            CreateExportTypeOption(BlackBorderSubscriptionExportType.AdvancedMaps),
            CreateExportTypeOption(BlackBorderSubscriptionExportType.ExpertMaps),
            CreateExportTypeOption(BlackBorderSubscriptionExportType.SingleMap)
        ];
    }

    private LanguageOption CreateExportTypeOption(BlackBorderSubscriptionExportType exportType)
    {
        return new LanguageOption
        {
            Code = exportType.ToString(),
            DisplayName = _localizationService.T($"Tasks.BlackBorderSubscription.ExportType.{exportType}")
        };
    }

    private IReadOnlyList<LanguageOption> BuildAllMapOptions()
    {
        return GameElementCatalog.Maps
            .Select(map => new LanguageOption
            {
                Code = map.Type.ToString(),
                DisplayName = GameElementCatalog.GetMapDisplayName(map.Type)
            })
            .ToList();
    }

    private void RefreshBlackBorderMapOptions(AutoTaskConfig task, string? previousMapCode = null)
    {
        var category = ParseEnumOrDefault(task.SelectedVariantOption?.Code, BlackBorderMapCategory.Beginner);
        var options = new List<LanguageOption>
        {
            new()
            {
                Code = AllMapsOptionCode,
                DisplayName = _localizationService.T("Tasks.Map.All")
            }
        };
        options.AddRange(BlackBorderTaskCatalog.GetMapsByCategory(category)
            .Select(map => new LanguageOption
            {
                Code = map.Type.ToString(),
                DisplayName = GameElementCatalog.GetMapDisplayName(map.Type)
            }));

        task.MapOptions = new ObservableCollection<LanguageOption>(options);
        task.SelectedMapOption = SelectOption(task.MapOptions, previousMapCode) ?? task.MapOptions.FirstOrDefault();
    }

    private void UpdateSubscriptionMapSelectionVisibility(AutoTaskConfig task)
    {
        var exportType = ParseEnumOrDefault(
            task.SelectedSubscriptionExportTypeOption?.Code,
            BlackBorderSubscriptionExportType.BeginnerMaps);
        task.ShowSubscriptionMapSelection = exportType == BlackBorderSubscriptionExportType.SingleMap;
    }

    private void SetRunningTask(string taskKey)
    {
        _runningTaskKey = taskKey ?? string.Empty;
        foreach (var task in Tasks)
        {
            task.IsRunning = string.Equals(task.Key, _runningTaskKey, StringComparison.OrdinalIgnoreCase);
            task.RunningButtonText = task.IsRunning ? _localizationService.T("Tasks.Stop") : _localizationService.T("Tasks.Start");
        }

        NotifyTaskCommandsCanExecuteChanged();
    }

    private void ClearRunningTask()
    {
        _runningTaskKey = string.Empty;
        foreach (var task in Tasks)
        {
            task.IsRunning = false;
            task.RunningButtonText = _localizationService.T("Tasks.Start");
        }

        NotifyTaskCommandsCanExecuteChanged();
    }

    private bool IsAnyTaskRunning()
    {
        return _autoTaskCoordinator.IsRunning ||
               _robotTaskRuntime.IsRunning ||
               !string.IsNullOrWhiteSpace(_runningTaskKey);
    }

    private bool IsAnyTaskRuntimeWindowOpen()
    {
        return _runtimeWindowsByTaskKey.Count > 0;
    }

    private bool IsRuntimeWindowOpenForDifferentTask(AutoTaskConfig task)
    {
        return _runtimeWindowsByTaskKey.Keys.Any(key =>
            !string.Equals(key, task.Key, StringComparison.OrdinalIgnoreCase));
    }

    private void NotifyTaskCommandsCanExecuteChanged()
    {
        ToggleTaskCommand.NotifyCanExecuteChanged();
    }

    private static bool IsRobotControlTask(AutoTaskConfig task)
    {
        return string.Equals(task.Key, RobotTaskConstants.TaskKey, StringComparison.OrdinalIgnoreCase);
    }

    private void ShowDialog(string titleKey, string message, AppDialogSeverity severity = AppDialogSeverity.Info)
    {
        RunOnUiThread(() => _appDialogService.Show(new AppDialogRequest
        {
            Title = _localizationService.T(titleKey),
            Message = message,
            Severity = severity,
            PrimaryButtonText = _localizationService.T("Tasks.Dialog.Ok")
        }));
    }

    private void ShowDialogByKey(string titleKey, string messageKey)
    {
        ShowDialog(titleKey, _localizationService.T(messageKey), AppDialogSeverity.Warning);
    }

    private void ShowExceptionDialog(
        string titleKey,
        Exception exception,
        string? fallbackMessageKey = null,
        string? fallbackGuidanceKey = null,
        AutoTaskConfig? taskForAction = null)
    {
        var error = UserFacingErrorService.Instance.TranslateException(
            exception,
            fallbackMessageKey,
            fallbackGuidanceKey);
        ShowUserFacingErrorDialog(titleKey, error, taskForAction);
    }

    private void ShowAutoTaskFailureDialog(AutoTaskConfig task, AutoTaskExecutionResult result)
    {
        var error = UserFacingErrorService.Instance.TranslateAutoTaskFailure(result.Failure, result.Exception);
        ShowUserFacingErrorDialog("Tasks.Dialog.ExecutionFailed.Title", error, task);
    }

    private void ShowUserFacingErrorDialog(string titleKey, UserFacingError error, AutoTaskConfig? taskForAction)
    {
        RunOnUiThread(() =>
        {
            var canExecuteAction = CanExecuteSuggestedAction(error.SuggestedAction, taskForAction);
            var dialogResult = _appDialogService.Show(
                UserFacingErrorService.Instance.BuildDialogRequest(
                    _localizationService.T(titleKey),
                    error,
                    allowSuggestedAction: canExecuteAction,
                    primaryButtonText: _localizationService.T("Tasks.Dialog.Ok")));

            if (canExecuteAction && dialogResult == AppDialogResult.Primary)
            {
                ExecuteSuggestedAction(error.SuggestedAction, taskForAction);
            }
        });
    }

    private static bool CanExecuteSuggestedAction(ErrorDialogActionKind actionKind, AutoTaskConfig? taskForAction)
    {
        return actionKind switch
        {
            ErrorDialogActionKind.OpenSettings => true,
            ErrorDialogActionKind.OpenStartPage => true,
            ErrorDialogActionKind.OpenTaskScriptConfig => taskForAction is not null,
            _ => false
        };
    }

    private void ExecuteSuggestedAction(ErrorDialogActionKind actionKind, AutoTaskConfig? taskForAction)
    {
        switch (actionKind)
        {
            case ErrorDialogActionKind.OpenSettings:
                if (Application.Current?.MainWindow is MainWindow settingsWindow)
                {
                    settingsWindow.NavigateToSettingsPage();
                }
                break;

            case ErrorDialogActionKind.OpenStartPage:
                if (Application.Current?.MainWindow is MainWindow startWindow)
                {
                    startWindow.NavigateToStartPage();
                }
                break;

            case ErrorDialogActionKind.OpenTaskScriptConfig:
                if (taskForAction is not null)
                {
                    OpenTaskScriptConfig(taskForAction);
                }
                break;
        }
    }

    private void OpenTaskScriptConfig(AutoTaskConfig? task)
    {
        if (task is null)
        {
            return;
        }

        var taskKind = ResolveTaskKind(task.Key);
        if (taskKind == AutoTaskKind.Collection)
        {
            OpenCollectionScriptConfig(task);
            return;
        }

        if (taskKind is AutoTaskKind.GoldBalloon or AutoTaskKind.MonkeyXp)
        {
            OpenMapScriptConfig(taskKind);
            return;
        }

        if (taskKind == AutoTaskKind.BlackBorder)
        {
            OpenBlackBorderScriptConfig(task);
            return;
        }

        var editorKey = $"{taskKind}:bindings";
        if (_textEditorWindowsByKey.TryGetValue(editorKey, out var existingWindow))
        {
            RunOnUiThread(() =>
            {
                if (!existingWindow.IsVisible)
                {
                    existingWindow.Show();
                }

                existingWindow.Activate();
            });
            return;
        }

        try
        {
            var filePath = _managedScriptLibraryService.EnsureTaskBindingTemplate(taskKind);
            var viewModel = new TextFileEditorWindowViewModel(
                _localizationService,
                _appDialogService,
                filePath,
                () =>
                {
                    if (_textEditorWindowsByKey.TryGetValue(editorKey, out var editorWindow))
                    {
                        editorWindow.Close();
                    }
                });
            var window = new TextFileEditorWindow(viewModel);

            var owner = Application.Current?.Windows
                .OfType<Window>()
                .FirstOrDefault(x => x.IsActive)
                ?? Application.Current?.MainWindow;
            if (owner is not null && !ReferenceEquals(owner, window))
            {
                window.Owner = owner;
            }

            window.Closed += OnTextEditorWindowClosed;
            _textEditorWindowsByKey[editorKey] = window;

            RunOnUiThread(() =>
            {
                window.Show();
                window.Activate();
            });
        }
        catch (Exception ex)
        {
            ShowExceptionDialog("Tasks.Dialog.ScriptConfigOpenFailed.Title", ex);
        }
    }

    private void ExportSubscription(AutoTaskConfig? task)
    {
        if (task is null)
        {
            return;
        }

        var taskKind = ResolveTaskKind(task.Key);
        switch (taskKind)
        {
            case AutoTaskKind.Collection:
                ExportCollectionSubscription();
                return;
            case AutoTaskKind.GoldBalloon:
                ExportGoldBalloonSubscription();
                return;
            case AutoTaskKind.BlackBorder:
                ExportBlackBorderSubscription(task);
                return;
            default:
                return;
        }
    }

    private void ExportCollectionSubscription()
    {
        var dialog = new SaveFileDialog
        {
            Filter = _localizationService.T("Tasks.Subscription.ExportFilter"),
            FileName = "collection-subscription.btdsub"
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            if (ScriptExperienceDialogs.Ask(_localizationService, _appDialogService, "Export", "Include", "Skip") is bool include)
            {
                _collectionScriptSubscriptionService.Export(dialog.FileName, include);
            }
        }
        catch (Exception ex)
        {
            ShowExceptionDialog("Tasks.Dialog.CollectionSubscriptionExportFailed.Title", ex, "Error.Library.ExportFailed.Message", "Error.Library.ExportFailed.Guidance");
        }
    }

    private void ExportGoldBalloonSubscription()
    {
        var dialog = new SaveFileDialog
        {
            Filter = _localizationService.T("Tasks.Subscription.ExportFilter"),
            FileName = "goldballoon-subscription.btdsub"
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            if (ScriptExperienceDialogs.Ask(_localizationService, _appDialogService, "Export", "Include", "Skip") is bool include)
            {
                _goldBalloonScriptSubscriptionService.Export(dialog.FileName, include);
            }
        }
        catch (Exception ex)
        {
            ShowExceptionDialog("Tasks.Dialog.GoldBalloonSubscriptionExportFailed.Title", ex, "Error.Library.ExportFailed.Message", "Error.Library.ExportFailed.Guidance");
        }
    }

    private void ExportBlackBorderSubscription(AutoTaskConfig task)
    {
        var exportType = ParseEnumOrDefault(
            task.SelectedSubscriptionExportTypeOption?.Code,
            BlackBorderSubscriptionExportType.BeginnerMaps);
        var map = exportType == BlackBorderSubscriptionExportType.SingleMap
            ? ParseEnumOrDefault(task.SelectedSubscriptionMapOption?.Code, GameMapType.MonkeyMeadow)
            : (GameMapType?)null;

        var fileName = exportType == BlackBorderSubscriptionExportType.SingleMap && map is not null
            ? $"blackborder-{map.Value}.btdsub"
            : $"blackborder-{exportType}.btdsub";
        var dialog = new SaveFileDialog
        {
            Filter = _localizationService.T("Tasks.Subscription.ExportFilter"),
            FileName = fileName
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            var descriptor = new BlackBorderSubscriptionDescriptor
            {
                ExportType = exportType,
                Category = TryMapExportTypeToCategory(exportType),
                Map = map
            };
            if (ScriptExperienceDialogs.Ask(_localizationService, _appDialogService, "Export", "Include", "Skip") is bool include)
            {
                _blackBorderScriptSubscriptionService.Export(dialog.FileName, descriptor, include);
            }
        }
        catch (Exception ex)
        {
            ShowExceptionDialog("Tasks.Dialog.BlackBorderSubscriptionExportFailed.Title", ex, "Error.Library.ExportFailed.Message", "Error.Library.ExportFailed.Guidance");
        }
    }

    private async Task ImportSubscriptionPackageAsync()
    {
        var dialog = new OpenFileDialog
        {
            Filter = _localizationService.T("Tasks.Subscription.ImportFilter"),
            Multiselect = false
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        bool? overwrite;
        try
        {
            overwrite = ScriptExperiencePackageService.HasExperience(dialog.FileName)
                ? ScriptExperienceDialogs.AskOverwrite(_localizationService, _appDialogService, scripts: true)
                : false;
            if (overwrite is null) return;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            ShowExceptionDialog("Tasks.Dialog.SubscriptionImportFailed.Title", ex, "Error.Library.ImportFailed.Message", "Error.Library.ImportFailed.Guidance");
            return;
        }

        ExperienceImportResult? result = null;
        using (var progressDialog = _importProgressDialogService.Show(new ImportProgressDialogRequest
        {
            Title = ImportProgressTitle,
            Message = ImportSubscriptionProgressInitialMessage,
            ProgressValue = 0,
            ProgressMaximum = 1,
            IsIndeterminate = true
        }))
        {
            await ExecuteAssetImportAsync(async () =>
            {
                var progress = new Progress<SubscriptionImportProgress>(report =>
                {
                    var total = Math.Max(report.TotalScriptCount, 1);
                    progressDialog.UpdateProgress(report.ProcessedScriptCount, total, isIndeterminate: false);
                    progressDialog.UpdateMessage(string.Format(
                        _localizationService.T("Tasks.Dialog.ImportProgress.SubscriptionMessage"),
                        report.ProcessedScriptCount,
                        report.TotalScriptCount));
                });

                result = await Task.Run(() =>
                {
                    if (BlackBorderScriptSubscriptionService.IsBlackBorderSubscriptionPackage(dialog.FileName))
                    {
                        return _blackBorderScriptSubscriptionService.Import(dialog.FileName, progress, overwrite.Value);
                    }

                    if (GoldBalloonScriptSubscriptionService.IsGoldBalloonSubscriptionPackage(dialog.FileName))
                    {
                        return _goldBalloonScriptSubscriptionService.Import(dialog.FileName, progress, overwrite.Value);
                    }

                    if (CollectionScriptSubscriptionService.IsCollectionSubscriptionPackage(dialog.FileName))
                    {
                        return _collectionScriptSubscriptionService.Import(dialog.FileName, progress, overwrite.Value);
                    }

                    throw new InvalidDataException(_localizationService.T("Tasks.Dialog.UnsupportedSubscription.Message"));
                }).ConfigureAwait(false);
            }, "Tasks.Dialog.SubscriptionImportFailed.Title");
        }
        if (result is not null) ScriptExperienceDialogs.Report(_localizationService, _appDialogService, result);
    }

    private async Task ImportSingleScriptAsync()
    {
        var dialog = new OpenFileDialog
        {
            Filter = _localizationService.T("Tasks.Script.ImportFilter"),
            Multiselect = false
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        await ExecuteAssetImportAsync(async () =>
        {
            var extension = Path.GetExtension(dialog.FileName);
            if (!string.Equals(extension, ".btd", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(extension, ".btd6", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(_localizationService.T("Tasks.Dialog.UnsupportedScript.Message"));
            }

            var imported = await Task.Run(() => _managedScriptLibraryService.ImportScript(dialog.FileName)).ConfigureAwait(false);
            var loopStageTask = FindTask(AutoTaskKind.LoopStage);
            if (loopStageTask is null)
            {
                throw new InvalidOperationException("Loop-stage task was not found.");
            }

            RunOnUiThread(() => loopStageTask.ScriptId = imported.ScriptId);
        }, "Tasks.Dialog.ScriptImportFailed.Title");
    }

    private async Task ExecuteAssetImportAsync(Func<Task> importAction, string errorTitleKey)
    {
        ArgumentNullException.ThrowIfNull(importAction);

        SetIsImportingAssets(true);
        try
        {
            await importAction().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            ShowExceptionDialog(errorTitleKey, ex, "Error.Library.ImportFailed.Message", "Error.Library.ImportFailed.Guidance");
        }
        finally
        {
            RunOnUiThread(() => SetIsImportingAssets(false));
        }
    }

    private bool CanImportAssets()
    {
        return !_isImportingAssets;
    }

    private void SetIsImportingAssets(bool value)
    {
        if (_isImportingAssets == value)
        {
            return;
        }

        _isImportingAssets = value;
        ImportSubscriptionPackageCommand.NotifyCanExecuteChanged();
        ImportSingleScriptCommand.NotifyCanExecuteChanged();
    }

    private string ResolveSubscriptionLabel(string taskKey)
    {
        return string.Equals(taskKey, AutoTaskKind.GoldBalloon.ToKey(), StringComparison.OrdinalIgnoreCase)
            ? GoldBalloonSubscriptionLabel
            : CollectionSubscriptionLabel;
    }

    private string ResolveSubscriptionDescription(string taskKey)
    {
        return string.Equals(taskKey, AutoTaskKind.GoldBalloon.ToKey(), StringComparison.OrdinalIgnoreCase)
            ? GoldBalloonSubscriptionDescription
            : CollectionSubscriptionDescription;
    }

    private AutoTaskConfig? FindTask(AutoTaskKind taskKind)
    {
        var key = taskKind.ToKey();
        return Tasks.FirstOrDefault(task => string.Equals(task.Key, key, StringComparison.OrdinalIgnoreCase));
    }

    private TaskRuntimeWindow EnsureRuntimeWindow(AutoTaskConfig task)
    {
        if (_runtimeWindowsByTaskKey.TryGetValue(task.Key, out var existingWindow))
        {
            return existingWindow;
        }

        AutoTaskRequest? preflightedRequest = null;
        var runtimeViewModel = new TaskRuntimeWindowViewModel(
            _localizationService,
            task.Title,
            BuildTaskRuntimeSummary(task),
            task.OperationIntervalMs,
            startExecutionAsync: viewModel => StartTaskExecutionAsync(
                task,
                viewModel,
                preflightedRequest ?? throw new InvalidOperationException("Auto-task preflight request is unavailable.")),
            requestStop: () => _autoTaskCoordinator.RequestStop(),
            preflightAsync: async (viewModel, cancellationToken) =>
            {
                preflightedRequest = await PreflightTaskExecutionAsync(task, viewModel, cancellationToken);
                return preflightedRequest is not null;
            });
        var runtimeWindow = new TaskRuntimeWindow(runtimeViewModel);

        var owner = Application.Current?.Windows
            .OfType<Window>()
            .FirstOrDefault(x => x.IsActive)
            ?? Application.Current?.MainWindow;
        if (owner is not null && !ReferenceEquals(owner, runtimeWindow))
        {
            runtimeWindow.Owner = owner;
        }

        runtimeWindow.Closed += OnTaskRuntimeWindowClosed;
        _runtimeWindowsByTaskKey[task.Key] = runtimeWindow;
        _runtimeViewModelsByTaskKey[task.Key] = runtimeViewModel;
        NotifyTaskCommandsCanExecuteChanged();
        return runtimeWindow;
    }

    private async Task<AutoTaskRequest?> PreflightTaskExecutionAsync(
        AutoTaskConfig task,
        TaskRuntimeWindowViewModel runtimeViewModel,
        CancellationToken cancellationToken)
    {
        try
        {
            if (task.ShowRaceConfiguration && string.IsNullOrWhiteSpace(task.ScriptId))
            {
                ShowDialogByKey("Tasks.Dialog.StartFailed.Title", "Error.AutoTask.Race.ScriptNotConfigured.Guidance");
                return null;
            }

            task.OperationIntervalMs = runtimeViewModel.OperationIntervalMs;
            var request = BuildRequest(task);
            var issues = await _autoTaskDependencyPreflightService
                .ValidateKeyBindingsAsync(request, _configurationService.Current.KeyBindings, cancellationToken);
            if (issues.Count == 0)
            {
                return request;
            }

            ShowMissingKeyBindingsDialog(issues);
            return null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex)
        {
            ShowExceptionDialog("Tasks.Dialog.StartFailed.Title", ex, "Error.AutoTask.StartFailed.Message", "Error.AutoTask.StartFailed.Guidance");
            return null;
        }
    }

    private void RefreshFeaturedInstaSummaries()
    {
        var summary = BuildFeaturedInstaSummary();
        foreach (var task in Tasks.Where(t => t.ShowCollectionFeaturedInstaConfiguration))
        {
            task.FeaturedInstaSummary = summary;
        }
    }

    private string BuildFeaturedInstaSummary()
    {
        var cfg = _configurationService.Current;
        if (!cfg.CollectionFeaturedInstaAutoSelectEnabled)
        {
            return _localizationService.T("Tasks.FeaturedInsta.Summary.Disabled");
        }

        var priority = cfg.CollectionFeaturedInstaPriority ?? [];
        if (priority.Count == 0)
        {
            return _localizationService.T("Tasks.FeaturedInsta.Summary.Empty");
        }

        var names = new List<string>();
        foreach (var raw in priority)
        {
            if (Enum.TryParse<MonkeyTowerType>(raw, ignoreCase: true, out var tower))
            {
                names.Add(GameElementCatalog.GetMonkeyTowerDisplayName(tower));
            }
        }

        if (names.Count == 0)
        {
            return _localizationService.T("Tasks.FeaturedInsta.Summary.Empty");
        }

        const int maxPreview = 5;
        var preview = string.Join(" > ", names.Take(maxPreview));
        if (names.Count > maxPreview)
        {
            preview = string.Format(_localizationService.T("Tasks.FeaturedInsta.Summary.More"), preview, names.Count);
        }

        return string.Format(_localizationService.T("Tasks.FeaturedInsta.Summary.Active"), preview);
    }

    private void OpenFeaturedInstaConfig(AutoTaskConfig? task)
    {
        if (_featuredInstaPriorityWindow is not null)
        {
            RunOnUiThread(() =>
            {
                if (!_featuredInstaPriorityWindow.IsVisible)
                {
                    _featuredInstaPriorityWindow.Show();
                }

                _featuredInstaPriorityWindow.Activate();
            });
            return;
        }

        try
        {
            var viewModel = new FeaturedInstaPriorityWindowViewModel(
                _localizationService,
                _configurationService,
                () => _featuredInstaPriorityWindow?.Close(),
                RefreshFeaturedInstaSummaries);
            var window = new FeaturedInstaPriorityWindow(viewModel);
            var owner = Application.Current?.Windows
                .OfType<Window>()
                .FirstOrDefault(x => x.IsActive)
                ?? Application.Current?.MainWindow;
            if (owner is not null && !ReferenceEquals(owner, window))
            {
                window.Owner = owner;
            }

            window.Closed += OnFeaturedInstaPriorityWindowClosed;
            _featuredInstaPriorityWindow = window;

            RunOnUiThread(() =>
            {
                window.Show();
                window.Activate();
            });
        }
        catch (Exception ex)
        {
            ShowExceptionDialog("Tasks.Dialog.ScriptConfigOpenFailed.Title", ex);
        }
    }

    private void OnFeaturedInstaPriorityWindowClosed(object? sender, EventArgs e)
    {
        if (sender is FeaturedInstaPriorityWindow window)
        {
            window.Closed -= OnFeaturedInstaPriorityWindowClosed;
        }

        _featuredInstaPriorityWindow = null;
    }

    private void OpenCollectionScriptConfig(AutoTaskConfig task)
    {
        if (_collectionScriptBindingWindow is not null)
        {
            RunOnUiThread(() =>
            {
                if (!_collectionScriptBindingWindow.IsVisible)
                {
                    _collectionScriptBindingWindow.Show();
                }

                _collectionScriptBindingWindow.Activate();
            });
            return;
        }

        try
        {
            var viewModel = new CollectionScriptBindingWindowViewModel(
                _localizationService,
                _appDialogService,
                _managedScriptLibraryService,
                task.SelectedVariantOption?.Code,
                () => _collectionScriptBindingWindow?.Close());
            var window = new CollectionScriptBindingWindow(viewModel);
            var owner = Application.Current?.Windows
                .OfType<Window>()
                .FirstOrDefault(x => x.IsActive)
                ?? Application.Current?.MainWindow;
            if (owner is not null && !ReferenceEquals(owner, window))
            {
                window.Owner = owner;
            }

            window.Closed += OnCollectionScriptBindingWindowClosed;
            _collectionScriptBindingWindow = window;

            RunOnUiThread(() =>
            {
                window.Show();
                window.Activate();
            });
        }
        catch (Exception ex)
        {
            ShowExceptionDialog("Tasks.Dialog.ScriptConfigOpenFailed.Title", ex);
        }
    }

    private void OpenMapScriptConfig(AutoTaskKind taskKind)
    {
        if (_mapScriptBindingWindows.TryGetValue(taskKind, out var existing))
        {
            RunOnUiThread(() =>
            {
                if (!existing.IsVisible)
                {
                    existing.Show();
                }

                existing.Activate();
            });
            return;
        }

        try
        {
            var viewModel = new GoldBalloonScriptBindingWindowViewModel(
                _localizationService,
                _appDialogService,
                _managedScriptLibraryService,
                () => _mapScriptBindingWindows.GetValueOrDefault(taskKind)?.Close(),
                taskKind);
            var window = new GoldBalloonScriptBindingWindow(viewModel);
            var owner = Application.Current?.Windows
                .OfType<Window>()
                .FirstOrDefault(x => x.IsActive)
                ?? Application.Current?.MainWindow;
            if (owner is not null && !ReferenceEquals(owner, window))
            {
                window.Owner = owner;
            }

            window.Closed += (_, _) => _mapScriptBindingWindows.Remove(taskKind);
            _mapScriptBindingWindows[taskKind] = window;

            RunOnUiThread(() =>
            {
                window.Show();
                window.Activate();
            });
        }
        catch (Exception ex)
        {
            ShowExceptionDialog("Tasks.Dialog.ScriptConfigOpenFailed.Title", ex);
        }
    }

    private void OpenBlackBorderScriptConfig(AutoTaskConfig task)
    {
        if (_blackBorderScriptBindingWindow is not null)
        {
            RunOnUiThread(() =>
            {
                if (!_blackBorderScriptBindingWindow.IsVisible)
                {
                    _blackBorderScriptBindingWindow.Show();
                }

                _blackBorderScriptBindingWindow.Activate();
            });
            return;
        }

        try
        {
            var initialCategory = ParseEnumOrDefault(
                task.SelectedVariantOption?.Code,
                BlackBorderMapCategory.Beginner);
            var selectedMapCode = task.SelectedMapOption?.Code;
            var initialMap = !string.IsNullOrWhiteSpace(selectedMapCode) &&
                             !string.Equals(selectedMapCode, AllMapsOptionCode, StringComparison.OrdinalIgnoreCase) &&
                             Enum.TryParse<GameMapType>(selectedMapCode, ignoreCase: true, out var parsedMap)
                ? parsedMap
                : (GameMapType?)null;

            var viewModel = new BlackBorderScriptBindingWindowViewModel(
                _localizationService,
                _appDialogService,
                _managedScriptLibraryService,
                initialCategory,
                initialMap,
                () => _blackBorderScriptBindingWindow?.Close());
            var window = new BlackBorderScriptBindingWindow(viewModel);
            var owner = Application.Current?.Windows
                .OfType<Window>()
                .FirstOrDefault(x => x.IsActive)
                ?? Application.Current?.MainWindow;
            if (owner is not null && !ReferenceEquals(owner, window))
            {
                window.Owner = owner;
            }

            window.Closed += OnBlackBorderScriptBindingWindowClosed;
            _blackBorderScriptBindingWindow = window;

            RunOnUiThread(() =>
            {
                window.Show();
                window.Activate();
            });
        }
        catch (Exception ex)
        {
            ShowExceptionDialog("Tasks.Dialog.ScriptConfigOpenFailed.Title", ex);
        }
    }

    private async Task StartTaskExecutionAsync(
        AutoTaskConfig task,
        TaskRuntimeWindowViewModel runtimeViewModel,
        AutoTaskRequest request)
    {
        EventHandler<AutoTaskProgressSnapshot>? progressHandler = (_, snapshot) =>
            runtimeViewModel.PostProgressSnapshot(snapshot);

        try
        {
            EnsureCaptureServiceRunning();

            _autoTaskCoordinator.ProgressChanged += progressHandler;
            RunOnUiThread(() => SetRunningTask(task.Key));

            var options = _configurationService.GetAutoTaskExecutionOptions();
            var result = await _autoTaskCoordinator.ExecuteAsync(request, options).ConfigureAwait(false);
            RunOnUiThread(() => runtimeViewModel.ApplyResult(result));

            if (result.Status == AutoTaskExecutionStatus.Failed)
            {
                ShowAutoTaskFailureDialog(task, result);
            }
        }
        catch (Exception ex)
        {
            RunOnUiThread(() => runtimeViewModel.ApplyUnexpectedException(ex));
            ShowExceptionDialog("Tasks.Dialog.StartFailed.Title", ex, "Error.AutoTask.StartFailed.Message", "Error.AutoTask.StartFailed.Guidance", task);
        }
        finally
        {
            _autoTaskCoordinator.ProgressChanged -= progressHandler;
            RunOnUiThread(ClearRunningTask);
        }
    }

    private void ShowMissingKeyBindingsDialog(IReadOnlyList<AutoTaskKeyBindingPreflightIssue> issues)
    {
        var issueLines = issues.Select(issue => string.Format(
            _localizationService.T("Tasks.Dialog.MissingKeyBindings.Item"),
            issue.ScriptDisplayName,
            issue.KeyBindingIssue.FirstStepIndex + 1,
            _localizationService.T(issue.KeyBindingIssue.LocalizationKey)));
        var result = _appDialogService.Show(new AppDialogRequest
        {
            Title = _localizationService.T("Tasks.Dialog.MissingKeyBindings.Title"),
            Message = string.Format(
                _localizationService.T("Tasks.Dialog.MissingKeyBindings.Message"),
                string.Join(Environment.NewLine, issueLines)),
            PrimaryButtonText = _localizationService.T("Tasks.Dialog.MissingKeyBindings.Configure"),
            CloseButtonText = _localizationService.T("Tasks.Dialog.Cancel")
        });

        if (result != AppDialogResult.Primary)
        {
            return;
        }

        var window = new KeyBindingsWindow(issues[0].KeyBindingIssue.ConfigPropertyPath);
        var owner = Application.Current?.Windows.OfType<Window>().FirstOrDefault(candidate => candidate.IsActive)
                    ?? Application.Current?.MainWindow;
        if (owner is not null && owner != window)
        {
            window.Owner = owner;
        }

        window.Show();
        _ = window.Activate();
    }

    private void EnsureCaptureServiceRunning()
    {
        if (_gameCaptureService.IsRunning)
        {
            if (!_maskWindowService.IsRunning)
            {
                _maskWindowService.Start();
                _maskWindowService.RefreshNow();
            }

            return;
        }

        var captureOptions = BuildCaptureOptions();
        _gameCaptureService.Configure(captureOptions);

        if (!_gameCaptureService.TryStart(captureOptions, out _))
        {
            throw new InvalidOperationException(BuildCaptureStartupFailureMessage());
        }

        _maskWindowService.Start();
        _maskWindowService.RefreshNow();
    }

    private GameCaptureOptions BuildCaptureOptions()
    {
        var configuration = _configurationService.Current;
        var configuredCaptureMode = configuration.CaptureModeName;
        if (string.IsNullOrWhiteSpace(configuredCaptureMode) ||
            !_gameCaptureService.AvailableCaptureModes.Any(mode =>
                string.Equals(mode, configuredCaptureMode, StringComparison.OrdinalIgnoreCase)))
        {
            configuredCaptureMode = _gameCaptureService.AvailableCaptureModes.FirstOrDefault()
                ?? nameof(Fischless.GameCapture.CaptureModes.WindowsGraphicsCapture);
        }

        return new GameCaptureOptions
        {
            CaptureModeName = configuredCaptureMode,
            CaptureIntervalMs = Math.Clamp(configuration.CaptureIntervalMs <= 0 ? 50 : configuration.CaptureIntervalMs, 10, 2000),
            AutoFixWin11BitBlt = configuration.AutoFixWin11BitBlt
        };
    }

    private string BuildCaptureStartupFailureMessage()
    {
        var windowTitle = _gameCaptureService.TargetWindowTitle;
        return string.IsNullOrWhiteSpace(windowTitle)
            ? "未找到目标窗口。请先启动游戏，或在开始页面手动选择捕获窗口。"
            : $"未找到目标窗口“{windowTitle}”。请先启动游戏，或在开始页面手动选择捕获窗口。";
    }

    private string BuildTaskRuntimeSummary(AutoTaskConfig task)
    {
        ArgumentNullException.ThrowIfNull(task);

        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(task.Description))
        {
            parts.Add(task.Description);
        }

        if (task.ShowCollectionVariantConfiguration && !string.IsNullOrWhiteSpace(task.SelectedVariantOption?.DisplayName))
        {
            parts.Add($"{CollectionOptionLabel}: {task.SelectedVariantOption!.DisplayName}");
        }

        if (task.ShowBlackBorderVariantConfiguration)
        {
            if (!string.IsNullOrWhiteSpace(task.SelectedVariantOption?.DisplayName))
            {
                parts.Add($"{BlackBorderCategoryLabel}: {task.SelectedVariantOption.DisplayName}");
            }

            if (!string.IsNullOrWhiteSpace(task.SelectedMapOption?.DisplayName))
            {
                parts.Add($"{MapLabel}: {task.SelectedMapOption.DisplayName}");
            }
        }

        if (task.ShowScriptIdConfiguration && !string.IsNullOrWhiteSpace(task.ScriptId))
        {
            parts.Add($"{ScriptIdLabel}: {task.ScriptId.Trim()}");
        }

        if (task.ShowRaceConfiguration)
        {
            var target = task.RaceTargetWins > 0 ? task.RaceTargetWins.ToString() : "∞";
            parts.Add($"{RaceTargetWinsLabel}: {target}");
        }

        if (task.ShowLoopStageModeConfiguration && !string.IsNullOrWhiteSpace(task.SelectedLoopStageModeOption?.DisplayName))
        {
            parts.Add($"{LoopStageModeLabel}: {task.SelectedLoopStageModeOption.DisplayName}");
            if (string.Equals(
                    task.SelectedLoopStageModeOption.Code,
                    LoopStageRunMode.FreeplayUntilRound.ToString(),
                    StringComparison.OrdinalIgnoreCase))
            {
                parts.Add($"{ExitAfterRoundLabel}: {Math.Max(1, task.ExitAfterRound)}");
            }
        }

        if (task.ShowOdysseyScriptIdConfiguration)
        {
            var scriptIds = GetOdysseyScriptIds(task);
            if (scriptIds.Count > 0)
            {
                parts.Add($"{OdysseyScriptIdsLabel}: {string.Join(", ", scriptIds)}");
            }
        }

        return string.Join(" | ", parts);
    }

    private void UpdateRuntimeSummary(AutoTaskConfig task)
    {
        if (_runtimeViewModelsByTaskKey.TryGetValue(task.Key, out var runtimeViewModel))
        {
            runtimeViewModel.UpdateTaskMetadata(task.Title, BuildTaskRuntimeSummary(task));
        }
    }

    private void OnTaskRuntimeWindowClosed(object? sender, EventArgs e)
    {
        if (sender is not TaskRuntimeWindow window)
        {
            return;
        }

        window.Closed -= OnTaskRuntimeWindowClosed;

        var entry = _runtimeWindowsByTaskKey
            .FirstOrDefault(pair => ReferenceEquals(pair.Value, window));
        if (string.IsNullOrWhiteSpace(entry.Key))
        {
            return;
        }

        _runtimeWindowsByTaskKey.Remove(entry.Key);
        _runtimeViewModelsByTaskKey.Remove(entry.Key);
        NotifyTaskCommandsCanExecuteChanged();
    }

    private void OnTextEditorWindowClosed(object? sender, EventArgs e)
    {
        if (sender is not TextFileEditorWindow window)
        {
            return;
        }

        window.Closed -= OnTextEditorWindowClosed;

        var entry = _textEditorWindowsByKey
            .FirstOrDefault(pair => ReferenceEquals(pair.Value, window));
        if (string.IsNullOrWhiteSpace(entry.Key))
        {
            return;
        }

        _textEditorWindowsByKey.Remove(entry.Key);
    }

    private void OnCollectionScriptBindingWindowClosed(object? sender, EventArgs e)
    {
        if (sender is not CollectionScriptBindingWindow window)
        {
            return;
        }

        window.Closed -= OnCollectionScriptBindingWindowClosed;
        if (ReferenceEquals(_collectionScriptBindingWindow, window))
        {
            _collectionScriptBindingWindow = null;
        }
    }

    private void OnBlackBorderScriptBindingWindowClosed(object? sender, EventArgs e)
    {
        if (sender is not BlackBorderScriptBindingWindow window)
        {
            return;
        }

        window.Closed -= OnBlackBorderScriptBindingWindowClosed;
        if (ReferenceEquals(_blackBorderScriptBindingWindow, window))
        {
            _blackBorderScriptBindingWindow = null;
        }
    }

    private static AutoTaskKind ResolveTaskKind(string taskKey)
    {
        return taskKey?.Trim().ToLowerInvariant() switch
        {
            "collection" => AutoTaskKind.Collection,
            "goldballoon" => AutoTaskKind.GoldBalloon,
            "monkeyxp" => AutoTaskKind.MonkeyXp,
            "blackborder" => AutoTaskKind.BlackBorder,
            "loopstage" => AutoTaskKind.LoopStage,
            "odyssey" => AutoTaskKind.Odyssey,
            "race" => AutoTaskKind.Race,
            "custom" => AutoTaskKind.Custom,
            _ => throw new InvalidOperationException($"Unsupported auto task key '{taskKey}'.")
        };
    }

    private static IReadOnlyList<string> GetOdysseyScriptIds(AutoTaskConfig task)
    {
        return new[]
        {
            task.ScriptId?.Trim() ?? string.Empty,
            task.ScriptId2?.Trim() ?? string.Empty,
            task.ScriptId3?.Trim() ?? string.Empty,
            task.ScriptId4?.Trim() ?? string.Empty,
            task.ScriptId5?.Trim() ?? string.Empty
        }
        .Where(static scriptId => !string.IsNullOrWhiteSpace(scriptId))
        .ToList();
    }

    private static LanguageOption? SelectOption(IEnumerable<LanguageOption> options, string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return null;
        }

        return options.FirstOrDefault(option => string.Equals(option.Code, code, StringComparison.OrdinalIgnoreCase));
    }

    private static TEnum ParseEnumOrDefault<TEnum>(string? value, TEnum fallback)
        where TEnum : struct, Enum
    {
        return Enum.TryParse<TEnum>(value, ignoreCase: true, out var parsed) ? parsed : fallback;
    }

    private static BlackBorderMapCategory? TryMapExportTypeToCategory(BlackBorderSubscriptionExportType exportType)
    {
        return exportType switch
        {
            BlackBorderSubscriptionExportType.BeginnerMaps => BlackBorderMapCategory.Beginner,
            BlackBorderSubscriptionExportType.IntermediateMaps => BlackBorderMapCategory.Intermediate,
            BlackBorderSubscriptionExportType.AdvancedMaps => BlackBorderMapCategory.Advanced,
            BlackBorderSubscriptionExportType.ExpertMaps => BlackBorderMapCategory.Expert,
            _ => null
        };
    }

    private static IReadOnlyList<StageEntryTarget> BuildBlackBorderScopeTargets(
        BlackBorderMapCategory category,
        string? selectedMapCode)
    {
        var maps = selectedMapCode is not null &&
                   !string.Equals(selectedMapCode, AllMapsOptionCode, StringComparison.OrdinalIgnoreCase) &&
                   Enum.TryParse<GameMapType>(selectedMapCode, ignoreCase: true, out var selectedMap)
            ? GameElementCatalog.Maps.Where(map => map.Type == selectedMap)
            : BlackBorderTaskCatalog.GetMapsByCategory(category);

        return maps
            .SelectMany(
                map => BlackBorderTaskCatalog.Difficulties,
                (map, difficulty) => new { map.Type, Difficulty = difficulty })
            .SelectMany(
                item => BlackBorderTaskCatalog.GetModesForDifficulty(item.Difficulty),
                (item, mode) => new StageEntryTarget
                {
                    Map = item.Type,
                    Difficulty = item.Difficulty,
                    Mode = mode
                })
            .ToList();
    }

    private static string BuildBlackBorderScopeVariantKey(BlackBorderMapCategory category, string mapCode)
    {
        return $"category={category};map={mapCode}";
    }

    private static void RunOnUiThread(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
            return;
        }

        _ = dispatcher.InvokeAsync(action);
    }
}
