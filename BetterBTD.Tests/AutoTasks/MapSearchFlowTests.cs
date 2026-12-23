using System.Drawing;
using System.Text.Json;
using Btd6.AutoVision;
using BetterBTD.Core.AutoTasks;
using BetterBTD.Core.AutoTasks.Strategies;
using BetterBTD.Core.Simulator;
using BetterBTD.Helpers;
using BetterBTD.Models;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.GameElements;
using BetterBTD.Models.MyScripts;
using BetterBTD.Models.ScriptEditor;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Services.MyScripts;
using BetterBTD.Services.Tasks.AutoTasks;
using BetterBTD.Services.Tasks.Input;
using BetterBTD.Tests.TestDoubles;

namespace BetterBTD.Tests.AutoTasks;

public sealed class MapSearchFlowTests
{
    private static VisionControl Card(string name) => new("map", name, new Rectangle(350, 120, 380, 270),
        "available", true, JsonSerializer.SerializeToElement(new { medals = Array.Empty<string>() }));

    private static GameUiSnapshot Search(long sequence, DateTimeOffset capturedAt, params VisionControl[] cards) =>
        GameUiStateService.Observe(new VisionSnapshot("recognized", "maps", null,
            [new VisionControl("searchQuery", null, default, "available", false, default), .. cards]), sequence, capturedAt);

    [Fact]
    public void GoldenFilter_RequiresChangedCardsFromLaterFrame_AndExactlyOneBeginnerResult()
    {
        var click = DateTimeOffset.UtcNow;
        var attempt = new GoldBalloonFilterAttempt(7, click, "Monkey Meadow|Logs");
        Assert.False(attempt.TryGetResult(Search(7, click.AddSeconds(1), Card("Logs")), out _));
        Assert.False(attempt.TryGetResult(Search(8, click, Card("Logs")), out _));
        Assert.False(attempt.TryGetResult(Search(8, click.AddSeconds(1), Card("Monkey Meadow"), Card("Logs")), out _));
        Assert.False(attempt.TryGetResult(Search(8, click.AddSeconds(1), Card("Logs"), Card("Resort")), out _));
        Assert.True(attempt.TryGetResult(Search(8, click.AddSeconds(1), Card("Logs"), Card("Dark Castle")), out var map));
        Assert.Equal(GameMapType.Logs, map);
    }

    [Fact]
    public async Task HomePlay_UsesObservedBounds_AndDoesNotRepeatOnUnchangedPage()
    {
        var targets = new List<VisionControl>();
        var (executor, state, dispatcher) = CreateNavigation(targetSelected: (_, target) => targets.Add(target));
        var play = new VisionControl("play", null, new Rectangle(400, 210, 100, 80), "available", true, default);
        var vision = new VisionSnapshot("recognized", "home", null, [play]);
        var first = GameUiStateService.Observe(vision, 10, DateTimeOffset.UtcNow);
        Assert.True((await executor.ExecuteAsync(state, first)).Succeeded);
        await executor.ExecuteAsync(state, first);
        await executor.ExecuteAsync(state, GameUiStateService.Observe(vision, 11, DateTimeOffset.UtcNow.AddSeconds(1)));
        Assert.Same(play, Assert.Single(targets));
        var move = Assert.Single(dispatcher.Commands, command => command.Type == InputSimulationCommandType.MoveMouseToVirtualDesktop);
        Assert.Equal(450, move.X);
        Assert.Equal(250, move.Y);
    }

    [Fact]
    public async Task RewardReplay_UsesControlsFromStableFramesAndConfirmsChangesAfterInput()
    {
        var (executor, state, dispatcher) = CreateNavigation();
        var reader = new VisionReader();
        using var chinese = new Bitmap(Path.Combine(AppContext.BaseDirectory, "Vision", "Fixtures", "insta-reward-zh.jpg"));
        using var english = new Bitmap(Path.Combine(AppContext.BaseDirectory, "Vision", "Fixtures", "insta-reward-en.jpg"));
        var start = DateTimeOffset.UtcNow;
        GameUiSnapshot Observe(Bitmap frame, long sequence) => GameUiStateService.Observe(
            reader.Observe(frame, sequence * 100), sequence, start.AddSeconds(sequence));

        await executor.ExecuteAsync(state, Observe(chinese, 1));
        Assert.Empty(dispatcher.Commands);

        var ready = Observe(chinese, 2);
        var first = await executor.ExecuteAsync(state, ready);
        Assert.Contains("LoopStage", first.Message);
        Assert.Contains("skip_all from frame 2", first.Message);
        var count = dispatcher.Commands.Count;
        Assert.True(count > 0);
        await executor.ExecuteAsync(state, ready);
        await executor.ExecuteAsync(state, new GameUiSnapshot());
        Assert.Equal(count, dispatcher.Commands.Count);

        var second = await executor.ExecuteAsync(state, Observe(english, 3));
        Assert.Contains("dismiss from frame 3", second.Message);
        Assert.Equal(2, dispatcher.Commands.Count(command => command.Type == InputSimulationCommandType.MoveMouseToVirtualDesktop));
    }

