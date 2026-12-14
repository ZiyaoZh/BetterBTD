using System.Drawing;
using System.Text.Json;
using BetterBTD.Core.AutoTasks.Runtime;
using BetterBTD.Core.AutoTasks.Strategies;
using BetterBTD.Core.Simulator;
using BetterBTD.Helpers;
using BetterBTD.Models;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.GameElements;
using BetterBTD.Models.MyScripts;
using BetterBTD.Services.Tasks.AutoTasks;
using BetterBTD.Services.Tasks.Input;
using BetterBTD.Tests.TestDoubles;
using Btd6.AutoVision;

namespace BetterBTD.Tests.AutoTasks;

public sealed class HeroSelectionFlowTests
{
    [Fact]
    public async Task HeroesPage_ScrollsDownBeforeClicking_WhenTargetCardIsClippedAtBottom()
    {
        var targets = new List<VisionControl>();
        var (executor, state, dispatcher) = CreateBlackBorderNavigation(HeroType.Psi, (_, target) => targets.Add(target));
        var snapshot = CreateHeroSnapshot(
            sequence: 1,
            controls:
            [
                HeroCard("psi", new Rectangle(36, 986, 134, 94), locked: null, previewed: false),
                HeroList("middle"),
                PreviewHero("sauda"),
                SelectHero("select"),
                BackButton()
            ]);

        var result = await executor.ExecuteAsync(state, snapshot);

        Assert.True(result.Succeeded);
        var selected = Assert.Single(targets);
        Assert.Equal("heroList", selected.Id);
        var wheel = Assert.Single(dispatcher.Commands, c => c.Type == InputSimulationCommandType.MouseWheelVertical);
        Assert.Equal(-3, wheel.DeltaY);
        Assert.DoesNotContain(dispatcher.Commands, c => c.Type == InputSimulationCommandType.MouseButtonDown);
    }

    [Fact]
    public async Task HeroesPage_ScrollsUpBeforeClicking_WhenTargetCardIsClippedAtTop()
    {
        var targets = new List<VisionControl>();
        var (executor, state, dispatcher) = CreateBlackBorderNavigation(HeroType.Quincy, (_, target) => targets.Add(target));
        var snapshot = CreateHeroSnapshot(
            sequence: 1,
            controls:
            [
                HeroCard("quincy", new Rectangle(36, 116, 134, 78), locked: null, previewed: false),
                HeroList("middle"),
                PreviewHero("psi"),
                SelectHero("select"),
                BackButton()
            ]);

        var result = await executor.ExecuteAsync(state, snapshot);

        Assert.True(result.Succeeded);
        var selected = Assert.Single(targets);
        Assert.Equal("heroList", selected.Id);
        var wheel = Assert.Single(dispatcher.Commands, c => c.Type == InputSimulationCommandType.MouseWheelVertical);
        Assert.Equal(3, wheel.DeltaY);
        Assert.DoesNotContain(dispatcher.Commands, c => c.Type == InputSimulationCommandType.MouseButtonDown);
    }

    [Fact]
    public async Task HeroesPage_ClicksSelectHero_WhenPreviewHeroAlreadyMatchesTargetEvenIfCardIsClippedAndNotPreviewed()
    {
        var targets = new List<VisionControl>();
        var (executor, state, dispatcher) = CreateBlackBorderNavigation(HeroType.Psi, (_, target) => targets.Add(target));
        var snapshot = CreateHeroSnapshot(
            sequence: 1,
            controls:
            [
                HeroCard("psi", new Rectangle(36, 986, 134, 94), locked: null, previewed: false),
                HeroList("middle"),
                PreviewHero("psi"),
                SelectHero("select"),
                BackButton()
            ]);

        var result = await executor.ExecuteAsync(state, snapshot);

        Assert.True(result.Succeeded);
        var selected = Assert.Single(targets);
        Assert.Equal("selectHero", selected.Id);
        Assert.Contains(dispatcher.Commands, c => c.Type == InputSimulationCommandType.MouseButtonDown);
        Assert.DoesNotContain(dispatcher.Commands, c => c.Type == InputSimulationCommandType.MouseWheelVertical);
    }

    [Fact]
    public async Task HeroesPage_ClicksBackAndMarksHeroSelected_WhenPreviewHeroMatchesAndSelectHeroIsSelected()
    {
        var targets = new List<VisionControl>();
        var (executor, state, _) = CreateBlackBorderNavigation(HeroType.Psi, (_, target) => targets.Add(target));
        var snapshot = CreateHeroSnapshot(
            sequence: 1,
            controls:
            [
                HeroList("top"),
                PreviewHero("psi"),
                SelectHero("selected"),
                BackButton()
            ]);

        var result = await executor.ExecuteAsync(state, snapshot);

        Assert.True(result.Succeeded);
        var selected = Assert.Single(targets);
        Assert.Equal("back", selected.Id);
        Assert.True(state.TryGetProperty<bool>(BlackBorderAutoTaskStateKeys.HeroSelected, out var heroSelected) && heroSelected);
    }

