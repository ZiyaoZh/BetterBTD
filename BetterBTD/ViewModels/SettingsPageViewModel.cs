using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using BetterBTD.Core.ScriptExecution.Humanization;
using BetterBTD.Models;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Services;
using BetterBTD.Services.ChildSession;
using BetterBTD.Services.Diagnostics;
using BetterBTD.Services.Shared;
using BetterBTD.Services.Updates;
using BetterBTD.Views.Windows;

namespace BetterBTD.ViewModels;

public sealed class SettingsPageViewModel : ObservableObject, IDisposable
{
    private const int MaxRecentRuntimeLogs = 15;

    private readonly ConfigurationService _configurationService;
    private readonly LocalizationService _localizationService;
    private readonly ThemeService _themeService;
    private readonly ApplicationUpdateService _applicationUpdateService;
    private readonly RuntimeLogManagementService _runtimeLogManagementService;
    private readonly Func<AppDialogRequest, AppDialogResult> _showDialog;
    private bool _isRefreshingSelections;
    private bool _runtimeLoggingEnabled;
    private bool _errorLogUploadEnabled;
    private bool _isRuntimeLogsExpanded;
    private RuntimeLogOverview _runtimeLogOverview;
    private string _runtimeLogActionStatusText = string.Empty;

    private LanguageOption? _selectedUiLanguage;
    private ThemeOption? _selectedTheme;
    private ScriptExperienceOption? _selectedScriptExperienceOption;
    private ScriptExecutionHumanizationProfileItem? _selectedScriptHumanizationOption;
    private KeyboardMouseSimulationMode _selectedKeyboardMouseSimulationMode;
    private string _startHotkey = string.Empty;
    private string _stopHotkey = string.Empty;
    private string _gameStartHotkey = string.Empty;
    private string _gameStopHotkey = string.Empty;
    private string _updateStatusText = string.Empty;
    private int _autoTaskMaxConsecutiveNavigationFailures;
    private int _autoTaskStuckUiTimeoutSeconds;
    private bool _autoTaskPreScriptSettingsCheckEnabled;

    public SettingsPageViewModel()
        : this(
            ConfigurationService.Instance,
            LocalizationService.Instance,
            ThemeService.Instance,
            ApplicationUpdateService.Instance,
            RuntimeLogManagementService.Instance,
            AppDialogService.Instance.Show)
    {
    }

    internal SettingsPageViewModel(
        ConfigurationService configurationService,
        LocalizationService localizationService,
        ThemeService themeService,
        ApplicationUpdateService applicationUpdateService,
        RuntimeLogManagementService runtimeLogManagementService,
        Func<AppDialogRequest, AppDialogResult> showDialog)
    {
        _configurationService = configurationService ?? throw new ArgumentNullException(nameof(configurationService));
        _localizationService = localizationService ?? throw new ArgumentNullException(nameof(localizationService));
        _themeService = themeService ?? throw new ArgumentNullException(nameof(themeService));
        _applicationUpdateService = applicationUpdateService ?? throw new ArgumentNullException(nameof(applicationUpdateService));
        _runtimeLogManagementService = runtimeLogManagementService ?? throw new ArgumentNullException(nameof(runtimeLogManagementService));
        _showDialog = showDialog ?? throw new ArgumentNullException(nameof(showDialog));
        _runtimeLogOverview = new RuntimeLogOverview
        {
            RootDirectory = _runtimeLogManagementService.LogsRootDirectory
        };

        UiLanguageOptions = [];
        ThemeOptions = [];
        ScriptHumanizationOptions = [];
        RecentRuntimeLogs = [];

        OpenKeyBindingsWindowCommand = new RelayCommand(OpenKeyBindingsWindow);
        CheckUpdateCommand = new AsyncRelayCommand(CheckForUpdatesAsync);
        OpenAboutCommand = new RelayCommand(OpenAbout);
        RefreshRuntimeLogsCommand = new RelayCommand(RefreshRuntimeLogs);
        OpenRuntimeLogDirectoryCommand = new RelayCommand(OpenRuntimeLogDirectory);
        ClearRuntimeLogsCommand = new RelayCommand(ClearRuntimeLogs, () => HasRuntimeLogFiles);
        OpenRuntimeLogFileCommand = new RelayCommand<RuntimeLogListItem?>(OpenRuntimeLogFile);
        OpenRuntimeLogObservationCommand = new RelayCommand<RuntimeLogListItem?>(OpenRuntimeLogObservation);
        OpenRuntimeLogContainingFolderCommand = new RelayCommand<RuntimeLogListItem?>(OpenRuntimeLogContainingFolder);

        LoadFromConfiguration();
        RefreshOptionsAndSelections();
        RefreshRuntimeLogs();

        _localizationService.LanguageChanged += OnLanguageChanged;
    }

    public void Dispose()
    {
        _localizationService.LanguageChanged -= OnLanguageChanged;
    }

    public ObservableCollection<LanguageOption> UiLanguageOptions { get; }

