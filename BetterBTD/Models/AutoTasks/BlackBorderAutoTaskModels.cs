using BetterBTD.Models.GameElements;
using BetterBTD.Models.MyScripts;

namespace BetterBTD.Models.AutoTasks;

public enum BlackBorderAutoTaskScriptRunState
{
    NotStarted,
    Running,
    FinishedCurrentStage
}

internal sealed class BlackBorderScan
{
    public required BlackBorderMapCategory Category { get; init; }
    public required HashSet<GameMapType> Remaining { get; init; }
    public Dictionary<string, string>? Bindings { get; set; }
    public HashSet<string> MissingScripts { get; } = [];
    public HashSet<string> LockedModes { get; } = [];
    public HashSet<GameMapType> LockedMaps { get; } = [];
    public Dictionary<string, int> Attempts { get; } = [];
    public HashSet<string> Unconfirmed { get; } = [];
    public HashSet<string> Pages { get; } = [];
    public string? LastPage { get; set; }
    public string? Observation { get; set; }
    public long Sequence { get; set; }
    public StageEntryTarget? Verify { get; set; }
    public string? Action { get; set; }
    public int Confirmed { get; set; }
    public int Progress { get; set; }
}

public sealed class BlackBorderAutoTaskScriptContext
{
    public required BlackBorderMapCategory Category { get; init; }

    public required StageEntryTarget Target { get; init; }

    public required HeroType Hero { get; init; }

    public required string FilePath { get; init; }
}

public static class BlackBorderAutoTaskStateKeys
{
    public const string Scan = "BlackBorder.Scan";
    public const string ResolvedScriptContext = "BlackBorder.ResolvedScriptContext";
    public const string HeroSelected = "BlackBorder.HeroSelected";
    public const string ScriptRunState = "BlackBorder.ScriptRunState";
}
