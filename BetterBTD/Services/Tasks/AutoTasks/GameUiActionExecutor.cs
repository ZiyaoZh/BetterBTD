using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Btd6.AutoVision;
using BetterBTD.Core.AutoTasks.Runtime;
using BetterBTD.Core.AutoTasks.Strategies;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.GameElements;
using BetterBTD.Services.Settings;
using BetterBTD.Services.Tasks.Input;
using Point = System.Windows.Point;

namespace BetterBTD.Services.Tasks.AutoTasks;

public sealed class GameUiActionExecutor : IGameUiActionExecutor
{
    private readonly ScriptInputSimulationService _input;
    private readonly Func<(bool Enabled, IReadOnlyList<string>? Priority)> _featuredInstaConfigProvider;
    internal const string ResumeUnexpectedPauseKey = "Vision.ResumeUnexpectedPause";
    internal const string BattleOwnershipKey = "Vision.BattleOwnership";
    private const string StartedModeKey = "Vision.StartedMode";
    private const string LastInputKey = "Vision.LastInput";
    private const string RacePaymentKey = "Vision.RacePayment";
    private const string CollectionFeaturedWaitSinceKey = "Vision.CollectionFeaturedWaitSince";
    private static readonly TimeSpan FeaturedInstaStabilizeTimeout = TimeSpan.FromMilliseconds(2500);
    private const int ExpectedFeaturedInstaSlotCount = 4;
    private const string RouteKey = "Vision.BattleRoute";
    private const string HeroScrollKey = "Vision.HeroScroll";
    private const int FullHeroCardHeight = 168;

    private sealed record LastInput(long Sequence, DateTimeOffset At, string Screen, string State, string Target, int Attempts);
    private sealed record StageEntry(Target Target, long Sequence, DateTimeOffset AppliedAt);
    private sealed record BattleRoute(GameMapType Map, StageDifficulty Difficulty, StageMode Mode, VisionNavigator Planner);
    private sealed record Target(GameMapType Map, StageDifficulty Difficulty, StageMode Mode, HeroType Hero, string HeroKey);

    internal GameUiActionExecutor(
        ScriptInputSimulationService input,
        Func<(bool Enabled, IReadOnlyList<string>? Priority)>? featuredInstaConfigProvider = null)
    {
        _input = input;
        _featuredInstaConfigProvider = featuredInstaConfigProvider ?? (() => (false, null));
    }

    public static GameUiActionExecutor Instance { get; } = new(
        ScriptInputSimulationService.Instance,
        () => (ConfigurationService.Instance.Current.CollectionFeaturedInstaAutoSelectEnabled,
            ConfigurationService.Instance.Current.CollectionFeaturedInstaPriority));

    internal static bool SupportsStageNavigation(AutoTaskKind kind) =>
        kind is AutoTaskKind.Collection or AutoTaskKind.MonkeyXp or AutoTaskKind.LoopStage or AutoTaskKind.BlackBorder or AutoTaskKind.GoldBalloon;

    internal static bool IsSharedDismissiblePopup(GameUiSnapshot snapshot) =>
        snapshot.Vision is { Status: "recognized", PopupId: "race_results" or "boss_rush_results" or "boss_results" or "dlc_offer" or "network_error" };

    internal static bool IsBattleIntro(GameUiSnapshot snapshot) =>
        snapshot.State == GameUiStateId.StageHint &&
        snapshot.Vision is { Status: "recognized", PageId: "battle" };

    internal static bool IsBattleLevelUp(GameUiSnapshot snapshot) =>
        snapshot.Vision is { Status: "recognized", PageId: "battle", PopupId: "player_level_up" or "monkey_unlock" or "hero_unlock" };

    internal static bool IsFrameAfterLastInput(AutoTaskRuntimeState state, GameUiSnapshot snapshot) =>
        !state.TryGetProperty<LastInput>(LastInputKey, out var last) ||
        (snapshot.SourceFrameSequence > last.Sequence && snapshot.CapturedAt > last.At);

