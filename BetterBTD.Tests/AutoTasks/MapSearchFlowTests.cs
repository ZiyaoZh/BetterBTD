using System.Drawing;
using System.Text.Json;
using Btd6.AutoVision;
using BetterBTD.Core.Simulator;
using BetterBTD.Helpers;
using BetterBTD.Models;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.GameElements;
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
        var (executor, state, dispatcher) = CreateNavigation();
        var play = new VisionControl("play", null, new Rectangle(400, 210, 100, 80), "available", true, default);
        var vision = new VisionSnapshot("recognized", "home", null, [play]);
        var first = GameUiStateService.Observe(vision, 10, DateTimeOffset.UtcNow);
        Assert.True((await executor.ExecuteAsync(state, first)).Succeeded);
        await executor.ExecuteAsync(state, first);
        await executor.ExecuteAsync(state, GameUiStateService.Observe(vision, 11, DateTimeOffset.UtcNow.AddSeconds(1)));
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

    [Fact]
    public async Task StageEntry_RequiresMatchingMapCardAndBattleCapturedAfterModeInput()
    {
        var (executor, state, dispatcher) = CreateNavigation(AutoTaskKind.GoldBalloon);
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
        var select = await executor.ExecuteAsync(state, Search(2, at.AddSeconds(1), Card("Logs")));
        Assert.Contains("GoldBalloon Logs/Easy/Standard", select.Message);
        Assert.Contains("map[Logs] from frame 2", select.Message);
        await executor.ExecuteAsync(state, GameUiStateService.Observe(mode, 3, at.AddSeconds(2)));
        Assert.False(GameUiActionExecutor.HasExpectedStage(state, new GameUiSnapshot()));
        Assert.False(GameUiActionExecutor.HasExpectedStage(state, GameUiStateService.Observe(battle, 3, at.AddSeconds(3))));
        Assert.False(GameUiActionExecutor.HasExpectedStage(state, GameUiStateService.Observe(battle, 4, DateTimeOffset.UnixEpoch)));
        Assert.True(GameUiActionExecutor.HasExpectedStage(state, GameUiStateService.Observe(battle, 4, at.AddSeconds(3))));
    }

    private static (GameUiActionExecutor Executor, AutoTaskRuntimeState State, RecordingInputSimulationCommandDispatcher Dispatcher) CreateNavigation(AutoTaskKind kind = AutoTaskKind.LoopStage)
    {
        var dispatcher = new RecordingInputSimulationCommandDispatcher();
        var input = new ScriptInputSimulationService(new FakeScriptInputSimulationEnvironment(
            new GameWindowInfo((nint)123, "test", new NativeWindowBounds(0, 0, 1920, 1080),
                new NativeWindowBounds(0, 0, 1920, 1080), 1d)), dispatcher);
        var executor = new GameUiActionExecutor(input);
        var state = new AutoTaskRuntimeState(new AutoTaskRequest { Kind = kind,
            StageTarget = new StageEntryTarget { Map = GameMapType.Logs, Difficulty = StageDifficulty.Easy, Mode = StageMode.Standard } });
        return (executor, state, dispatcher);
    }

    [Fact]
    public void PopupTakesPriorityOverUnderlyingBattle()
    {
        var vision = new VisionSnapshot("recognized", "battle", "golden_bloon_intro", []);
        Assert.Equal(GameUiStateId.StageHint, GameUiStateService.Observe(vision, 1, DateTimeOffset.UtcNow).State);
    }
}
