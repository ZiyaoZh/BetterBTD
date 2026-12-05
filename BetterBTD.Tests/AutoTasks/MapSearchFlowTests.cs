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
        var dispatcher = new RecordingInputSimulationCommandDispatcher();
        var input = new ScriptInputSimulationService(new FakeScriptInputSimulationEnvironment(
            new GameWindowInfo((nint)123, "test", new NativeWindowBounds(0, 0, 1920, 1080),
                new NativeWindowBounds(0, 0, 1920, 1080), 1d)), dispatcher);
        var executor = new GameUiActionExecutor(input);
        var state = new AutoTaskRuntimeState(new AutoTaskRequest { Kind = AutoTaskKind.LoopStage,
            StageTarget = new StageEntryTarget { Map = GameMapType.Logs, Difficulty = StageDifficulty.Easy, Mode = StageMode.Standard } });
        var step = new GameUiNavigationStep { ActionKind = GameUiActionKind.OpenMapSelection, Description = "Play" };
        var play = new VisionControl("play", null, new Rectangle(400, 210, 100, 80), "available", true, default);
        var vision = new VisionSnapshot("recognized", "home", null, [play]);
        var first = GameUiStateService.Observe(vision, 10, DateTimeOffset.UtcNow);
        Assert.True((await executor.ExecuteAsync(step, state, first)).Succeeded);
        await executor.ExecuteAsync(step, state, first);
        await executor.ExecuteAsync(step, state, GameUiStateService.Observe(vision, 11, DateTimeOffset.UtcNow.AddSeconds(1)));
        var move = Assert.Single(dispatcher.Commands, command => command.Type == InputSimulationCommandType.MoveMouseToVirtualDesktop);
        Assert.Equal(450, move.X);
        Assert.Equal(250, move.Y);
    }

    [Fact]
    public void PopupTakesPriorityOverUnderlyingBattle()
    {
        var vision = new VisionSnapshot("recognized", "battle", "golden_bloon_intro", []);
        Assert.Equal(GameUiStateId.StageHint, GameUiStateService.Observe(vision, 1, DateTimeOffset.UtcNow).State);
    }
}