    public ObservableCollection<ThemeOption> ThemeOptions { get; }

    public ObservableCollection<ScriptExecutionHumanizationProfileItem> ScriptHumanizationOptions { get; }

    public ObservableCollection<RuntimeLogListItem> RecentRuntimeLogs { get; }

    public bool CanEditSharedSettings => ChildSessionRuntimeState.CanPersistSharedData;

    public bool RuntimeLoggingEnabled
    {
        get => _runtimeLoggingEnabled;
        set
        {
            if (CanEditSharedSettings && SetProperty(ref _runtimeLoggingEnabled, value))
            {
                OnPropertyChanged(nameof(CanEditErrorLogUpload));
                OnPropertyChanged(nameof(ErrorLogUploadSubtitle));
                SaveCurrentConfiguration();
            }
        }
    }

    public bool ErrorLogUploadEnabled
    {
        get => _errorLogUploadEnabled;
        set
        {
            if (CanEditSharedSettings && SetProperty(ref _errorLogUploadEnabled, value))
            {
                SaveCurrentConfiguration();
            }
        }
    }

    public bool CanEditErrorLogUpload => CanEditSharedSettings && RuntimeLoggingEnabled;

    public bool IsRuntimeLogsExpanded
    {
        get => _isRuntimeLogsExpanded;
        set
        {
            if (SetProperty(ref _isRuntimeLogsExpanded, value) && value)
            {
                RefreshRuntimeLogs();
            }
        }
    }

    public bool HasRecentRuntimeLogs => RecentRuntimeLogs.Count > 0;

    public bool HasRuntimeLogFiles => _runtimeLogOverview.TotalFileCount > 0;

    public string RuntimeLogDirectoryPath => _runtimeLogOverview.RootDirectory;

    public string RuntimeLogDirectoryText => string.Format(
        CultureInfo.CurrentCulture,
        _localizationService.T("Settings.RuntimeLogs.DirectoryFormat"),
        _runtimeLogOverview.RootDirectory);

    public string RuntimeLogSummaryText => _runtimeLogOverview.TotalFileCount > 0
        ? string.Format(
            CultureInfo.CurrentCulture,
            _localizationService.T("Settings.RuntimeLogs.SummaryFormat"),
            _runtimeLogOverview.TotalFileCount,
            RuntimeLogManagementService.FormatByteSize(_runtimeLogOverview.TotalSizeBytes))
        : _localizationService.T("Settings.RuntimeLogs.SummaryEmpty");

    public string RuntimeLogActionStatusText
    {
        get => _runtimeLogActionStatusText;
        private set
        {
            if (SetProperty(ref _runtimeLogActionStatusText, value))
            {
                OnPropertyChanged(nameof(HasRuntimeLogActionStatusText));
            }
        }
    }

    public bool HasRuntimeLogActionStatusText => !string.IsNullOrWhiteSpace(RuntimeLogActionStatusText);

    public LanguageOption? SelectedUiLanguage
    {
        get => _selectedUiLanguage;
        set
        {
            if (!ChildSessionRuntimeState.CanPersistSharedData)
            {
                return;
            }

            if (!SetProperty(ref _selectedUiLanguage, value) || value is null || _isRefreshingSelections)
            {
                return;
            }

            UpdateUiLanguage();
            SaveCurrentConfiguration();
        }
    }

    public ThemeOption? SelectedTheme
    {
        get => _selectedTheme;
        set
        {
            if (!ChildSessionRuntimeState.CanPersistSharedData)
            {
                return;
            }

            if (!SetProperty(ref _selectedTheme, value) || value is null || _isRefreshingSelections)
            {
                return;
            }

            _themeService.ApplyTheme(value.Code);
            SaveCurrentConfiguration();
        }
    }

    public string StartHotkey
    {
        get => _startHotkey;
        set
        {
            if (!ChildSessionRuntimeState.CanPersistSharedData)
            {
                return;
            }

            if (SetProperty(ref _startHotkey, value))
            {
                SaveCurrentConfiguration();
            }
        }
    }

    public string StopHotkey
    {
        get => _stopHotkey;
        set
        {
            if (!ChildSessionRuntimeState.CanPersistSharedData)
            {
                return;
            }

            if (SetProperty(ref _stopHotkey, value))
            {
                SaveCurrentConfiguration();
            }
        }
    }

    public string GameStartHotkey
    {
        get => _gameStartHotkey;
        set
        {
            if (!ChildSessionRuntimeState.CanPersistSharedData)
            {
                return;
            }

            if (SetProperty(ref _gameStartHotkey, value))
            {
                SaveCurrentConfiguration();
            }
        }
    }

    public string GameStopHotkey
    {
        get => _gameStopHotkey;
        set
        {
            if (!ChildSessionRuntimeState.CanPersistSharedData)
            {
                return;
            }

            if (SetProperty(ref _gameStopHotkey, value))
            {
                SaveCurrentConfiguration();
            }
        }
    }

