using System.Text.Json;
using BetterBTD.Core.AutoTasks.Runtime;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.MyScripts;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Services.Tasks.AutoTasks;

namespace BetterBTD.Core.AutoTasks.Strategies;

public sealed class RaceAutoTaskStrategy : IAutoTaskStrategy
{
    public AutoTaskKind Kind => AutoTaskKind.Race;

    // The registry reuses strategies across runs. Keep all attempt state on the current request.
    internal sealed class RaceRun
    {
        public RaceRunStats Stats { get; set; } = new();
        public bool Linked { get; set; }
        public bool Started { get; set; }
        public bool Recovering { get; set; }
        public int ConsecutiveErrors { get; set; }
        public DateTimeOffset? MissingEventSince { get; set; }
    }

    internal static RaceRun GetRun(AutoTaskRuntimeState state)
    {
        if (!state.TryGetProperty<RaceRun>("Race.Run", out var run))
        {
            run = new RaceRun { Stats = new RaceRunStats { TargetWins = state.Request.RaceTargetWins } };
            state.SetProperty("Race.Run", run);
        }
        return run;
    }

    internal static bool ObserveBattle(AutoTaskRuntimeState state, GameUiSnapshot snapshot)
    {
        if (snapshot.Vision is not { Status: "recognized", PageId: "battle", PopupId: null } vision ||
            !GameUiActionExecutor.IsFrameAfterLastInput(state, snapshot))
            return false;

        var run = GetRun(state);
        if (state.TryGetProperty<bool>(RaceAutoTaskStateKeys.EntryPending, out var entered) && entered)
        {
            state.RemoveProperty(RaceAutoTaskStateKeys.EntryPending);
            run.Linked = true;
            run.Recovering = false;
        }
        // nextRound can disappear while greyed out. Keep the evidence for this battle only.
        if (!run.Recovering && vision.Controls.Any(c => c.Id == "nextRound"))
            run.Linked = true;
        return run.Linked && !run.Recovering;
    }

