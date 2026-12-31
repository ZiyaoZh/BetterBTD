using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using System.IO;
using System.Text.Json;
using BetterBTD.Core.ScriptExecution.Humanization;
using BetterBTD.Models;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.GameElements;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Services.ChildSession;

namespace BetterBTD.Services.Settings;

public sealed class ConfigurationService : ObservableObject
{
    private static readonly Lazy<ConfigurationService> InstanceHolder = new(() => new ConfigurationService());

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _configFilePath;

    private ConfigurationService()
        : this(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "BetterBTD",
            "appsettings.json"))
    {
    }

    internal ConfigurationService(string configFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(configFilePath);
        _configFilePath = Path.GetFullPath(configFilePath);
        Directory.CreateDirectory(Path.GetDirectoryName(_configFilePath)!);

        Current = Load();
    }

    public static ConfigurationService Instance => InstanceHolder.Value;

    public AppConfiguration Current { get; }

    public bool ScriptOverlayEnabled
    {
        get => Current.ScriptOverlayEnabled;
        set
        {
            if (!ChildSessionRuntimeState.CanPersistSharedData || value == Current.ScriptOverlayEnabled) return;
            Current.ScriptOverlayEnabled = value;
            Save(Current);
            OnPropertyChanged();
        }
    }

    public ScriptExperienceMode ExperienceMode => ParseExperienceMode(Current.ScriptExperienceModeName);

    public event EventHandler<AppConfiguration>? ConfigurationSaved;

    public void Save(AppConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ChildSessionRuntimeState.EnsurePrimaryCanControl();

        if (!ChildSessionRuntimeState.CanPersistSharedData)
        {
            return;
        }

        Current.MaskWindowTargetTitle = configuration.MaskWindowTargetTitle;
        Current.CaptureModeName = configuration.CaptureModeName;
        Current.CaptureIntervalMs = Math.Clamp(configuration.CaptureIntervalMs, 10, 2000);
        Current.AutoFixWin11BitBlt = configuration.AutoFixWin11BitBlt;
        Current.RuntimeLoggingEnabled = configuration.RuntimeLoggingEnabled;
        Current.ErrorLogUploadEnabled = configuration.ErrorLogUploadEnabled;
        Current.LaunchGameWithCapturer = configuration.LaunchGameWithCapturer;
        Current.GameInstallPath = NormalizeGameInstallPath(configuration.GameInstallPath);
        Current.LanguageCode = configuration.LanguageCode;
        Current.ThemeMode = configuration.ThemeMode;
        Current.KeyboardMouseSimulationModeName = KeyboardMouseSimulationModeExtensions.Parse(configuration.KeyboardMouseSimulationModeName).ToConfigurationValue();
        Current.StartHotkey = configuration.StartHotkey;
        Current.StopHotkey = configuration.StopHotkey;
        Current.GameStartHotkey = configuration.GameStartHotkey;
        Current.GameStopHotkey = configuration.GameStopHotkey;
        Current.ScriptExecutionIntervalStrategyName = NormalizeScriptExecutionIntervalStrategyName(
            configuration.ScriptExecutionIntervalStrategyName);
        Current.ScriptExecutionCommonOperationIntervalMs = NormalizeScriptExecutionCommonOperationInterval(
            configuration.ScriptExecutionCommonOperationIntervalMs);
        Current.ScriptExecutionHumanizationProfileName = NormalizeScriptExecutionHumanizationProfileName(
            configuration.ScriptExecutionHumanizationProfileName);
        if (Current.ScriptOverlayEnabled != configuration.ScriptOverlayEnabled)
        {
            Current.ScriptOverlayEnabled = configuration.ScriptOverlayEnabled;
            OnPropertyChanged(nameof(ScriptOverlayEnabled));
        }
        Current.ScriptExperienceModeName = ParseExperienceMode(configuration.ScriptExperienceModeName).ToString();
        Current.AutoTaskMaxConsecutiveNavigationFailures = NormalizeAutoTaskNavigationFailureLimit(
            configuration.AutoTaskMaxConsecutiveNavigationFailures);
        Current.AutoTaskStuckUiTimeoutSeconds = NormalizeAutoTaskStuckTimeoutSeconds(
            configuration.AutoTaskStuckUiTimeoutSeconds);
        Current.AutoTaskPreScriptSettingsCheckEnabled = configuration.AutoTaskPreScriptSettingsCheckEnabled;
        Current.CollectionFeaturedInstaAutoSelectEnabled = configuration.CollectionFeaturedInstaAutoSelectEnabled;
        Current.CollectionFeaturedInstaPriority = NormalizeFeaturedInstaPriority(configuration.CollectionFeaturedInstaPriority);
        Current.KeyBindings = configuration.KeyBindings ?? Current.KeyBindings;
        Current.KeyBindings ??= new BetterBTD.Core.Config.KeyBindingsConfig();

        var json = JsonSerializer.Serialize(Current, JsonOptions);
        File.WriteAllText(_configFilePath, json);
        ConfigurationSaved?.Invoke(this, Current);
    }

    internal void SaveRobotTaskDefaults(string key, JsonElement options)
    {
        ChildSessionRuntimeState.EnsureSharedDataWritable();
        var previous = Current.RobotTaskDefaults;
        Current.RobotTaskDefaults = new(previous ?? []) { [key] = options.Clone() };
        try
        {
            Save(Current);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Current.RobotTaskDefaults = previous ?? [];
            throw;
        }
    }

    public ScriptExecutionWindowSettings GetScriptExecutionWindowSettings()
    {
        return new ScriptExecutionWindowSettings
        {
            IntervalStrategy = ResolveScriptExecutionIntervalStrategy(Current.ScriptExecutionIntervalStrategyName),
            CommonOperationIntervalMs = NormalizeScriptExecutionCommonOperationInterval(
                Current.ScriptExecutionCommonOperationIntervalMs),
            HumanizationProfile = ScriptHumanizationPolicy.ParseProfile(Current.ScriptExecutionHumanizationProfileName)
        };
    }

    public void SaveScriptExecutionWindowSettings(ScriptExecutionWindowSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        Current.ScriptExecutionIntervalStrategyName = settings.IntervalStrategy.ToString();
        Current.ScriptExecutionCommonOperationIntervalMs = NormalizeScriptExecutionCommonOperationInterval(
            settings.CommonOperationIntervalMs);
        Current.ScriptExecutionHumanizationProfileName = NormalizeScriptExecutionHumanizationProfileName(
            settings.HumanizationProfile.ToString());

        Save(Current);
    }

    public void SaveCollectionFeaturedInstaSettings(bool enabled, IEnumerable<MonkeyTowerType> priority)
    {
        ArgumentNullException.ThrowIfNull(priority);

        Current.CollectionFeaturedInstaAutoSelectEnabled = enabled;
        Current.CollectionFeaturedInstaPriority = NormalizeFeaturedInstaPriority(priority.Select(t => t.ToString()));
        Save(Current);
    }

    public AutoTaskExecutionOptions GetAutoTaskExecutionOptions()
    {
        return new AutoTaskExecutionOptions
        {
            MaxConsecutiveNavigationFailures = NormalizeAutoTaskNavigationFailureLimit(
                Current.AutoTaskMaxConsecutiveNavigationFailures),
            StuckUiTimeout = TimeSpan.FromSeconds(NormalizeAutoTaskStuckTimeoutSeconds(
                Current.AutoTaskStuckUiTimeoutSeconds)),
            EnablePreScriptSettingsCheck = Current.AutoTaskPreScriptSettingsCheckEnabled,
            ExperienceMode = ExperienceMode,
            ScriptHumanizationProfile = ScriptHumanizationPolicy.ParseProfile(
                Current.ScriptExecutionHumanizationProfileName),
        };
    }

    private AppConfiguration Load()
    {
        if (!File.Exists(_configFilePath))
        {
            return new AppConfiguration();
        }

        try
        {
            var json = File.ReadAllText(_configFilePath);
            var config = JsonSerializer.Deserialize<AppConfiguration>(json) ?? new AppConfiguration();
            config.KeyBindings ??= new BetterBTD.Core.Config.KeyBindingsConfig();
            config.CaptureModeName = string.IsNullOrWhiteSpace(config.CaptureModeName)
                ? nameof(Fischless.GameCapture.CaptureModes.WindowsGraphicsCapture)
                : config.CaptureModeName;
            config.CaptureIntervalMs = Math.Clamp(config.CaptureIntervalMs <= 0 ? 50 : config.CaptureIntervalMs, 10, 2000);
            config.GameInstallPath = NormalizeGameInstallPath(config.GameInstallPath);
            config.KeyboardMouseSimulationModeName =
                KeyboardMouseSimulationModeExtensions.Parse(config.KeyboardMouseSimulationModeName).ToConfigurationValue();
            config.ScriptExecutionIntervalStrategyName = NormalizeScriptExecutionIntervalStrategyName(
                config.ScriptExecutionIntervalStrategyName);
            config.ScriptExecutionCommonOperationIntervalMs = NormalizeScriptExecutionCommonOperationInterval(
                config.ScriptExecutionCommonOperationIntervalMs);
            config.ScriptExecutionHumanizationProfileName = NormalizeScriptExecutionHumanizationProfileName(
                config.ScriptExecutionHumanizationProfileName);
            config.ScriptExperienceModeName = ParseExperienceMode(config.ScriptExperienceModeName).ToString();
            config.AutoTaskMaxConsecutiveNavigationFailures = NormalizeAutoTaskNavigationFailureLimit(
                config.AutoTaskMaxConsecutiveNavigationFailures);
            config.AutoTaskStuckUiTimeoutSeconds = NormalizeAutoTaskStuckTimeoutSeconds(
                config.AutoTaskStuckUiTimeoutSeconds);
            config.CollectionFeaturedInstaPriority = NormalizeFeaturedInstaPriority(
                config.CollectionFeaturedInstaPriority);
            return config;
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            Debug.WriteLine($"Load configuration failed: {ex.Message}");
            return new AppConfiguration();
        }
    }

    private static string NormalizeScriptExecutionIntervalStrategyName(string? strategyName)
    {
        return ResolveScriptExecutionIntervalStrategy(strategyName).ToString();
    }

    private static ScriptExecutionOperationIntervalStrategy ResolveScriptExecutionIntervalStrategy(string? strategyName)
    {
        return Enum.TryParse<ScriptExecutionOperationIntervalStrategy>(
                strategyName,
                ignoreCase: true,
                out var strategy) &&
            Enum.IsDefined(strategy)
                ? strategy
                : ScriptExecutionOperationIntervalStrategy.InstructionCustom;
    }

    private static ScriptExperienceMode ParseExperienceMode(string? name) => name switch
    {
        nameof(ScriptExperienceMode.Collect) => ScriptExperienceMode.Collect,
        nameof(ScriptExperienceMode.Apply) => ScriptExperienceMode.Apply,
        _ => ScriptExperienceMode.Off
    };

    private static string NormalizeScriptExecutionHumanizationProfileName(string? profileName)
    {
        return ScriptHumanizationPolicy.ParseProfile(profileName).ToString();
    }

    private static int NormalizeScriptExecutionCommonOperationInterval(int intervalMs)
    {
        return Math.Clamp(intervalMs <= 0 ? 200 : intervalMs, 50, 1000);
    }

    internal static int NormalizeAutoTaskNavigationFailureLimit(int value)
    {
        return Math.Clamp(value <= 0 ? 5 : value, 1, 20);
    }

    internal static int NormalizeAutoTaskStuckTimeoutSeconds(int value)
    {
        return Math.Clamp(value <= 0 ? 10 : value, 1, 300);
    }

    private static string NormalizeGameInstallPath(string? installPath)
    {
        return installPath?.Trim() ?? string.Empty;
    }

    internal static List<string> NormalizeFeaturedInstaPriority(IEnumerable<string>? priority)
    {
        if (priority is null)
        {
            return [];
        }

        var normalized = new List<string>();
        var seen = new HashSet<MonkeyTowerType>();
        foreach (var raw in priority)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            if (Enum.TryParse<MonkeyTowerType>(raw.Trim(), ignoreCase: true, out var tower) &&
                Enum.IsDefined(tower) &&
                seen.Add(tower))
            {
                normalized.Add(tower.ToString());
            }
        }

        return normalized;
    }
}

