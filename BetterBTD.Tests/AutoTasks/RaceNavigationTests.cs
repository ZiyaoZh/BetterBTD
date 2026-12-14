using System.Drawing;
using Btd6.AutoVision;
using BetterBTD.Helpers;
using BetterBTD.Models;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.GameElements;
using BetterBTD.Services.Tasks.AutoTasks;
using BetterBTD.Services.Tasks.Input;
using BetterBTD.Tests.TestDoubles;

namespace BetterBTD.Tests.AutoTasks;

public sealed class RaceNavigationTests
{
    private readonly List<string> _clicks = [];
    private readonly GameUiActionExecutor _executor;
    private readonly AutoTaskRuntimeState _state;
    private long _sequence;

    public RaceNavigationTests()
    {
        var input = new ScriptInputSimulationService(new FakeScriptInputSimulationEnvironment(
            new GameWindowInfo((nint)123, "test", new NativeWindowBounds(0, 0, 1920, 1080),
                new NativeWindowBounds(0, 0, 1920, 1080), 1d)), new RecordingInputSimulationCommandDispatcher());
        _executor = new GameUiActionExecutor(input);
        _state = CreateState(AutoTaskKind.Race);
    }

    private AutoTaskRuntimeState CreateState(AutoTaskKind kind) =>
        new(new AutoTaskRequest
        {
            Kind = kind,
            StageTarget = new StageEntryTarget { Map = GameMapType.Logs, Difficulty = StageDifficulty.Easy, Mode = StageMode.Standard }
        })
        {
            NavigationTargetSelected = (_, target) => _clicks.Add(target.Id)
        };

    [Theory]
    [InlineData("race-event.jpg", GameUiStateId.EventDetails, "start")]
    [InlineData("race-pass.jpg", GameUiStateId.EventDetails, "start")]
    [InlineData("race-intro.png", GameUiStateId.StageHint, "dismiss")]
    [InlineData("race-pause-pass.jpg", GameUiStateId.StageSettings, "retryRace")]
    [InlineData("race-defeat-pass.jpg", GameUiStateId.Defeat, "retryRace")]
    [InlineData("race-victory.jpg", GameUiStateId.Victory, "retryRace")]
    [InlineData("race-victory-paid.jpg", GameUiStateId.Victory, "retryRace")]
    public async Task RaceScreens_UseObservedControlAndRequireNewFrame(string fixture, GameUiStateId expected, string action)
    {
        using var frame = new Bitmap(Path.Combine(AppContext.BaseDirectory, "Vision", "Fixtures", fixture));
        var snapshot = Observe(new VisionReader().Read(frame));
        Assert.Equal(expected, snapshot.State);
        _state.SetProperty(RaceAutoTaskStateKeys.NavigationAction, action);
        Assert.True((await _executor.ExecuteAsync(_state, snapshot)).Succeeded);
        Assert.True(_state.TryGetProperty<bool>(RaceAutoTaskStateKeys.EntryPending, out var pending) && pending);
        Assert.False(GameUiActionExecutor.IsFrameAfterLastInput(_state, snapshot));
        await _executor.ExecuteAsync(_state, snapshot);
        Assert.Equal(action, Assert.Single(_clicks));
    }

    [Fact]
    public async Task OtherStageTasks_ReturnFromRaceWithoutAcceptingEntry()
    {
        var state = CreateState(AutoTaskKind.LoopStage);
        await _executor.ExecuteAsync(state, Frame("event_race", null, "back", "start"));
        await _executor.ExecuteAsync(state, Frame("battle", "race_intro", "dismiss"));
        await _executor.ExecuteAsync(state, Frame("battle", null, "pause", "nextRound"));
        await _executor.ExecuteAsync(state, Frame("pause", null, "home", "retryRace"));
        Assert.Equal(["back", "dismiss", "pause", "home"], _clicks);
        Assert.False(state.TryGetProperty<bool>(RaceAutoTaskStateKeys.EntryPending, out _));
    }

    [Theory]
    [InlineData("defeat")]
    [InlineData("victory")]
    public async Task PaidRetryAndConfirmation_AreSentOnceEvenAcrossSharedPopups(string page)
    {
        await Act("retryRace", page, null, "retryRace", "racePass", "monkeyMoneyShop");
        await Act("retryRace", page, null, "retryRace");
        await Act("confirm", page, "race_retry_confirm", "confirm", "cancel");
        await Act("confirm", null, "race_results", "dismiss");
        await Act("confirm", page, "race_retry_confirm", "confirm");
        await Act("retryRace", page, null, "retryRace");
        Assert.Equal(["retryRace", "confirm", "dismiss"], _clicks);

        _state.RemoveProperty(RaceAutoTaskStateKeys.EntryPending);
        await Act("retryRace", page, null, "retryRace");
        Assert.Equal(["retryRace", "confirm", "dismiss", "retryRace"], _clicks);
    }

    [Theory]
    [InlineData("confirm", "defeat", "continue_confirm")]
    [InlineData("confirm", "defeat", "monkey_money_insufficient")]
    [InlineData("confirm", "easy", "overwrite_save")]
    [InlineData("confirm", "defeat", "unrecognized_popup")]
    [InlineData("confirm", "battle", "battle_map_confirm")]
    [InlineData("racePass", "event_race", null)]
    [InlineData("monkeyMoneyShop", "defeat", null)]
    [InlineData("retryRace", "battle", null)]
    public async Task UnrelatedActions_NeverAuthorizeEntry(string action, string page, string? popup)
    {
        await Act(action, page, popup, action);
        Assert.Empty(_clicks);
        Assert.False(_state.TryGetProperty<bool>(RaceAutoTaskStateKeys.EntryPending, out _));
    }

    [Fact]
    public async Task ReturnHome_HandlesUnlinkedBattleAndMapSearch()
    {
        await Act("backToHome", "battle", "battle_map_confirm", "confirm", "cancel");
        await Act("backToHome", "battle", null, "pause");
        await Act("backToHome", "pause", null, "home", "retryRace", "resume");
        await Act("backToHome", "maps", null, "closeSearch", "back");
        await Act("backToHome", "maps", null, "back");
        await Act("race", "home", null, "race", "play");
        Assert.Equal(["cancel", "pause", "home", "closeSearch", "back", "race"], _clicks);
        Assert.False(_state.TryGetProperty<bool>(RaceAutoTaskStateKeys.EntryPending, out _));
    }

    private async Task Act(string action, string? page, string? popup, params string[] ids)
    {
        _state.SetProperty(RaceAutoTaskStateKeys.NavigationAction, action);
        await _executor.ExecuteAsync(_state, Frame(page, popup, ids));
    }

    private GameUiSnapshot Frame(string? page, string? popup, params string[] ids)
    {
        var controls = ids.Select(id => new VisionControl(id, null, new Rectangle(50, 50, 80, 80),
            "available", true, default)).ToArray();
        return Observe(new VisionSnapshot("recognized", page, popup, controls));
    }

    private GameUiSnapshot Observe(VisionSnapshot vision) =>
        GameUiStateService.Observe(vision, ++_sequence, DateTimeOffset.UtcNow.AddSeconds(3 * _sequence));
}