    [Fact]
    public async Task HeroesPage_Fails_WhenTargetHeroCardIsLocked()
    {
        var (executor, state, dispatcher) = CreateBlackBorderNavigation(HeroType.Psi);
        var snapshot = CreateHeroSnapshot(
            sequence: 1,
            controls:
            [
                HeroCard("psi", new Rectangle(36, 818, 134, 168), locked: true, previewed: true),
                HeroList("bottom"),
                PreviewHero("psi"),
                BackButton()
            ]);

        var result = await executor.ExecuteAsync(state, snapshot);

        Assert.False(result.Succeeded);
        Assert.Contains("locked", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(dispatcher.Commands);
    }

    [Fact]
    public async Task HeroesPage_ClicksTargetCard_WhenClippedAtBottomButListAlreadyAtBottom()
    {
        var targets = new List<VisionControl>();
        var (executor, state, dispatcher) = CreateBlackBorderNavigation(HeroType.Psi, (_, target) => targets.Add(target));
        var snapshot = CreateHeroSnapshot(
            sequence: 1,
            controls:
            [
                HeroCard("psi", new Rectangle(36, 986, 134, 94), locked: null, previewed: false),
                HeroList("bottom"),
                PreviewHero("sauda"),
                SelectHero("select"),
                BackButton()
            ]);

        var result = await executor.ExecuteAsync(state, snapshot);

        Assert.True(result.Succeeded);
        var selected = Assert.Single(targets);
        Assert.Equal("heroCard", selected.Id);
        Assert.Equal("psi", selected.InstanceId);
        Assert.Contains(dispatcher.Commands, c => c.Type == InputSimulationCommandType.MouseButtonDown);
        Assert.DoesNotContain(dispatcher.Commands, c => c.Type == InputSimulationCommandType.MouseWheelVertical);
    }

    private static (GameUiActionExecutor Executor, AutoTaskRuntimeState State, RecordingInputSimulationCommandDispatcher Dispatcher)
        CreateBlackBorderNavigation(HeroType hero, Action<GameUiSnapshot, VisionControl>? targetSelected = null)
    {
        var dispatcher = new RecordingInputSimulationCommandDispatcher();
        var input = new ScriptInputSimulationService(new FakeScriptInputSimulationEnvironment(
            new GameWindowInfo((nint)123, "test", new NativeWindowBounds(0, 0, 1920, 1080),
                new NativeWindowBounds(0, 0, 1920, 1080), 1d)), dispatcher);
        var executor = new GameUiActionExecutor(input);
        var target = new StageEntryTarget
        {
            Map = GameMapType.Logs,
            Difficulty = StageDifficulty.Easy,
            Mode = StageMode.Standard
        };
        var state = new AutoTaskRuntimeState(new AutoTaskRequest
        {
            Kind = AutoTaskKind.BlackBorder,
            StageTarget = target
        })
        {
            NavigationTargetSelected = targetSelected
        };
        state.SetProperty(BlackBorderAutoTaskStateKeys.ResolvedScriptContext, new BlackBorderAutoTaskScriptContext
        {
            Category = BlackBorderMapCategory.Beginner,
            Target = target,
            Hero = hero,
            FilePath = "test.btd"
        });
        return (executor, state, dispatcher);
    }

    private static GameUiSnapshot CreateHeroSnapshot(long sequence, IReadOnlyList<VisionControl> controls) =>
        GameUiStateService.Observe(
            new VisionSnapshot("recognized", "heroes", null, controls),
            sequence,
            DateTimeOffset.UnixEpoch.AddSeconds(sequence));

    private static VisionControl HeroCard(string heroId, Rectangle bounds, bool? locked, bool previewed) =>
        new("heroCard", heroId, bounds, "available", true,
            JsonSerializer.SerializeToElement(new { locked, previewed }));

    private static VisionControl HeroList(string position) =>
        new("heroList", null, new Rectangle(36, 116, 436, 964), "available", false,
            JsonSerializer.SerializeToElement(position));

    private static VisionControl PreviewHero(string heroId) =>
        new("previewHero", null, new Rectangle(653, 20, 269, 77), "available", false,
            JsonSerializer.SerializeToElement(heroId));

    private static VisionControl SelectHero(string state) =>
        new("selectHero", null, new Rectangle(966, 565, 298, 102),
            state == "select" ? "available" : "disabled", state == "select",
            JsonSerializer.SerializeToElement(state));

    private static VisionControl BackButton() =>
        new("back", null, new Rectangle(19, 10, 106, 106), "available", true, default);
}