    public IRelayCommand OpenKeyBindingsWindowCommand { get; }

    public IAsyncRelayCommand CheckUpdateCommand { get; }

    public IRelayCommand OpenAboutCommand { get; }

    public IRelayCommand RefreshRuntimeLogsCommand { get; }

    public IRelayCommand OpenRuntimeLogDirectoryCommand { get; }

    public IRelayCommand ClearRuntimeLogsCommand { get; }

    public IRelayCommand<RuntimeLogListItem?> OpenRuntimeLogFileCommand { get; }

    public IRelayCommand<RuntimeLogListItem?> OpenRuntimeLogObservationCommand { get; }

    public IRelayCommand<RuntimeLogListItem?> OpenRuntimeLogContainingFolderCommand { get; }

    public string SoftwareSettingsTitle => _localizationService.T("Settings.Section.Software");
    public string GameSettingsTitle => _localizationService.T("Settings.Section.Game");
    public string AutoTaskSettingsTitle => _localizationService.T("Settings.Section.AutoTasks");
    public string HelpTitle => _localizationService.T("Settings.Section.Help");

    public string AutoTaskNavigationLimitsTitle => _localizationService.T("Settings.AutoTasks.NavigationLimits.Title");
    public string AutoTaskNavigationLimitsSubtitle => _localizationService.T("Settings.AutoTasks.NavigationLimits.Subtitle");
    public string AutoTaskNavigationFailureLimitTitle => _localizationService.T("Settings.AutoTasks.NavigationFailureLimit.Title");
    public string AutoTaskNavigationFailureLimitSubtitle => _localizationService.T("Settings.AutoTasks.NavigationFailureLimit.Subtitle");
    public string AutoTaskStuckTimeoutTitle => _localizationService.T("Settings.AutoTasks.StuckTimeout.Title");
    public string AutoTaskStuckTimeoutSubtitle => _localizationService.T("Settings.AutoTasks.StuckTimeout.Subtitle");
    public string AutoTaskPreScriptCheckTitle => _localizationService.T("Settings.AutoTasks.PreScriptCheck.Title");
    public string AutoTaskPreScriptCheckSubtitle => _localizationService.T("Settings.AutoTasks.PreScriptCheck.Subtitle");

    public int AutoTaskMaxConsecutiveNavigationFailures
    {
        get => _autoTaskMaxConsecutiveNavigationFailures;
        set
        {
            if (!ChildSessionRuntimeState.CanPersistSharedData)
            {
                return;
            }

            if (SetProperty(ref _autoTaskMaxConsecutiveNavigationFailures, value))
            {
                SaveCurrentConfiguration();
            }
        }
    }

    public int AutoTaskStuckUiTimeoutSeconds
    {
        get => _autoTaskStuckUiTimeoutSeconds;
        set
        {
            if (!ChildSessionRuntimeState.CanPersistSharedData)
            {
                return;
            }

            if (SetProperty(ref _autoTaskStuckUiTimeoutSeconds, value))
            {
                SaveCurrentConfiguration();
            }
        }
    }

    public bool AutoTaskPreScriptSettingsCheckEnabled
    {
        get => _autoTaskPreScriptSettingsCheckEnabled;
        set
        {
            if (CanEditSharedSettings && SetProperty(ref _autoTaskPreScriptSettingsCheckEnabled, value))
            {
                SaveCurrentConfiguration();
            }
        }
    }

    public string UiLanguageTitle => _localizationService.T("Settings.UiLanguage.Title");
    public string UiLanguageSubtitle => _localizationService.T("Settings.UiLanguage.Subtitle");

    public string ThemeTitle => _localizationService.T("Settings.Theme.Title");
    public string RuntimeLoggingTitle => _localizationService.T("Settings.RuntimeLogs.Title");
    public string RuntimeLoggingSubtitle => _localizationService.T("Settings.RuntimeLogs.Subtitle");
    public string ErrorLogUploadTitle => _localizationService.T("Settings.RuntimeLogs.Upload.Title");
    public string ErrorLogUploadSubtitle => _localizationService.T(
        RuntimeLoggingEnabled
            ? "Settings.RuntimeLogs.Upload.Subtitle"
            : "Settings.RuntimeLogs.Upload.SubtitleDisabled");
    public string OpenRuntimeLogFolderText => _localizationService.T("Settings.RuntimeLogs.OpenFolder");
    public string ClearRuntimeLogsText => _localizationService.T("Settings.RuntimeLogs.Clear");
    public string RefreshRuntimeLogsText => _localizationService.T("Settings.RuntimeLogs.Refresh");
    public string RecentRuntimeLogsTitle => _localizationService.T("Settings.RuntimeLogs.RecentTitle");
    public string RecentRuntimeLogsEmptyText => _localizationService.T("Settings.RuntimeLogs.RecentEmpty");
    public string ThemeSubtitle => _localizationService.T("Settings.Theme.Subtitle");

