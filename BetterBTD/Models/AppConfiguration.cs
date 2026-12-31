using BetterBTD.Core.Config;
using BetterBTD.Models.ScriptExecution;

namespace BetterBTD.Models;

public sealed class AppConfiguration
{
    public string MaskWindowTargetTitle { get; set; } = "BloonsTD6";

    public string CaptureModeName { get; set; } = "WindowsGraphicsCapture";

    public int CaptureIntervalMs { get; set; } = 50;

    public bool RuntimeLoggingEnabled { get; set; } = true;

    public bool ErrorLogUploadEnabled { get; set; } = true;

    public bool AutoFixWin11BitBlt { get; set; }

    public bool LaunchGameWithCapturer { get; set; }

    public string GameInstallPath { get; set; } = string.Empty;

    public string LanguageCode { get; set; } = "zh-CN";

    public string ThemeMode { get; set; } = "Dark";

    public string KeyboardMouseSimulationModeName { get; set; } = KeyboardMouseSimulationModeExtensions.StandardConfigurationValue;

    public string StartHotkey { get; set; } = "F1";

    public string StopHotkey { get; set; } = "F2";

    public string GameStartHotkey { get; set; } = "F5";

    public string GameStopHotkey { get; set; } = "F6";

    public string ScriptExecutionIntervalStrategyName { get; set; } =
        nameof(ScriptExecutionOperationIntervalStrategy.InstructionCustom);

    public int ScriptExecutionCommonOperationIntervalMs { get; set; } = 200;

    public bool ScriptOverlayEnabled { get; set; }

    public string ScriptExperienceModeName { get; set; } = nameof(ScriptExperienceMode.Off);

    public string ScriptExecutionHumanizationProfileName { get; set; } =
        nameof(ScriptExecutionHumanizationProfile.Natural);

    public Dictionary<string, System.Text.Json.JsonElement> RobotTaskDefaults { get; set; } = [];

    public int AutoTaskMaxConsecutiveNavigationFailures { get; set; } = 5;

    public int AutoTaskStuckUiTimeoutSeconds { get; set; } = 10;

    public bool AutoTaskPreScriptSettingsCheckEnabled { get; set; } = true;

    public bool CollectionFeaturedInstaAutoSelectEnabled { get; set; }

    public List<string> CollectionFeaturedInstaPriority { get; set; } = [];

    public KeyBindingsConfig KeyBindings { get; set; } = new();
}
