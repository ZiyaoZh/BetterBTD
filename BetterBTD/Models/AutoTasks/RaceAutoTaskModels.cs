namespace BetterBTD.Models.AutoTasks;

public sealed record RaceRunStats
{
    public int TargetWins { get; init; }
    public int Attempts { get; init; }
    public int Wins { get; init; }
    public int Losses { get; init; }
    public string? LastTime { get; init; }
    public string? BestTime { get; init; }
    public string? EntryStatus { get; init; }
    public string? RetryStatus { get; init; }
}

public static class RaceAutoTaskStateKeys
{
    public const string NavigationAction = "Race.NavigationAction";
    public const string EntryPending = "Race.EntryPending";
}