    public string KeyboardMouseSimulationTitle => _localizationService.T("Settings.InputSimulation.Title");
    public string KeyboardMouseSimulationSubtitle => _localizationService.T("Settings.InputSimulation.Subtitle");

    public ConfigurationService ScriptOptions => _configurationService;
    public string ScriptOverlayTitle => _localizationService.T("Settings.ScriptOverlay.Title");
    public string ScriptOverlaySubtitle => _localizationService.T("Settings.ScriptOverlay.Subtitle");
    public string ScriptExperienceTitle => _localizationService.T("Settings.Experience.Title");
    public string ScriptExperienceSubtitle => _localizationService.T("Settings.Experience.Subtitle");
    public ObservableCollection<ScriptExperienceOption> ScriptExperienceOptions { get; } = [];

    public ScriptExperienceOption? SelectedScriptExperienceOption
    {
        get => _selectedScriptExperienceOption;
        set
        {
            if (SetProperty(ref _selectedScriptExperienceOption, value) && !_isRefreshingSelections && value is not null)
            {
                SaveCurrentConfiguration();
            }
        }
    }

    public string ScriptHumanizationTitle => _localizationService.T("Settings.Humanization.Title");
    public string ScriptHumanizationSubtitle => _localizationService.T("Settings.Humanization.Subtitle");

    public ScriptExecutionHumanizationProfileItem? SelectedScriptHumanizationOption
    {
        get => _selectedScriptHumanizationOption;
        set
        {
            if (SetProperty(ref _selectedScriptHumanizationOption, value) && !_isRefreshingSelections && value is not null)
            {
                SaveCurrentConfiguration();
            }
        }
    }
    public string StandardKeyboardMouseSimulationTitle => _localizationService.T("Settings.InputSimulation.Standard.Title");
    public string StandardKeyboardMouseSimulationDescription => _localizationService.T("Settings.InputSimulation.Standard.Description");
    public string HardwareKeyboardMouseSimulationTitle => _localizationService.T("Settings.InputSimulation.Hardware.Title");
    public string HardwareKeyboardMouseSimulationDescription => _localizationService.T("Settings.InputSimulation.Hardware.Description");
    public string KeyboardMouseSimulationStatusText => BuildKeyboardMouseSimulationStatusText();

    public string KeyBindingsTitle => _localizationService.T("Settings.KeyBindings.Title");
    public string KeyBindingsSubtitle => _localizationService.T("Settings.KeyBindings.Subtitle");
    public string KeyBindingsBodyText => _localizationService.T("Settings.KeyBindings.Body");
    public string ConfigureText => _localizationService.T("Settings.Configure");

    public string StartPauseLabel => _localizationService.T("Settings.StartPause");
    public string StopLabel => _localizationService.T("Settings.Stop");
    public string HotkeyHint => _localizationService.T("Settings.HotkeyHint");

    public string CardUpdateTitle => _localizationService.T("Settings.Card.Update.Title");
    public string CardUpdateDescription => _localizationService.T("Settings.Card.Update.Description");
    public string CheckUpdateText => _localizationService.T("Settings.CheckUpdate");

    public string CardAboutTitle => _localizationService.T("Settings.Card.About.Title");
    public string CardAboutDescription => _localizationService.T("Settings.Card.About.Description");
    public string OpenText => _localizationService.T("Settings.Open");
    public string CurrentVersionText => $"Current version: {_applicationUpdateService.CurrentVersion}";
    public string UpdateStatusText
    {
        get => _updateStatusText;
        private set => SetProperty(ref _updateStatusText, value);
    }

    public string BetterBtdHotkeysTitle => _localizationService.T("Settings.HotkeyGroup.BetterBTD");
    public string GameHotkeysTitle => _localizationService.T("Settings.HotkeyGroup.Game");
    public string GameStartLabel => _localizationService.T("Settings.GameStart");
    public string GameStopLabel => _localizationService.T("Settings.GameStop");

    public bool IsStandardKeyboardMouseSimulationModeSelected
    {
        get => _selectedKeyboardMouseSimulationMode == KeyboardMouseSimulationMode.Standard;
        set
        {
            if (value && ChildSessionRuntimeState.CanPersistSharedData)
            {
                SetKeyboardMouseSimulationMode(KeyboardMouseSimulationMode.Standard);
            }
        }
    }

    public bool IsHardwareKeyboardMouseSimulationModeSelected
    {
        get => _selectedKeyboardMouseSimulationMode == KeyboardMouseSimulationMode.Hardware;
        set
        {
            if (value && ChildSessionRuntimeState.CanPersistSharedData)
            {
                SetKeyboardMouseSimulationMode(KeyboardMouseSimulationMode.Hardware);
            }
        }
    }

    private void UpdateUiLanguage()
    {
        if (SelectedUiLanguage is null)
        {
            return;
        }

        _localizationService.SetLanguage(SelectedUiLanguage.Code);
    }

    private void OpenKeyBindingsWindow()
    {
        var window = new KeyBindingsWindow
        {
            Owner = Application.Current?.MainWindow
        };

        window.ShowDialog();
    }