    public Task<AutoTaskDecision> DecideNextAsync(AutoTaskRuntimeState state, GameUiSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Decide(state, snapshot));
    }

    private static AutoTaskDecision Decide(AutoTaskRuntimeState state, GameUiSnapshot snapshot)
    {
        state.RemoveProperty(RaceAutoTaskStateKeys.NavigationAction);
        if (string.IsNullOrWhiteSpace(state.Request.PreferredScriptPath))
            return AutoTaskDecision.Fail("Race script is not configured.",
                messageKey: "Error.AutoTask.Race.ScriptNotConfigured");
        if (snapshot.Vision is not { Status: "recognized" } vision ||
            !GameUiActionExecutor.IsFrameAfterLastInput(state, snapshot))
            return AutoTaskDecision.Wait("Waiting for a fresh race observation.", 100);

        var run = GetRun(state);
        bool CanClick(string id) => vision.Controls.Any(c => c.Id == id && c.CanClick);
        string? Value(string id) => vision.Controls.FirstOrDefault(c => c.Id == id)?.Value is
            { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

        AutoTaskDecision Navigate(string action)
        {
            state.SetProperty(RaceAutoTaskStateKeys.NavigationAction, action);
            return AutoTaskDecision.Navigate($"Race navigation: {action}.");
        }

        void EndAttempt()
        {
            run.Started = false;
            run.Linked = false;
            run.Recovering = false;
            state.ClearPendingScriptOutcome();
            state.ClearActiveScript();
            state.RecordStageFailure();
        }

        if (vision.PageId != "home" || vision.PopupId != null)
            run.MissingEventSince = null;
        if (vision.PopupId == "monkey_money_insufficient")
            return AutoTaskDecision.Fail("Insufficient Monkey Money for another race.",
                messageKey: "Error.AutoTask.Race.InsufficientFunds");
        if (vision is { PageId: "defeat" or "victory", PopupId: "race_retry_confirm" })
            return Navigate("confirm");
        if (vision.PopupId == "race_intro")
            return Navigate("dismiss");
        if (snapshot.State == GameUiStateId.NetworkUnavailableDialog && CanClick("retry"))
            return Navigate("retry");
        if (vision.PopupId != null)
        {
            if (snapshot.State is GameUiStateId.StageHint or GameUiStateId.LevelUp or GameUiStateId.InstaMonkeyReward ||
                vision.PopupId is "exit_game_confirm" or "freeplay_intro" or "battle_map_confirm" or
                    "map_locked_notice" or "overwrite_save" or "restart" or "continue_confirm")
                return Navigate("backToHome");
            return AutoTaskDecision.Wait("Waiting for an identified race dialog.", 200);
        }

        if (vision.PageId == "loading")
            return AutoTaskDecision.Wait("Waiting for the race to load.", 100, AutoTaskPhase.WaitingForLevelLoad);

        if (vision.PageId is "victory" or "defeat")
        {
            var won = vision.PageId == "victory";
            if (run.Started && run.Linked)
            {
                run.ConsecutiveErrors = 0;
                run.Stats = won
                    ? run.Stats with { Wins = run.Stats.Wins + 1, LastTime = Value("raceTime"),
                        BestTime = Value("bestTime") ?? run.Stats.BestTime }
                    : run.Stats with { Losses = run.Stats.Losses + 1 };
            }
            EndAttempt();
            run.Stats = run.Stats with { RetryStatus = Value("retryRace") };
            if (run.Stats.TargetWins > 0 && run.Stats.Wins >= run.Stats.TargetWins)
                return AutoTaskDecision.Complete("Race win target reached.");
            return Navigate(CanClick("retryRace") ? "retryRace" : "home");
        }

        if (vision.PageId is "home" or "event_race")
        {
            EndAttempt();
            if (vision.PageId == "event_race")
            {
                run.Stats = run.Stats with { EntryStatus = Value("entryStatus"), RetryStatus = null };
                return Navigate("start");
            }
            state.RemoveProperty(RaceAutoTaskStateKeys.EntryPending);
            if (CanClick("race"))
            {
                run.MissingEventSince = null;
                return Navigate("race");
            }
            run.MissingEventSince ??= snapshot.CapturedAt;
            return snapshot.CapturedAt - run.MissingEventSince >= TimeSpan.FromSeconds(2)
                ? AutoTaskDecision.Fail("Race event unavailable.", messageKey: "Error.AutoTask.Race.EventUnavailable")
                : AutoTaskDecision.Wait("Waiting for the race event icon.", 200);
        }

        if (vision.PageId == "pause")
        {
            if (run.Started && !run.Recovering)
                return Navigate("resume");
            run.Stats = run.Stats with { RetryStatus = Value("retryRace") };
            return Navigate(CanClick("retryRace") ? "retryRace" : "home");
        }

        if (vision.PageId != "battle")
        {
            if (vision.PageId != "reward")
            {
                EndAttempt();
                state.RemoveProperty(RaceAutoTaskStateKeys.EntryPending);
            }
            return Navigate("backToHome");
        }

        if (!ObserveBattle(state, snapshot))
            return Navigate("pause");

        if (state.HasPendingScriptOutcome && state.LastScriptExecutionResult?.Status == ScriptExecutionStatus.Failed)
        {
            if (++run.ConsecutiveErrors >= 3)
                return AutoTaskDecision.Fail("Three consecutive race script failures.",
                    messageKey: "Error.AutoTask.Race.ScriptFailures");
            EndAttempt();
            run.Recovering = true;
            return Navigate("pause");
        }

        if (run.Started)
            return AutoTaskDecision.Wait("Waiting for race results.", 200, AutoTaskPhase.SettlingResult);

        run.Started = true;
        run.Stats = run.Stats with { Attempts = run.Stats.Attempts + 1 };
        return AutoTaskDecision.StartScript(new AutoTaskScriptQuery
        {
            Kind = AutoTaskKind.Race,
            StageTarget = state.Request.StageTarget,
            PreferredFilePath = state.Request.PreferredScriptPath,
            SlotId = ManagedScriptSlotIdFactory.CreateRaceCurrentSlotId(),
            RequiredTags = ["race"],
            Description = "Resolve the selected race script."
        }, "Start the race script.");
    }
}