    [Theory]
    [InlineData("race_results", "maps")]
    [InlineData("boss_rush_results", null)]
    [InlineData("boss_results", null)]
    [InlineData("dlc_offer", null)]
    [InlineData("network_error", null)]
    [InlineData("dlc_offer", "monkey_inventory")]
    public async Task SharedActivityResult_UsesClickableDismissAndFreshFrames(string popupId, string? host)
    {
        var targets = new List<string>();
        var (executor, state, _) = CreateNavigation(targetSelected: (_, target) => targets.Add(target.Id));
        var at = DateTimeOffset.UtcNow.AddSeconds(10);
        var dismiss = new VisionControl("dismiss", null, new Rectangle(800, 600, 80, 40), "available", true, default);
        var popup = new VisionSnapshot("recognized", host, popupId, [dismiss]);
        var reward = new VisionSnapshot("recognized", "reward", null, [dismiss with { Id = "ok" }]);
        var home = new VisionSnapshot("recognized", "home", null, [dismiss with { Id = "play" }]);

        await executor.ExecuteAsync(state, GameUiStateService.Observe(popup with { Status = "transitioning" }, 1, at));
        await executor.ExecuteAsync(state, GameUiStateService.Observe(popup with { Controls = [] }, 2, at));
        Assert.Empty(targets);

        var ready = GameUiStateService.Observe(popup, 3, at.AddSeconds(1));
        Assert.True((await executor.ExecuteAsync(state, ready)).Succeeded);
        await executor.ExecuteAsync(state, ready);
        Assert.Equal(["dismiss"], targets);

        await executor.ExecuteAsync(state, GameUiStateService.Observe(reward, 4, at.AddSeconds(2)));
        await executor.ExecuteAsync(state, GameUiStateService.Observe(home, 5, at.AddSeconds(3)));
        Assert.Equal(["dismiss", "ok", "play"], targets);
    }