    private void SaveCurrentConfiguration()
    {
        if (_isRefreshingSelections || !ChildSessionRuntimeState.CanPersistSharedData)
        {
            return;
        }

        var current = _configurationService.Current;
        _configurationService.Save(new AppConfiguration
        {
            MaskWindowTargetTitle = current.MaskWindowTargetTitle,
            CaptureModeName = current.CaptureModeName,
            CaptureIntervalMs = current.CaptureIntervalMs,
            AutoFixWin11BitBlt = current.AutoFixWin11BitBlt,
            RuntimeLoggingEnabled = RuntimeLoggingEnabled,
            ErrorLogUploadEnabled = ErrorLogUploadEnabled,
            LaunchGameWithCapturer = current.LaunchGameWithCapturer,
            GameInstallPath = current.GameInstallPath,
            LanguageCode = SelectedUiLanguage?.Code ?? "zh-CN",
            ThemeMode = SelectedTheme?.Code ?? "Dark",
            KeyboardMouseSimulationModeName = _selectedKeyboardMouseSimulationMode.ToConfigurationValue(),
            StartHotkey = StartHotkey,
            StopHotkey = StopHotkey,
            GameStartHotkey = GameStartHotkey,
            GameStopHotkey = GameStopHotkey,
            ScriptExecutionIntervalStrategyName = current.ScriptExecutionIntervalStrategyName,
            ScriptExecutionCommonOperationIntervalMs = current.ScriptExecutionCommonOperationIntervalMs,
            ScriptOverlayEnabled = current.ScriptOverlayEnabled,
            ScriptExperienceModeName = (SelectedScriptExperienceOption?.Mode ?? _configurationService.ExperienceMode).ToString(),
            ScriptExecutionHumanizationProfileName =
                (SelectedScriptHumanizationOption?.Profile ?? ScriptHumanizationPolicy.ParseProfile(current.ScriptExecutionHumanizationProfileName)).ToString(),
            AutoTaskMaxConsecutiveNavigationFailures = AutoTaskMaxConsecutiveNavigationFailures,
            AutoTaskStuckUiTimeoutSeconds = AutoTaskStuckUiTimeoutSeconds,
            AutoTaskPreScriptSettingsCheckEnabled = AutoTaskPreScriptSettingsCheckEnabled,
            KeyBindings = current.KeyBindings
        });
    }

    private async Task CheckForUpdatesAsync()
    {
        try
        {
            UpdateStatusText = await _applicationUpdateService.CheckAndPromptForUpdateAsync(silentIfUpToDate: false);
        }
        catch (Exception ex)
        {
            UpdateStatusText = $"Unable to check for updates: {ex.Message}";
        }
    }

    private void OpenAbout()
    {
        _applicationUpdateService.OpenProjectHomePage();
    }

    private void LoadFromConfiguration()
    {
        var config = _configurationService.Current;
        _selectedKeyboardMouseSimulationMode = KeyboardMouseSimulationModeExtensions.Parse(config.KeyboardMouseSimulationModeName);
        _startHotkey = config.StartHotkey;
        _runtimeLoggingEnabled = config.RuntimeLoggingEnabled;
        _errorLogUploadEnabled = config.ErrorLogUploadEnabled;
        _stopHotkey = config.StopHotkey;
        _gameStartHotkey = config.GameStartHotkey;
        _gameStopHotkey = config.GameStopHotkey;
        _autoTaskMaxConsecutiveNavigationFailures = config.AutoTaskMaxConsecutiveNavigationFailures;
        _autoTaskStuckUiTimeoutSeconds = config.AutoTaskStuckUiTimeoutSeconds;
        _autoTaskPreScriptSettingsCheckEnabled = config.AutoTaskPreScriptSettingsCheckEnabled;
    }

    private void RefreshOptionsAndSelections()
    {
        _isRefreshingSelections = true;
        try
        {
            BuildOptions();
        }
        finally
        {
            _isRefreshingSelections = false;
        }
    }