    public Task<GameUiActionExecutionResult> ExecuteAsync(AutoTaskRuntimeState state,
        GameUiSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Execute(state, snapshot));
    }

    private GameUiActionExecutionResult Execute(AutoTaskRuntimeState state, GameUiSnapshot snapshot)
    {
        if (snapshot.SourceFrameSequence <= 0 || snapshot.State is GameUiStateId.Unknown or GameUiStateId.Loading ||
            snapshot.Vision is not { Status: "recognized" } vision)
            return Wait("Waiting for a stable AutoVision page.");

        var screen = $"{vision.PageId}/{vision.PopupId}";
        if (!IsFrameAfterLastInput(state, snapshot))
            return Wait("Waiting for a game frame captured after input.");

        var isRace = state.Request.Kind == AutoTaskKind.Race;
        if (!isRace && !SupportsStageNavigation(state.Request.Kind))
            return Fail($"AutoVision navigation is unavailable for {state.Request.Kind}.");

        LastInput? last = state.TryGetProperty<LastInput>(LastInputKey, out var previous) ? previous : null;
        if (isRace && (!state.TryGetProperty<bool>(RaceAutoTaskStateKeys.EntryPending, out var pending) || !pending))
        {
            // A new race may end on the same screen with no navigation inputs between races.
            state.RemoveProperty(RacePaymentKey);
            if (last?.Target is "retryRace" or "confirm") last = null;
        }
        var sharedPopup = IsSharedDismissiblePopup(snapshot);
        if (sharedPopup) screen = $"/{vision.PopupId}";
        var target = ResolveTarget(state);
        VisionControl? Find(string id) => vision.Controls.FirstOrDefault(c => c.Id == id);
        var signature = sharedPopup ? screen : vision.PageId switch
        {
            "maps" => GoldBalloonFilterAttempt.CardSignature(vision) + "/" + snapshot.State,
            "heroes" => string.Join("|", vision.Controls.Select(c => $"{c.Id}.{c.InstanceId}.{c.Value}.{c.Bounds.Y}")),
            "collection_event" => string.Join("|", vision.Controls.Select(c => $"{c.Id}.{c.InstanceId}.{c.Value}")),
            _ => screen
        };

        GameUiActionExecutionResult Apply(VisionControl? control, string id, Action? applied = null, int scroll = 0)
        {
            if (control is null) return Wait($"Waiting for {screen} control {id}.");
            if (control.Availability == "locked") return Fail($"{screen} control {id} is locked.");
            if ((scroll == 0 && !control.CanClick) || control.Bounds.Width <= 0 || control.Bounds.Height <= 0)
                return Wait($"Waiting for available {screen} control {id}.");
            if (last is not null && last.Screen == screen && last.Target == id && last.State == signature)
            {
                if (snapshot.CapturedAt - last.At < TimeSpan.FromSeconds(2))
                    return Wait($"Waiting for the result of {screen} action {id}.");
                if (last.Attempts >= 3)
                    return Fail($"{screen} did not respond to {id} after three attempts.");
            }
            int attempts = last?.Screen == screen && last.Target == id && last.State == signature
                ? last.Attempts + 1 : 1;

            var bounds = control.Bounds;
            var point = new Point(bounds.X + bounds.Width / 2d, bounds.Y + bounds.Height / 2d);
            _input.PrepareTargetWindowForInput();
            state.NavigationTargetSelected?.Invoke(snapshot, control);
            if (scroll == 0) _input.ClickMouseAtScriptCoordinate(point);
            else
            {
                _input.MoveMouseToScriptCoordinate(point);
                _input.ScrollMouseWheelVertical(scroll);
            }

            state.SetProperty(LastInputKey, new LastInput(snapshot.SourceFrameSequence, DateTimeOffset.UtcNow, screen, signature, id, attempts));
            applied?.Invoke();
            var goal = target is null ? state.Request.Kind.ToString() : $"{state.Request.Kind} {target.Map}/{target.Difficulty}/{target.Mode}";
            var controlName = control.InstanceId is null ? control.Id : $"{control.Id}[{control.InstanceId}]";
            return Wait($"{goal} ({state.Phase}) applied {screen} {controlName} from frame {snapshot.SourceFrameSequence}. Waiting for confirmation.");
        }

        GameUiActionExecutionResult Click(string id, Action? applied = null) => Apply(Find(id), id, applied);

        if (sharedPopup) return Click("dismiss");

        state.TryGetProperty<string>(RaceAutoTaskStateKeys.NavigationAction, out var raceAction);
        if (GameUiStateService.IsBattleMapConfirmation(vision))
        {
            if (GetBattleOwnershipState(state) == StageBattleOwnershipState.ExitingUnlinked ||
                (isRace && raceAction == "backToHome"))
                return Click(Find("cancel")?.CanClick == true ? "cancel" : "dismiss");
            return Wait("Waiting for the script to handle the map interaction.");
        }

        void MarkRaceEntry() => state.SetProperty(RaceAutoTaskStateKeys.EntryPending, true);
        GameUiActionExecutionResult EnterPaidRace(string id)
        {
            // A paid retry may still open a separate confirmation. Never repeat either
            // payment input while waiting for the next battle, even across reward popups.
            if (state.TryGetProperty<string>(RacePaymentKey, out var sent) && (id == sent || sent == "confirm"))
                return Wait("Waiting for the paid race entry to finish.");
            return Click(id, () =>
            {
                state.SetProperty(RacePaymentKey, id);
                MarkRaceEntry();
            });
        }

        if (isRace && snapshot.State == GameUiStateId.NetworkUnavailableDialog && raceAction == "retry")
            return Click("retry");

        if (vision.PopupId is { } popup)
        {
            if (vision.PageId is null) return Wait($"Waiting for the host page of {popup}.");
            if (popup == "race_intro" && vision.PageId == "battle")
            {
                if (isRace) return Click("dismiss", MarkRaceEntry);
                ResetBattleOwnership(state);
                SetBattleOwnershipState(state, StageBattleOwnershipState.ExitingUnlinked);
                return Click("dismiss");
            }
            return popup switch
            {
                "freeplay_intro" or "insufficient_xp" => Click("dismiss"),
                "hero_unlock" or "battle_tutorial" or "coop_intro" => Click("dismiss"),
                "golden_bloon_intro" or "monkey_teams_intro" or "deflation_intro" or "impoppable_intro" or "half_cash_intro" or "chimps_intro" or "sandbox_intro" => Click("dismiss"),
                "apopalypse_intro" => Click("start"),
                "race_retry_confirm" when isRace && raceAction == "confirm" && vision.PageId is "defeat" or "victory" =>
                    EnterPaidRace("confirm"),
                "map_locked_notice" when isRace || state.Request.Kind is AutoTaskKind.BlackBorder or AutoTaskKind.MonkeyXp => Click("dismiss"),
                "player_level_up" => Click("advance"),
                "monkey_unlock" => Click("unlock"),
                "exit_game_confirm" => Click("cancel"),
                "overwrite_save" when !isRace => Click("confirm"),
                "overwrite_save" or "restart" or "continue_confirm" when isRace && raceAction == "backToHome" => Click("cancel"),
                _ when isRace => Wait($"Waiting for a recognized race action for {popup}."),
                _ => Fail($"AutoVision navigation requires player input for {popup}.")
            };
        }

        if (vision.PageId == "reward") return Click(Find("ok")?.CanClick == true ? "ok" : Find("skip_all")?.CanClick == true ? "skip_all" : "dismiss");
        if (vision.PageId is "victory_stats" or "freeplay_stats") return Click("next");
        if (vision.PageId == "welcome") return Click("start");
        if (vision.PageId is "mail" or "monkey_inventory" or "monkey_upgrades") return Click("back");
        if (vision.PageId == "bloons_tube") return Click("close");
        if (vision.PageId == "review") return Click("returnToResult");
        if (snapshot.State == GameUiStateId.StageSettings &&
            state.TryGetProperty<bool>(ResumeUnexpectedPauseKey, out var resume) && resume)
            return Click("resume");

        if (isRace)
        {
            // Validate the action against this frame. Never forward an arbitrary control ID
            // to the game (especially a generic confirm, pass purchase, or shop button).
            return (vision.PageId, raceAction) switch
            {
                ("home", "race") => Click("race"),
                ("event_race", "start") => Click("start", MarkRaceEntry),
                ("pause" or "victory" or "defeat", "retryRace") =>
                    Find("retryRace")?.Value is { ValueKind: JsonValueKind.String } value && value.ValueEquals("free")
                        ? Click("retryRace", MarkRaceEntry)
                        : EnterPaidRace("retryRace"),
                ("battle", "pause" or "backToHome") => Click("pause"),
                ("pause", "resume") => Click("resume"),
                ("pause" or "victory" or "defeat", "home" or "backToHome") => Click("home"),
                ("maps", "backToHome") when Find("closeSearch")?.CanClick == true => Click("closeSearch"),
                ("maps" or "difficulty" or "easy" or "medium" or "hard" or "heroes" or "event_race", "backToHome") => Click("back"),
                _ => Wait($"Waiting for an applicable race action on {screen}.")
            };
        }

        if (vision.PageId == "event_race") return Click("back");
        if (state.Request.Kind == AutoTaskKind.Collection)
        {
            if (vision.PageId == "collection_event")
            {
                ResetBattleOwnership(state);
                state.RemoveProperty("Vision.SelectedMap");
                if (Find("collect") is { } collect)
                {
                    var (featuredEnabled, featuredPriority) = _featuredInstaConfigProvider();
                    bool wantsFeaturedSelection = featuredEnabled &&
                        featuredPriority is { Count: > 0 };
                    if (wantsFeaturedSelection)
                    {
                        var featuredCount = CountRecognizedFeaturedInstas(vision.Controls);
                        if (featuredCount < ExpectedFeaturedInstaSlotCount)
                        {
                            var hasWaitStart = state.TryGetProperty<DateTimeOffset>(CollectionFeaturedWaitSinceKey, out var recorded);
                            var waitSince = hasWaitStart ? recorded : snapshot.CapturedAt;
                            if (!hasWaitStart)
                            {
                                state.SetProperty(CollectionFeaturedWaitSinceKey, waitSince);
                                var collectCenter = new Point(
                                    collect.Bounds.X + collect.Bounds.Width / 2d,
                                    collect.Bounds.Y + collect.Bounds.Height / 2d);
                                _input.MoveMouseToScriptCoordinate(collectCenter);
                            }

                            if (snapshot.CapturedAt - waitSince < FeaturedInstaStabilizeTimeout)
                            {
                                return Wait($"Waiting for all {ExpectedFeaturedInstaSlotCount} Featured Insta cards to stabilize ({featuredCount}/{ExpectedFeaturedInstaSlotCount} recognized).");
                            }
                        }

                        if (TrySelectFeaturedInstaToClick(
                                vision.Controls,
                                featuredEnabled,
                                featuredPriority,
                                out var featuredCard,
                                out var featuredActionId))
                        {
                            bool exhaustedAttempts = last is not null &&
                                last.Screen == screen &&
                                last.Target == featuredActionId &&
                                last.State == signature &&
                                last.Attempts >= 2;
                            if (!exhaustedAttempts)
                            {
                                // Reset stabilization timer so we wait for the clicked card's new selected state
                                // to pass temporal stabilization instead of acting on an intermediate 3-card frame.
                                state.RemoveProperty(CollectionFeaturedWaitSinceKey);
                                var collectCenter = new Point(
                                    collect.Bounds.X + collect.Bounds.Width / 2d,
                                    collect.Bounds.Y + collect.Bounds.Height / 2d);
                                return Apply(featuredCard, featuredActionId,
                                    () => _input.MoveMouseToScriptCoordinate(collectCenter));
                            }
                        }
                    }

                    state.RemoveProperty(CollectionFeaturedWaitSinceKey);
                    return Apply(collect, "collect");
                }
                state.RemoveProperty(CollectionFeaturedWaitSinceKey);
                if (Find("play")?.CanClick == true) return Click("play");
                return Click("back");
            }
            state.RemoveProperty(CollectionFeaturedWaitSinceKey);
            if (vision.PageId == "collection_cards")
            {
                var card = vision.Controls.FirstOrDefault(c => c.Id == "card" && c.CanClick);
                return card is null ? Click("continue") : Apply(card, $"card.{card.InstanceId}");
            }
        }
        if (snapshot.State == GameUiStateId.MainMenu)
        {
            state.RemoveProperty(RouteKey);
            state.RemoveProperty("Vision.SelectedMap");
            ResetBattleOwnership(state);
            return Click(state.Request.Kind == AutoTaskKind.Collection && Find("collection")?.CanClick == true
                ? "collection" : "play");
        }
        if (snapshot.State == GameUiStateId.InLevel)
        {
            if (GetBattleOwnershipState(state) == StageBattleOwnershipState.ExitingUnlinked)
                return Click("pause");
            if (state.TryGetProperty<LoopStageScriptRunState>(LoopStageAutoTaskStateKeys.ScriptRunState, out var run) &&
                run is LoopStageScriptRunState.WaitingForExit or LoopStageScriptRunState.FinishedCurrentStage)
                return Click("pause");
            return Wait("The stage is running.");
        }
        if (snapshot.State == GameUiStateId.StageSettings || vision.PageId is "victory" or "defeat")
            return Click("home");

        if (vision.PageId == "maps")
        {
            if (last?.Screen != screen || !last.Target.StartsWith("map.", StringComparison.Ordinal))
                state.RemoveProperty("Vision.SelectedMap");
            ResetBattleOwnership(state);
        }

        if (vision.PageId == "maps" && state.Request.Kind == AutoTaskKind.Collection)
        {
            if (snapshot.State != GameUiStateId.MapSearch) return Click("search");
            var card = CollectionAutoTaskStrategy.FindBonusMap(snapshot, out var map);
            if (card is null)
                return Click("collectionFilter");
            if (target?.Map != map)
                return Wait("Waiting for the script matching the expert bonus map.");
            return Apply(card, $"map.{map}", () => state.SetProperty("Vision.SelectedMap", map));
        }

        if (vision.PageId == "maps" && state.Request.Kind == AutoTaskKind.GoldBalloon)
        {
            if (snapshot.State != GameUiStateId.MapSearch) return Click("search");
            if (!state.TryGetProperty<GoldBalloonFilterAttempt>(GoldBalloonAutoTaskStateKeys.FilterAttempt, out var filter))
            {
                if (!vision.Controls.Any(c => c.Id == "map"))
                    return Wait("Waiting for the initial map cards before applying the golden bloon filter.");
                return Click("goldenBloonFilter", () => state.SetProperty(GoldBalloonAutoTaskStateKeys.FilterAttempt,
                    new GoldBalloonFilterAttempt(snapshot.SourceFrameSequence, DateTimeOffset.UtcNow, GoldBalloonFilterAttempt.CardSignature(vision))));
            }
            if (!filter.TryGetResult(snapshot, out var found) ||
                !state.TryGetProperty<GoldBalloonAutoTaskScriptContext>(GoldBalloonAutoTaskStateKeys.ResolvedScriptContext, out var gold) || gold.Map != found)
                return Wait("Waiting for a changed filter result with one beginner map and its script.");
            var card = vision.Controls.FirstOrDefault(c => c.Id == "map" && VisionGameElements.TryGetMap(c.InstanceId, out var map) && map == found);
            return Apply(card, $"map.{found}", () => state.SetProperty("Vision.SelectedMap", found));
        }

        if (state.Request.Kind == AutoTaskKind.BlackBorder)
        {
            if (snapshot.State == GameUiStateId.MapSearch)
                return Click(Find("closeSearch")?.CanClick == true ? "closeSearch" : "back");
            if (vision.PageId == "maps" &&
                state.TryGetProperty<BlackBorderScan>(BlackBorderAutoTaskStateKeys.Scan, out var scan) &&
                scan.Action is { } action)
                return Click(action);
            if (target is null && vision.PageId is "difficulty" or "easy" or "medium" or "hard" or "heroes")
                return Click("back");
        }

        if (target is null && state.Request.Kind is AutoTaskKind.MonkeyXp or AutoTaskKind.Collection)
            return Click(Find("closeSearch")?.CanClick == true ? "closeSearch" : "back");

        if (target is null) return Fail("The active task has no resolved stage metadata.");
        bool correctMap = state.TryGetProperty<GameMapType>("Vision.SelectedMap", out var selectedMap) && selectedMap == target.Map;
        if ((vision.PageId is "difficulty" or "easy" or "medium" or "hard") && !correctMap)
            return Click("back");

        if (vision.PageId == "heroes")
        {
            var heroId = VisionGameElements.HeroId(target.Hero);
            var card = vision.Controls.FirstOrDefault(c => c.Id == "heroCard" && c.InstanceId == heroId);
            if (card is not null && card.Value.ValueKind == JsonValueKind.Object &&
                card.Value.TryGetProperty("locked", out var locked) && locked.ValueKind == JsonValueKind.True)
                return Fail($"Hero {heroId} is locked.");

            var select = Find("selectHero");
            var previewHero = Find("previewHero");
            bool previewMatchesTarget = previewHero?.Value.ValueKind == JsonValueKind.String &&
                previewHero.Value.ValueEquals(heroId);
            if (previewMatchesTarget && select is not null)
            {
                if (select.Value.ValueKind == JsonValueKind.String && select.Value.ValueEquals("selected"))
                    return Click("back", () => state.SetProperty(target.HeroKey, true));
                return Click("selectHero");
            }

            var scrollArea = Find("heroList");
            if (card is null)
            {
                var direction = state.TryGetProperty<int>(HeroScrollKey, out var previousDirection) ? previousDirection : -1;
                if (last?.Target == $"scroll.{direction}" && last.State == signature) direction = -direction;
                return Apply(scrollArea, $"scroll.{direction}", () => state.SetProperty(HeroScrollKey, direction), direction * 3);
            }

            if (TryGetClippedHeroScrollDirection(card, scrollArea, out var clippedScrollDirection))
                return Apply(scrollArea, $"scroll.{clippedScrollDirection}",
                    () => state.SetProperty(HeroScrollKey, clippedScrollDirection), clippedScrollDirection * 3);

            if (card.Value.ValueKind != JsonValueKind.Object || !card.Value.TryGetProperty("previewed", out var previewed))
                return Wait($"Waiting for the preview status of {heroId}.");
            if (previewed.ValueKind != JsonValueKind.True) return Apply(card, $"heroCard.{heroId}");
            if (select?.Value.ValueKind == JsonValueKind.String && select.Value.ValueEquals("selected"))
                return Click("back", () => state.SetProperty(target.HeroKey, true));
            return Click("selectHero");
        }

        if (vision.PageId is "easy" or "medium" or "hard")
        {
            if (!string.Equals(vision.PageId, target.Difficulty.ToString(), StringComparison.OrdinalIgnoreCase))
                return Click("back");
            if (!state.TryGetProperty<bool>(target.HeroKey, out var selected) || !selected)
                return Click("changeHero");
            return Click(VisionGameElements.ModeId(target.Mode), () =>
            {
                state.SetProperty(StartedModeKey,
                    new StageEntry(target, snapshot.SourceFrameSequence, DateTimeOffset.UtcNow));
                SetBattleOwnershipState(state, StageBattleOwnershipState.EnteringStage);
            });
        }

        if (vision.PageId == "difficulty") return Click(target.Difficulty.ToString().ToLowerInvariant());

        if (vision.PageId == "maps")
        {
            if (!state.TryGetProperty<BattleRoute>(RouteKey, out var route) || route.Map != target.Map ||
                route.Difficulty != target.Difficulty || route.Mode != target.Mode)
            {
                var tier = GameElementCatalog.Maps.Single(m => m.Type == target.Map).Tier.ToString();
                route = new(target.Map, target.Difficulty, target.Mode, VisionNavigator.ToBattle(
                    VisionGameElements.MapName(target.Map), tier, target.Difficulty.ToString().ToLowerInvariant(), VisionGameElements.ModeId(target.Mode)));
                state.SetProperty(RouteKey, route);
            }
            try
            {
                var decision = route.Planner.Next(vision, Environment.TickCount64);
                if (decision.Target is not { } control)
                    return decision.WaitForPlayer ? Fail(decision.Waiting ?? "Player input required.") : Wait(decision.Waiting ?? "Waiting for map selection.");
                // New accounts cannot switch to Intermediate to reset the Beginner list.
                if (control.Id == "intermediate" && state.Request.Kind == AutoTaskKind.MonkeyXp)
                    return Click("nextPage");
                if (control.Id == "map" && (!VisionGameElements.TryGetMap(control.InstanceId, out var map) || map != target.Map))
                    return Fail($"The observed map card does not match the requested map {target.Map}.");
                if (control.Id == "map" && state.Request.Kind == AutoTaskKind.BlackBorder)
                {
                    if (control.Value.ValueKind != JsonValueKind.Object || !control.Value.TryGetProperty("medals", out _))
                        return Wait("Waiting for map medal details.");
                    if (VisionGameElements.HasMedal(control, target.Difficulty, target.Mode))
                        return Wait($"The {target.Difficulty}/{target.Mode} medal is already earned.");
                }
                return Apply(control, $"{control.Id}.{control.InstanceId}", () =>
                {
                    route.Planner.Applied();
                    if (control.Id == "map") state.SetProperty("Vision.SelectedMap", target.Map);
                });
            }
            catch (InvalidOperationException exception)
            {
                return Fail(exception.Message);
            }
        }
        return Fail($"Unsupported AutoVision page {screen}.");
    }

    internal static StageBattleOwnershipState GetBattleOwnershipState(AutoTaskRuntimeState state) =>
        state.TryGetProperty<StageBattleOwnershipState>(BattleOwnershipKey, out var ownership)
            ? ownership
            : StageBattleOwnershipState.Unlinked;

    internal static void SetBattleOwnershipState(AutoTaskRuntimeState state, StageBattleOwnershipState ownership) =>
        state.SetProperty(BattleOwnershipKey, ownership);

    internal static void ResetBattleOwnership(AutoTaskRuntimeState state)
    {
        state.RemoveProperty(StartedModeKey);
        SetBattleOwnershipState(state, StageBattleOwnershipState.Unlinked);
    }

    internal static bool HasPendingStageEntry(AutoTaskRuntimeState state) =>
        state.TryGetProperty<StageEntry>(StartedModeKey, out _);

    internal static bool IsWaitingForStageEntryFrame(AutoTaskRuntimeState state, GameUiSnapshot snapshot) =>
        snapshot.Vision is { Status: "recognized", PageId: "battle", PopupId: null } &&
        state.TryGetProperty<StageEntry>(StartedModeKey, out var entry) &&
        entry.Target == ResolveTarget(state) &&
        (snapshot.SourceFrameSequence <= entry.Sequence || snapshot.CapturedAt <= entry.AppliedAt);

    internal static bool IsOutOfBattleMenuState(GameUiSnapshot snapshot) =>
        snapshot.State is GameUiStateId.MainMenu
            or GameUiStateId.EventDetails
            or GameUiStateId.MapGrid
            or GameUiStateId.MapSearch
            or GameUiStateId.MapCategorySelect
            or GameUiStateId.DifficultySelect
            or GameUiStateId.EasyModeSelect
            or GameUiStateId.MediumModeSelect
            or GameUiStateId.HardModeSelect
            or GameUiStateId.ModeSelect
            or GameUiStateId.HeroSelect;

    internal static bool HasExpectedStage(AutoTaskRuntimeState state, GameUiSnapshot snapshot) =>
        snapshot.Vision is { Status: "recognized", PageId: "battle", PopupId: null } &&
        state.TryGetProperty<StageEntry>(StartedModeKey, out var entry) &&
        entry.Target == ResolveTarget(state) &&
        snapshot.SourceFrameSequence > entry.Sequence && snapshot.CapturedAt > entry.AppliedAt;

    private static Target? ResolveTarget(AutoTaskRuntimeState state)
    {
        if (state.TryGetProperty<LoopStageAutoTaskScriptContext>(LoopStageAutoTaskStateKeys.ResolvedScriptContext, out var loop))
            return new(loop.Target.Map, loop.Target.Difficulty, loop.Target.Mode, loop.Hero, LoopStageAutoTaskStateKeys.HeroSelected);
        if (state.TryGetProperty<BlackBorderAutoTaskScriptContext>(BlackBorderAutoTaskStateKeys.ResolvedScriptContext, out var black))
            return new(black.Target.Map, black.Target.Difficulty, black.Target.Mode, black.Hero, BlackBorderAutoTaskStateKeys.HeroSelected);
        if (state.TryGetProperty<CollectionAutoTaskStrategy.Stage>(CollectionAutoTaskStrategy.StageKey, out var collection))
            return new(collection.Target.Map, collection.Target.Difficulty, collection.Target.Mode, collection.Hero, CollectionAutoTaskStrategy.HeroSelected);
        if (state.TryGetProperty<GoldBalloonAutoTaskScriptContext>(GoldBalloonAutoTaskStateKeys.ResolvedScriptContext, out var gold))
            return new(gold.Map, gold.Difficulty, gold.Mode, gold.Hero, GoldBalloonAutoTaskStateKeys.HeroSelected);
        return null;
    }

    private static bool TryGetClippedHeroScrollDirection(VisionControl card, VisionControl? scrollArea, out int direction)
    {
        direction = 0;
        if (scrollArea is null || card.Bounds.Height >= FullHeroCardHeight)
            return false;

        var listPosition = scrollArea.Value.ValueKind == JsonValueKind.String
            ? scrollArea.Value.GetString()
            : null;
        if (card.Bounds.Bottom >= scrollArea.Bounds.Bottom &&
            !string.Equals(listPosition, "bottom", StringComparison.Ordinal))
        {
            direction = -1;
            return true;
        }

        if (card.Bounds.Y <= scrollArea.Bounds.Y &&
            !string.Equals(listPosition, "top", StringComparison.Ordinal))
        {
            direction = 1;
            return true;
        }

        return false;
    }

    internal static int CountRecognizedFeaturedInstas(IReadOnlyList<VisionControl> controls)
    {
        return controls.Count(c =>
            c.Id == "featuredInsta" &&
            c.CanClick &&
            !string.IsNullOrWhiteSpace(c.InstanceId));
    }

    internal static bool TrySelectFeaturedInstaToClick(
        IReadOnlyList<VisionControl> controls,
        bool autoSelectEnabled,
        IReadOnlyList<string>? priority,
        [NotNullWhen(true)] out VisionControl? selectedControl,
        out string actionId)
    {
        selectedControl = null;
        actionId = string.Empty;

        if (!autoSelectEnabled || priority is null || priority.Count == 0 || controls.Count == 0)
            return false;

        var cards = controls.Where(c => c.Id == "featuredInsta" && c.CanClick && !string.IsNullOrWhiteSpace(c.InstanceId)).ToArray();
        if (cards.Length == 0)
            return false;

        foreach (var towerName in priority)
        {
            if (string.IsNullOrWhiteSpace(towerName))
                continue;

            var match = cards.FirstOrDefault(c =>
                string.Equals(c.InstanceId, towerName, StringComparison.OrdinalIgnoreCase));
            if (match is null)
                continue;

            if (match.Value.ValueKind == JsonValueKind.True)
                return false;

            selectedControl = match;
            actionId = $"featuredInsta.{match.InstanceId}";
            return true;
        }

        return false;
    }

    private static GameUiActionExecutionResult Wait(string message) => new() { Succeeded = true, Message = message, RecommendedDelayMs = 300 };
    private static GameUiActionExecutionResult Fail(string message) => new() { Succeeded = false, Message = message };
}