    [Fact]
    public async Task StageEntry_RequiresMatchingMapCardAndBattleCapturedAfterModeInput()
    {
        var session = new AutoTaskExecutionSession("gold-balloon", AutoTaskKind.GoldBalloon);
        var (executor, state, dispatcher) = CreateNavigation(AutoTaskKind.GoldBalloon,
            (source, target) => session.UpdateUiSnapshot(source, navigationTarget: target));
        state.SetProperty(GoldBalloonAutoTaskStateKeys.ResolvedScriptContext, new GoldBalloonAutoTaskScriptContext
        {
            Map = GameMapType.Logs, Difficulty = StageDifficulty.Easy, Mode = StageMode.Standard,
            Hero = HeroType.Quincy, FilePath = "logs.btd"
        });
        state.SetProperty(GoldBalloonAutoTaskStateKeys.HeroSelected, true);
        var at = DateTimeOffset.UtcNow.AddSeconds(10);
        var mode = new VisionSnapshot("recognized", "easy", null,
            [new VisionControl("standard", null, new Rectangle(20, 20, 20, 20), "available", true, default)]);
        var battle = new VisionSnapshot("recognized", "battle", null, []);
        await executor.ExecuteAsync(state, GameUiStateService.Observe(mode, 1, at));
        Assert.Empty(dispatcher.Commands);
        Assert.False(GameUiActionExecutor.HasExpectedStage(state, GameUiStateService.Observe(battle, 2, at)));

        state.SetProperty(GoldBalloonAutoTaskStateKeys.FilterAttempt, new GoldBalloonFilterAttempt(1, at, "Resort"));
        var logs = Card("Logs");
        var search = Search(2, at.AddSeconds(1), Card("Dark Castle"), logs);
        var select = await executor.ExecuteAsync(state, search);
        var progress = session.GetSnapshot();
        Assert.Same(search, progress.LastUiSnapshot);
        Assert.Same(logs, progress.NavigationTarget);
        session.UpdateUiSnapshot(GameUiStateService.Observe(mode, 3, at.AddSeconds(2)));
        Assert.Null(session.GetSnapshot().NavigationTarget);
        Assert.Contains("GoldBalloon Logs/Easy/Standard", select.Message);
        Assert.Contains("map[Logs] from frame 2", select.Message);
        await executor.ExecuteAsync(state, GameUiStateService.Observe(mode, 3, at.AddSeconds(2)));
        Assert.False(GameUiActionExecutor.HasExpectedStage(state, new GameUiSnapshot()));
        Assert.False(GameUiActionExecutor.HasExpectedStage(state, GameUiStateService.Observe(battle, 3, at.AddSeconds(3))));
        Assert.False(GameUiActionExecutor.HasExpectedStage(state, GameUiStateService.Observe(battle, 4, DateTimeOffset.UnixEpoch)));

        var strategy = new GoldBalloonAutoTaskStrategy();
        var popup = new VisionSnapshot("recognized", "easy", "overwrite_save", []);
        var pending = GameUiStateService.Observe(popup, 4, at.AddSeconds(3));
        var commandCount = dispatcher.Commands.Count;
        Assert.True((await executor.ExecuteAsync(state, pending)).Succeeded);
        Assert.Equal(commandCount, dispatcher.Commands.Count);

        var confirm = new VisionControl("confirm", null, new Rectangle(800, 600, 80, 40), "available", true, default);
        var ready = GameUiStateService.Observe(popup with { Controls = [confirm] }, 5, at.AddSeconds(4));
        Assert.Equal(AutoTaskDecisionKind.Navigate, (await strategy.DecideNextAsync(state, ready)).Kind);
        Assert.True((await executor.ExecuteAsync(state, ready)).Succeeded);
        await executor.ExecuteAsync(state, ready);
        var move = Assert.Single(dispatcher.Commands.Skip(commandCount),
            command => command.Type == InputSimulationCommandType.MoveMouseToVirtualDesktop);
        Assert.Equal(840, move.X);
        Assert.Equal(620, move.Y);

        var loading = GameUiStateService.Observe(new VisionSnapshot("recognized", "loading", null, []), 6, at.AddSeconds(5));
        Assert.Equal(AutoTaskDecisionKind.Wait, (await strategy.DecideNextAsync(state, loading)).Kind);
        var arrival = GameUiStateService.Observe(battle, 7, at.AddSeconds(6));
        Assert.True(GameUiActionExecutor.HasExpectedStage(state, arrival));
        Assert.Equal(AutoTaskDecisionKind.StartScriptExecution, (await strategy.DecideNextAsync(state, arrival)).Kind);
        Assert.Equal(AutoTaskDecisionKind.Wait, (await strategy.DecideNextAsync(state, arrival)).Kind);
    }

    [Fact]
    public async Task Collection_DarkVictoryStatsClicksNextOncePerFrame()
    {
        using var source = new Bitmap(Path.Combine(AppContext.BaseDirectory, "Vision", "Fixtures", "coop-victory-stats-zh.jpg"));
        using var image = new Bitmap(source, 1280, 720);
        using (var g = Graphics.FromImage(image))
        using (var background = new SolidBrush(Color.FromArgb(19, 20, 24)))
        {
            g.FillRectangle(background, 0, 0, 350, 720);
            g.FillRectangle(background, 930, 0, 350, 720);
            g.FillRectangle(Brushes.SteelBlue, 510, 300, 260, 165);
        }

        var targets = new List<string>();
        var (executor, state, _) = CreateNavigation(AutoTaskKind.Collection, (_, c) => targets.Add(c.Id));
        var frame = GameUiStateService.Observe(new VisionReader().Read(image), 1, DateTimeOffset.UtcNow);
        Assert.Equal(GameUiStateId.StageSettlement, frame.State);
        Assert.True((await executor.ExecuteAsync(state, frame)).Succeeded);
        await executor.ExecuteAsync(state, frame);
        Assert.Equal(["next"], targets);
    }