    private void BuildOptions()
    {
        var uiCode = SelectedUiLanguage?.Code ?? _configurationService.Current.LanguageCode;
        var themeCode = SelectedTheme?.Code ?? _configurationService.Current.ThemeMode;
        var humanizationProfile = SelectedScriptHumanizationOption?.Profile ??
            ScriptHumanizationPolicy.ParseProfile(_configurationService.Current.ScriptExecutionHumanizationProfileName);

        UiLanguageOptions.Clear();
        UiLanguageOptions.Add(new LanguageOption { Code = "zh-CN", DisplayName = _localizationService.T("Settings.LanguageZh") });
        UiLanguageOptions.Add(new LanguageOption { Code = "en-US", DisplayName = _localizationService.T("Settings.LanguageEn") });

        ThemeOptions.Clear();
        ThemeOptions.Add(new ThemeOption { Code = "Dark", DisplayName = _localizationService.T("Settings.ThemeDark") });
        ThemeOptions.Add(new ThemeOption { Code = "Light", DisplayName = _localizationService.T("Settings.ThemeLight") });

        var experienceMode = _configurationService.ExperienceMode;
        ScriptExperienceOptions.Clear();
        foreach (var mode in Enum.GetValues<ScriptExperienceMode>())
        {
            ScriptExperienceOptions.Add(new ScriptExperienceOption(mode, _localizationService.T($"Settings.Experience.{mode}")));
        }

        SelectedScriptExperienceOption = ScriptExperienceOptions.First(option => option.Mode == experienceMode);

        ScriptHumanizationOptions.Clear();
        ScriptHumanizationOptions.Add(new ScriptExecutionHumanizationProfileItem
        {
            Profile = ScriptExecutionHumanizationProfile.Off,
            DisplayName = _localizationService.T("Settings.Humanization.Off")
        });
        ScriptHumanizationOptions.Add(new ScriptExecutionHumanizationProfileItem
        {
            Profile = ScriptExecutionHumanizationProfile.Subtle,
            DisplayName = _localizationService.T("Settings.Humanization.Subtle")
        });
        ScriptHumanizationOptions.Add(new ScriptExecutionHumanizationProfileItem
        {
            Profile = ScriptExecutionHumanizationProfile.Natural,
            DisplayName = _localizationService.T("Settings.Humanization.Natural")
        });

        SelectedUiLanguage = UiLanguageOptions.FirstOrDefault(x => x.Code == uiCode) ?? UiLanguageOptions.First();
        SelectedTheme = ThemeOptions.FirstOrDefault(x => x.Code == themeCode) ?? ThemeOptions.First();
        SelectedScriptHumanizationOption = ScriptHumanizationOptions.FirstOrDefault(x => x.Profile == humanizationProfile) ??
            ScriptHumanizationOptions.First();
    }

    private void RaiseLocalizedProperties()
    {
        OnPropertyChanged(nameof(SoftwareSettingsTitle));
        OnPropertyChanged(nameof(GameSettingsTitle));
        OnPropertyChanged(nameof(AutoTaskSettingsTitle));
        OnPropertyChanged(nameof(HelpTitle));
        OnPropertyChanged(nameof(AutoTaskNavigationLimitsTitle));
        OnPropertyChanged(nameof(AutoTaskNavigationLimitsSubtitle));
        OnPropertyChanged(nameof(AutoTaskNavigationFailureLimitTitle));
        OnPropertyChanged(nameof(AutoTaskNavigationFailureLimitSubtitle));
        OnPropertyChanged(nameof(AutoTaskStuckTimeoutTitle));
        OnPropertyChanged(nameof(AutoTaskStuckTimeoutSubtitle));
        OnPropertyChanged(nameof(AutoTaskPreScriptCheckTitle));
        OnPropertyChanged(nameof(AutoTaskPreScriptCheckSubtitle));
        OnPropertyChanged(nameof(UiLanguageTitle));
        OnPropertyChanged(nameof(UiLanguageSubtitle));
        OnPropertyChanged(nameof(ThemeTitle));
        OnPropertyChanged(nameof(RuntimeLoggingTitle));
        OnPropertyChanged(nameof(RuntimeLoggingSubtitle));
        OnPropertyChanged(nameof(ErrorLogUploadTitle));
        OnPropertyChanged(nameof(ErrorLogUploadSubtitle));
        OnPropertyChanged(nameof(OpenRuntimeLogFolderText));
        OnPropertyChanged(nameof(ClearRuntimeLogsText));
        OnPropertyChanged(nameof(RefreshRuntimeLogsText));
        OnPropertyChanged(nameof(RecentRuntimeLogsTitle));
        OnPropertyChanged(nameof(RecentRuntimeLogsEmptyText));
        OnPropertyChanged(nameof(RuntimeLogSummaryText));
        OnPropertyChanged(nameof(RuntimeLogDirectoryText));
        OnPropertyChanged(nameof(ThemeSubtitle));
        OnPropertyChanged(nameof(KeyboardMouseSimulationTitle));
        OnPropertyChanged(nameof(KeyboardMouseSimulationSubtitle));
        OnPropertyChanged(nameof(ScriptOverlayTitle));
        OnPropertyChanged(nameof(ScriptOverlaySubtitle));
        OnPropertyChanged(nameof(ScriptExperienceTitle));
        OnPropertyChanged(nameof(ScriptExperienceSubtitle));
        OnPropertyChanged(nameof(ScriptHumanizationTitle));
        OnPropertyChanged(nameof(ScriptHumanizationSubtitle));
        OnPropertyChanged(nameof(StandardKeyboardMouseSimulationTitle));
        OnPropertyChanged(nameof(StandardKeyboardMouseSimulationDescription));
        OnPropertyChanged(nameof(HardwareKeyboardMouseSimulationTitle));
        OnPropertyChanged(nameof(HardwareKeyboardMouseSimulationDescription));
        OnPropertyChanged(nameof(KeyboardMouseSimulationStatusText));
        OnPropertyChanged(nameof(KeyBindingsTitle));
        OnPropertyChanged(nameof(KeyBindingsSubtitle));
        OnPropertyChanged(nameof(KeyBindingsBodyText));
        OnPropertyChanged(nameof(ConfigureText));
        OnPropertyChanged(nameof(StartPauseLabel));
        OnPropertyChanged(nameof(StopLabel));
        OnPropertyChanged(nameof(HotkeyHint));
        OnPropertyChanged(nameof(CardUpdateTitle));
        OnPropertyChanged(nameof(CardUpdateDescription));
        OnPropertyChanged(nameof(CheckUpdateText));
        OnPropertyChanged(nameof(CardAboutTitle));
        OnPropertyChanged(nameof(CardAboutDescription));
        OnPropertyChanged(nameof(OpenText));
        OnPropertyChanged(nameof(CurrentVersionText));
        OnPropertyChanged(nameof(BetterBtdHotkeysTitle));
        OnPropertyChanged(nameof(GameHotkeysTitle));
        OnPropertyChanged(nameof(GameStartLabel));
        OnPropertyChanged(nameof(GameStopLabel));
    }