    [Fact]
    public async Task Collection_ReplaysRewardsOneCardPerFreshFrameThenReturnsToMaps()
    {
        var targets = new List<string>();
        var (executor, state, _) = CreateNavigation(AutoTaskKind.Collection,
            (_, c) => targets.Add(c.Id + c.InstanceId));
        var strategy = AutoTaskStrategyRegistry.Instance.GetRequiredStrategy(AutoTaskKind.Collection);
        var reader = new VisionReader();
        long sequence = 0;
        foreach (var file in new[] { "collect", "sniper", "insta", "continue", "ready" })
        {
            using var image = new Bitmap(Path.Combine(AppContext.BaseDirectory, "Vision", "Fixtures", $"collection-{file}.jpg"));
            var frame = GameUiStateService.Observe(reader.Read(image), ++sequence, DateTimeOffset.UtcNow.AddSeconds(sequence));
            Assert.Equal(AutoTaskDecisionKind.Navigate, (await strategy.DecideNextAsync(state, frame)).Kind);
            Assert.True((await executor.ExecuteAsync(state, frame)).Succeeded);
            Assert.Equal(AutoTaskDecisionKind.Wait, (await strategy.DecideNextAsync(state, frame)).Kind);
            await executor.ExecuteAsync(state, frame);
        }
        Assert.Equal(["collect", "card1", "dismiss", "continue", "play"], targets);
        Assert.Equal(0, state.CompletedStageCount);
    }