    private void SetKeyboardMouseSimulationMode(KeyboardMouseSimulationMode mode)
    {
        if (_selectedKeyboardMouseSimulationMode == mode)
        {
            return;
        }

        _selectedKeyboardMouseSimulationMode = mode;
        _configurationService.Current.KeyboardMouseSimulationModeName = mode.ToConfigurationValue();
        OnPropertyChanged(nameof(IsStandardKeyboardMouseSimulationModeSelected));
        OnPropertyChanged(nameof(IsHardwareKeyboardMouseSimulationModeSelected));
        OnPropertyChanged(nameof(KeyboardMouseSimulationStatusText));
        SaveCurrentConfiguration();
    }

    private string BuildKeyboardMouseSimulationStatusText()
    {
        var hardwareSimulationService = HardwareInputSimulationService.Instance;
        return _selectedKeyboardMouseSimulationMode switch
        {
            KeyboardMouseSimulationMode.Hardware when hardwareSimulationService.IsDriverInstalled =>
                _localizationService.T("Settings.InputSimulation.Hardware.Status.Available"),
            KeyboardMouseSimulationMode.Hardware =>
                _localizationService.T("Settings.InputSimulation.Hardware.Status.Unavailable"),
            _ => _localizationService.T("Settings.InputSimulation.Standard.Status")
        };
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        RefreshOptionsAndSelections();
        RebuildRuntimeLogPresentation();
        RaiseLocalizedProperties();
    }

    private void RefreshRuntimeLogs()
    {
        _runtimeLogOverview = _runtimeLogManagementService.GetOverview(MaxRecentRuntimeLogs);
        RebuildRuntimeLogPresentation();
    }

    private void RebuildRuntimeLogPresentation()
    {
        RecentRuntimeLogs.Clear();
        foreach (var entry in _runtimeLogOverview.RecentEntries)
        {
            RecentRuntimeLogs.Add(new RuntimeLogListItem(
                entry,
                GetRuntimeLogCategoryText(entry.Category),
                _localizationService.T("Settings.RuntimeLogs.HasObservationBadge"),
                _localizationService.T("Settings.RuntimeLogs.OpenFile"),
                _localizationService.T("Settings.RuntimeLogs.OpenObservation"),
                _localizationService.T("Settings.RuntimeLogs.OpenContainingFolder")));
        }

        OnPropertyChanged(nameof(HasRecentRuntimeLogs));
        OnPropertyChanged(nameof(HasRuntimeLogFiles));
        OnPropertyChanged(nameof(RuntimeLogDirectoryPath));
        OnPropertyChanged(nameof(RuntimeLogDirectoryText));
        OnPropertyChanged(nameof(RuntimeLogSummaryText));
        ClearRuntimeLogsCommand.NotifyCanExecuteChanged();
    }

    private void OpenRuntimeLogDirectory()
    {
        try
        {
            _runtimeLogManagementService.OpenLogsRootDirectory();
            RuntimeLogActionStatusText = string.Empty;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException)
        {
            RuntimeLogActionStatusText = string.Format(
                CultureInfo.CurrentCulture,
                _localizationService.T("Settings.RuntimeLogs.OpenFailed"),
                ex.Message);
        }
    }

    private void ClearRuntimeLogs()
    {
        RefreshRuntimeLogs();
        if (!HasRuntimeLogFiles)
        {
            RuntimeLogActionStatusText = _localizationService.T("Settings.RuntimeLogs.ClearResultNone");
            return;
        }

        var confirmation = _showDialog(new AppDialogRequest
        {
            Title = _localizationService.T("Settings.RuntimeLogs.ClearConfirmTitle"),
            Message = string.Format(
                CultureInfo.CurrentCulture,
                _localizationService.T("Settings.RuntimeLogs.ClearConfirmMessage"),
                _runtimeLogOverview.TotalFileCount,
                RuntimeLogManagementService.FormatByteSize(_runtimeLogOverview.TotalSizeBytes)),
            PrimaryButtonText = _localizationService.T("Settings.RuntimeLogs.ClearConfirmAction"),
            CloseButtonText = _localizationService.T("Settings.RuntimeLogs.Cancel")
        });

        if (confirmation != AppDialogResult.Primary)
        {
            return;
        }

        var result = _runtimeLogManagementService.ClearLogs();
        RefreshRuntimeLogs();

        if (result.DeletedFileCount == 0 && result.SkippedFileCount > 0)
        {
            RuntimeLogActionStatusText = string.Format(
                CultureInfo.CurrentCulture,
                _localizationService.T("Settings.RuntimeLogs.ClearResultAllSkipped"),
                result.SkippedFileCount);
            return;
        }

        if (result.DeletedFileCount == 0)
        {
            RuntimeLogActionStatusText = _localizationService.T("Settings.RuntimeLogs.ClearResultNone");
            return;
        }

        var freedSize = RuntimeLogManagementService.FormatByteSize(result.FreedBytes);
        RuntimeLogActionStatusText = result.SkippedFileCount > 0
            ? string.Format(
                CultureInfo.CurrentCulture,
                _localizationService.T("Settings.RuntimeLogs.ClearResultWithSkipped"),
                result.DeletedFileCount,
                freedSize,
                result.SkippedFileCount)
            : string.Format(
                CultureInfo.CurrentCulture,
                _localizationService.T("Settings.RuntimeLogs.ClearResult"),
                result.DeletedFileCount,
                freedSize);
    }

    private void OpenRuntimeLogFile(RuntimeLogListItem? item)
    {
        if (item is null)
        {
            return;
        }

        ExecuteLogOpenAction(() => _runtimeLogManagementService.TryOpenLogFile(item.Entry));
    }

    private void OpenRuntimeLogObservation(RuntimeLogListItem? item)
    {
        if (item is null)
        {
            return;
        }

        ExecuteLogOpenAction(() => _runtimeLogManagementService.TryOpenObservationImage(item.Entry));
    }

    private void OpenRuntimeLogContainingFolder(RuntimeLogListItem? item)
    {
        if (item is null)
        {
            return;
        }

        ExecuteLogOpenAction(() => _runtimeLogManagementService.TryOpenContainingFolder(item.Entry));
    }

    private void ExecuteLogOpenAction(Func<bool> action)
    {
        try
        {
            if (action())
            {
                RuntimeLogActionStatusText = string.Empty;
                return;
            }

            RefreshRuntimeLogs();
            RuntimeLogActionStatusText = _localizationService.T("Settings.RuntimeLogs.FileMissing");
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException)
        {
            RuntimeLogActionStatusText = string.Format(
                CultureInfo.CurrentCulture,
                _localizationService.T("Settings.RuntimeLogs.OpenFailed"),
                ex.Message);
        }
    }

    private string GetRuntimeLogCategoryText(RuntimeLogCategory category) => category switch
    {
        RuntimeLogCategory.AutoTaskError => _localizationService.T("Settings.RuntimeLogs.Category.AutoTaskError"),
        RuntimeLogCategory.ScriptError => _localizationService.T("Settings.RuntimeLogs.Category.ScriptError"),
        RuntimeLogCategory.ScriptExecution => _localizationService.T("Settings.RuntimeLogs.Category.ScriptExecution"),
        RuntimeLogCategory.Capture => _localizationService.T("Settings.RuntimeLogs.Category.Capture"),
        _ => _localizationService.T("Settings.RuntimeLogs.Category.Other")
    };
}

public sealed record ScriptExperienceOption(ScriptExperienceMode Mode, string DisplayName);

public sealed class RuntimeLogListItem
{
    public RuntimeLogListItem(
        RuntimeLogEntry entry,
        string categoryText,
        string observationBadgeText,
        string openLogFileText,
        string openObservationText,
        string openContainingFolderText)
    {
        Entry = entry ?? throw new ArgumentNullException(nameof(entry));
        CategoryText = categoryText;
        ObservationBadgeText = observationBadgeText;
        OpenLogFileText = openLogFileText;
        OpenObservationText = openObservationText;
        OpenContainingFolderText = openContainingFolderText;
    }

    public RuntimeLogEntry Entry { get; }

    public string CategoryText { get; }

    public string DisplayName => Entry.DisplayName;

    public string TimestampText => Entry.Timestamp.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    public string SizeText => RuntimeLogManagementService.FormatByteSize(Entry.SizeBytes);

    public bool HasObservationImage => Entry.HasObservationImage;

    public string ObservationBadgeText { get; }

    public string OpenLogFileText { get; }

    public string OpenObservationText { get; }

    public string OpenContainingFolderText { get; }

    public string FullPathToolTip => Entry.IsArtifactDirectory ? Entry.DirectoryPath : Entry.PrimaryFilePath;
}