    [Theory]
    [InlineData("simple")]
    [InlineData("double-cash")]
    [InlineData("fast-track")]
    [InlineData("double-cash-fast-track")]
    public async Task Collection_UsesExpertBonusAndBoundVariantOncePerStage(string variant)
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.btd");
        var targets = new List<string>();
        var (executor, state, _) = CreateNavigation(AutoTaskKind.Collection, (_, c) => targets.Add(c.InstanceId ?? c.Id), variant);
        var strategy = AutoTaskStrategyRegistry.Instance.GetRequiredStrategy(AutoTaskKind.Collection);
        var slot = ManagedScriptSlotIdFactory.CreateCollectionSlotId(variant, GameMapType.Infernal);
        state.Request.BoundScriptPaths = new() { [slot] = path };
        using var image = new Bitmap(Path.Combine(AppContext.BaseDirectory, "Vision", "Fixtures", "collection-results.jpg"));
        var vision = new VisionReader().Read(image);
        var at = DateTimeOffset.UtcNow.AddSeconds(5);
        var result = GameUiStateService.Observe(vision, 2, at);
        var button = Card("dummy") with { Id = "collectionFilter", InstanceId = null };
        var search = Search(1, at, Card("Infernal"), button);
        Assert.Equal(AutoTaskDecisionKind.Navigate, (await strategy.DecideNextAsync(state, search)).Kind);
        await executor.ExecuteAsync(state, search);
        Assert.Equal(["collectionFilter"], targets);
        Assert.Equal("Error.AutoTask.Collection.ScriptNotBound", (await strategy.DecideNextAsync(state, result)).FailureMessageKey);
        try
        {
            var document = new ScriptDocument();
            ScriptDocumentService.Instance.Save(path, document);
            Assert.Equal("Error.AutoTask.Collection.InvalidScript", (await strategy.DecideNextAsync(state, result)).FailureMessageKey);
            document.Metadata.Map = nameof(GameMapType.Infernal);
            document.Metadata.Difficulty = nameof(StageDifficulty.Hard);
            document.Metadata.Mode = nameof(StageMode.Standard);
            ScriptDocumentService.Instance.Save(path, document);
            Assert.Equal(AutoTaskDecisionKind.Navigate, (await strategy.DecideNextAsync(state, result)).Kind);
            await executor.ExecuteAsync(state, result);
            state.SetProperty(CollectionAutoTaskStrategy.HeroSelected, true);
            var mode = GameUiStateService.Observe(new VisionSnapshot("recognized", "hard", null,
                [button with { Id = "standard" }]), 3, at.AddSeconds(1));
            await executor.ExecuteAsync(state, mode);
            Assert.Equal(["collectionFilter", "Infernal", "standard"], targets);
            var battle = GameUiStateService.Observe(new VisionSnapshot("recognized", "battle", null, []), 4, at.AddSeconds(2));
            Assert.True(GameUiActionExecutor.HasExpectedStage(state, battle));
            var start = await strategy.DecideNextAsync(state, battle);
            Assert.Equal(AutoTaskDecisionKind.StartScriptExecution, start.Kind);
            Assert.Equal(slot, start.ScriptQuery?.SlotId);
            Assert.Equal(path, start.ScriptQuery?.PreferredFilePath);
            Assert.Equal(StageDifficulty.Hard, start.ScriptQuery?.StageTarget?.Difficulty);
            Assert.Equal(AutoTaskDecisionKind.Wait, (await strategy.DecideNextAsync(state, battle)).Kind);
            state.RecordScriptExecutionResult(new ScriptExecutionResult
            {
                Status = ScriptExecutionStatus.Completed, ExecutedStepCount = 1, LastCompletedStepIndex = 0
            });
            Assert.False(state.TryRecordStageCompletion(GameUiStateId.Reward));
            Assert.False(state.TryRecordStageCompletion(GameUiStateId.ChestOpened));
            Assert.True(state.TryRecordStageCompletion(GameUiStateId.StageSettlement));
            Assert.False(state.TryRecordStageCompletion(GameUiStateId.Victory));
            var home = GameUiStateService.Observe(new VisionSnapshot("recognized", "home", null, []), 5, at.AddSeconds(3));
            await strategy.DecideNextAsync(state, home);
            Assert.False(state.TryGetProperty<CollectionAutoTaskStrategy.Stage>(CollectionAutoTaskStrategy.StageKey, out _));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Collection_RejectsAmbiguousLockedOrUnmarkedExpertMaps()
    {
        var bonus = JsonSerializer.SerializeToElement(new { tier = "Expert", collectionBonus = true });
        var card = Card("Infernal") with { Value = bonus };
        GameUiSnapshot Frame(params VisionControl[] cards) => Search(1, DateTimeOffset.UtcNow, cards);
        Assert.Null(CollectionAutoTaskStrategy.FindBonusMap(Frame(card, Card("Dark Castle") with { Value = bonus }), out _));
        Assert.Null(CollectionAutoTaskStrategy.FindBonusMap(Frame(card with { CanClick = false }), out _));
        Assert.Null(CollectionAutoTaskStrategy.FindBonusMap(Frame(Card("Infernal")), out _));
        Assert.Null(CollectionAutoTaskStrategy.FindBonusMap(Frame(Card("Logs") with { Value = bonus }), out _));
    }

    private static (GameUiActionExecutor Executor, AutoTaskRuntimeState State, RecordingInputSimulationCommandDispatcher Dispatcher) CreateNavigation(
        AutoTaskKind kind = AutoTaskKind.LoopStage, Action<GameUiSnapshot, VisionControl>? targetSelected = null, string variant = "")
    {
        var dispatcher = new RecordingInputSimulationCommandDispatcher();
        var input = new ScriptInputSimulationService(new FakeScriptInputSimulationEnvironment(
            new GameWindowInfo((nint)123, "test", new NativeWindowBounds(0, 0, 1920, 1080),
                new NativeWindowBounds(0, 0, 1920, 1080), 1d)), dispatcher);
        var executor = new GameUiActionExecutor(input);
        var state = new AutoTaskRuntimeState(new AutoTaskRequest { Kind = kind, VariantKey = variant,
            StageTarget = new StageEntryTarget { Map = GameMapType.Logs, Difficulty = StageDifficulty.Easy, Mode = StageMode.Standard } })
        {
            NavigationTargetSelected = targetSelected
        };
        return (executor, state, dispatcher);
    }

    [Theory]
    [InlineData("battle", "battle_tutorial")]
    [InlineData("battle", "hero_unlock")]
    [InlineData("battle", "golden_bloon_intro")]
    [InlineData("battle", "monkey_teams_intro")]
    [InlineData("maps", "map_locked_notice")]
    public async Task MonkeyXp_DismissesNoticesOnce(string page, string popup)
    {
        var targets = new List<string>();
        var (executor, state, _) = CreateNavigation(AutoTaskKind.MonkeyXp,
            (_, target) => targets.Add(target.Id));
        var dismiss = new VisionControl("dismiss", null, new Rectangle(840, 714, 236, 88), "available", true, default);
        var snapshot = GameUiStateService.Observe(new VisionSnapshot("recognized", page, popup, [dismiss]),
            1, DateTimeOffset.UtcNow);
        Assert.Equal(popup is "battle_tutorial" or "golden_bloon_intro" or "monkey_teams_intro", GameUiActionExecutor.IsBattleIntro(snapshot));
        Assert.Equal(popup == "hero_unlock", GameUiActionExecutor.IsBattleLevelUp(snapshot));
        await executor.ExecuteAsync(state, snapshot);
        await executor.ExecuteAsync(state, snapshot);
        Assert.Equal("dismiss", Assert.Single(targets));
    }

    [Fact]
    public void PopupTakesPriorityOverUnderlyingBattle()
    {
        var vision = new VisionSnapshot("recognized", "battle", "golden_bloon_intro", []);
        Assert.Equal(GameUiStateId.StageHint, GameUiStateService.Observe(vision, 1, DateTimeOffset.UtcNow).State);
    }

    [Theory]
    [InlineData(LoopStageRunMode.Standard, "home")]
    [InlineData(LoopStageRunMode.FreeplayUntilRound, "home")]
    public async Task TwoActionVictory_AlwaysClicksObservedHomeControl(LoopStageRunMode runMode, string expectedControlId)
    {
        var targets = new List<VisionControl>();
        var dispatcher = new RecordingInputSimulationCommandDispatcher();
        var input = new ScriptInputSimulationService(new FakeScriptInputSimulationEnvironment(
            new GameWindowInfo((nint)123, "test", new NativeWindowBounds(0, 0, 1920, 1080),
                new NativeWindowBounds(0, 0, 1920, 1080), 1d)), dispatcher);
        var executor = new GameUiActionExecutor(input);
        var state = new AutoTaskRuntimeState(new AutoTaskRequest
        {
            Kind = AutoTaskKind.LoopStage,
            LoopStageRunMode = runMode,
            StageTarget = new StageEntryTarget { Map = GameMapType.Logs, Difficulty = StageDifficulty.Easy, Mode = StageMode.Standard }
        })
        {
            NavigationTargetSelected = (_, target) => targets.Add(target)
        };
        using var frame = new Bitmap(Path.Combine(AppContext.BaseDirectory, "Vision", "Fixtures", "victory-two-actions-zh.png"));
        var vision = new VisionReader().Read(frame);
        var snapshot = GameUiStateService.Observe(vision, 1, DateTimeOffset.UtcNow);

        var result = await executor.ExecuteAsync(state, snapshot);

        Assert.True(result.Succeeded);
        var selected = Assert.Single(targets);
        Assert.Equal(expectedControlId, selected.Id);
        var move = Assert.Single(dispatcher.Commands, command => command.Type == InputSimulationCommandType.MoveMouseToVirtualDesktop);
        Assert.Equal(selected.Bounds.X + selected.Bounds.Width / 2, move.X);
        Assert.Equal(selected.Bounds.Y + selected.Bounds.Height / 2, move.Y);
    }

    [Theory]
    [InlineData(false, "home")]
    [InlineData(true, "resume")]
    public async Task StageSettings_ClicksResumeWhenRecoveringUnexpectedPauseAndHomeOtherwise(
        bool resumeUnexpectedPause,
        string expectedControlId)
    {
        var targets = new List<VisionControl>();
        var dispatcher = new RecordingInputSimulationCommandDispatcher();
        var input = new ScriptInputSimulationService(new FakeScriptInputSimulationEnvironment(
            new GameWindowInfo((nint)123, "test", new NativeWindowBounds(0, 0, 1920, 1080),
                new NativeWindowBounds(0, 0, 1920, 1080), 1d)), dispatcher);
        var executor = new GameUiActionExecutor(input);
        var state = new AutoTaskRuntimeState(new AutoTaskRequest
        {
            Kind = AutoTaskKind.LoopStage,
            StageTarget = new StageEntryTarget { Map = GameMapType.Logs, Difficulty = StageDifficulty.Easy, Mode = StageMode.Standard }
        })
        {
            NavigationTargetSelected = (_, target) => targets.Add(target)
        };
        if (resumeUnexpectedPause)
        {
            state.SetProperty(GameUiActionExecutor.ResumeUnexpectedPauseKey, true);
        }

        var vision = new VisionSnapshot(
            "recognized",
            "pause",
            null,
            [
                new VisionControl("home", null, new Rectangle(700, 720, 120, 120), "available", true, default),
                new VisionControl("resume", null, new Rectangle(960, 720, 120, 120), "available", true, default)
            ]);
        var snapshot = GameUiStateService.Observe(vision, 1, DateTimeOffset.UtcNow);

        var result = await executor.ExecuteAsync(state, snapshot);

        Assert.True(result.Succeeded);
        var selected = Assert.Single(targets);
        Assert.Equal(expectedControlId, selected.Id);
    }
}
