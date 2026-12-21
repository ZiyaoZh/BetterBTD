using BetterBTD.Core.Config;
using BetterBTD.Core.ScriptExecution.Handlers;
using BetterBTD.Core.ScriptExecution.Runtime;
using BetterBTD.Models.ScriptEditor;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Tests.TestDoubles;
using System.Windows.Input;
using WpfPoint = System.Windows.Point;

namespace BetterBTD.Tests.ScriptExecution.Handlers;

public sealed class PlaceMonkeyInstructionHandlerTests
{
    [Fact]
    public async Task PlacementCycle_WaitingForPlacementAcrossRounds_UsesNewRoundAtClick()
    {
        var input = new RecordingScriptInputService();
        var context = TestScriptExecutionContextFactory.Create(new ScriptInstructionDocument
        {
            CommandType = nameof(ScriptCommandType.PlaceMonkey),
            SelectedMonkeyTower = "DartMonkey",
            MonkeyBindingId = "dart",
            PositionX = 100,
            PositionY = 101,
            AdditionalCoordinates = [new(200, 201)]
        }, new ScriptExecutionRuntimeServices
        {
            Capture = new NullScriptCaptureService(),
            Input = input,
            GameStageState = new QueueGameStageStateService(
            [
                new GameStageStateSnapshot { IsPlacingMonkey = false },
                new GameStageStateSnapshot { IsPlacingMonkey = false },
                new GameStageStateSnapshot { IsPlacingMonkey = false, Round = 2, IsWaitingForRoundStart = false },
                new GameStageStateSnapshot { IsPlacingMonkey = true, Round = 3, IsWaitingForRoundStart = false },
                new GameStageStateSnapshot { IsPlacingMonkey = false, Round = 3, IsWaitingForRoundStart = false }
            ])
        });

        await new PlaceMonkeyInstructionHandler().HandleAsync(context, CancellationToken.None);
        Assert.Equal(new WpfPoint(100, 101), Assert.Single(input.MovedCoordinates));
        Assert.Equal(new WpfPoint(200, 201), Assert.Single(input.Clicks).Coordinate);
    }

    [Theory]
    [InlineData("Hero:Etienne")]
    [InlineData("DartMonkey")]
    public async Task PlacementCycle_HiddenRoundDuringPlacement_UsesLastVisibleRound(string tower)
    {
        var input = new RecordingScriptInputService();
        var context = TestScriptExecutionContextFactory.Create(new ScriptInstructionDocument
        {
            CommandType = nameof(ScriptCommandType.PlaceMonkey),
            SelectedMonkeyTower = tower,
            MonkeyBindingId = "dart",
            PositionX = 100,
            PositionY = 101,
            AdditionalCoordinates = [new(200, 201)]
        }, new ScriptExecutionRuntimeServices
        {
            Capture = new NullScriptCaptureService(),
            Input = input,
            GameStageState = new QueueGameStageStateService(
            [
                new GameStageStateSnapshot { IsPlacingMonkey = false },
                new GameStageStateSnapshot { IsPlacingMonkey = false },
                new GameStageStateSnapshot { IsPlacingMonkey = false, Round = 2, IsWaitingForRoundStart = false },
                new GameStageStateSnapshot { IsPlacingMonkey = false, Round = 3, IsWaitingForRoundStart = false },
                new GameStageStateSnapshot { IsPlacingMonkey = true },
                new GameStageStateSnapshot { IsPlacingMonkey = false, Round = 3, IsWaitingForRoundStart = false }
            ])
        });

        await new PlaceMonkeyInstructionHandler().HandleAsync(context, CancellationToken.None);
        Assert.Contains(new WpfPoint(100, 101), input.MovedCoordinates);
        Assert.Equal(new WpfPoint(200, 201), Assert.Single(input.Clicks).Coordinate);
    }

    [Fact]
    public async Task PlacementCycle_AutoStartOff_SameDisplayedRoundMovesPlatformOnlyAfterPlay()
    {
        var placement = new ScriptInstructionDocument
        {
            CommandType = nameof(ScriptCommandType.PlaceMonkey),
            PositionX = 100,
            PositionY = 101,
            AdditionalCoordinates = [new(200, 201), new(300, 301), new(400, 401)]
        };
        var context = TestScriptExecutionContextFactory.Create(placement, new ScriptExecutionRuntimeServices
        {
            Capture = new NullScriptCaptureService(),
            Input = new RecordingScriptInputService(),
            GameStageState = new QueueGameStageStateService(
            [
                new GameStageStateSnapshot { Round = 28 },
                new GameStageStateSnapshot { Round = 28, IsWaitingForRoundStart = true },
                new GameStageStateSnapshot { Round = 28, IsWaitingForRoundStart = false },
                new GameStageStateSnapshot { Round = 29, IsWaitingForRoundStart = true }
            ])
        });

        foreach (var x in new[] { 400, 100, 100 })
        {
            var point = await ScriptInstructionHandlerSupport.ResolvePlacementAsync(context, placement, CancellationToken.None);
            Assert.Equal(new WpfPoint(x, x + 1), point);
        }
    }

    [Fact]
    public async Task PlacementCycle_MidScriptStart_SellsAtCurrentPoint()
    {
        var input = new RecordingScriptInputService();
        var context = TestScriptExecutionContextFactory.Create(
        [
            new ScriptInstructionDocument
            {
                CommandType = nameof(ScriptCommandType.PlaceMonkey),
                SelectedMonkeyTower = "DartMonkey",
                MonkeyBindingId = "dart",
                MonkeyObjectId = "Tower:DartMonkey:1",
                PositionX = 100,
                PositionY = 101,
                AdditionalCoordinates = [new(200, 201)]
            },
            new ScriptInstructionDocument
            {
                CommandType = nameof(ScriptCommandType.SellMonkey),
                TargetMonkeyBindingId = "dart",
                MonkeyPanelDetectionEnabled = false,
                SellDetectionEnabled = false
            }
        ], 1, new ScriptExecutionRuntimeServices
        {
            Capture = new NullScriptCaptureService(),
            Input = input,
            GameStageState = new QueueGameStageStateService([new GameStageStateSnapshot { Round = 6, IsWaitingForRoundStart = true }])
        });

        BetterBTD.Core.ScriptExecution.ScriptExecutionRuntimeContextBuilder.Build(context.TaskFlow, context.State, 1);
        await new SellMonkeyInstructionHandler().HandleAsync(context, CancellationToken.None);
        Assert.Contains(input.Clicks, click => click.Coordinate == new WpfPoint(200, 201));
    }

    [Theory]
    [InlineData(3, 100)]
    [InlineData(4, 200)]
    [InlineData(8, 300)]
    public async Task PlacementCycle_UsesRoundRemainderAndRefreshesAfterPlacement(int round, int x)
    {
        var input = new RecordingScriptInputService();
        var stage = new QueueGameStageStateService(
            [new GameStageStateSnapshot { IsPlacingMonkey = false },
             new GameStageStateSnapshot { IsPlacingMonkey = false },
             new GameStageStateSnapshot { IsPlacingMonkey = false, Round = round, IsWaitingForRoundStart = false },
             new GameStageStateSnapshot { Round = 6, IsWaitingForRoundStart = false }]);
        var placement = new ScriptInstructionDocument
        {
            CommandType = nameof(ScriptCommandType.PlaceMonkey),
            SelectedMonkeyTower = "DartMonkey",
            MonkeyBindingId = "dart",
            PlacementDetectionEnabled = false,
            PositionX = 100,
            PositionY = 101,
            AdditionalCoordinates = [new(200, 201), new(300, 301)]
        };
        var context = TestScriptExecutionContextFactory.Create(placement, new ScriptExecutionRuntimeServices
        {
            Capture = new NullScriptCaptureService(),
            Input = input,
            GameStageState = stage
        });

        await new PlaceMonkeyInstructionHandler().HandleAsync(context, CancellationToken.None);
        Assert.Equal(new WpfPoint(x, x + 1), Assert.Single(input.Clicks).Coordinate);
        Assert.True(context.State.TryGetMonkeyState("dart", out var monkey));
        await ScriptInstructionHandlerSupport.RefreshCoordinateAsync(context, monkey, CancellationToken.None);
        Assert.Equal(new WpfPoint(100, 101), monkey.LastKnownCoordinate);

        monkey.OverrideCoordinate(new WpfPoint(400, 401));
        await ScriptInstructionHandlerSupport.RefreshCoordinateAsync(context, monkey, CancellationToken.None);
        Assert.Equal(new WpfPoint(400, 401), monkey.LastKnownCoordinate);
    }

    [Fact]
    public async Task HandleAsync_PlacementModeNotActiveYet_RepeatsHotkeyUntilPlacementModeAppears()
    {
        var input = new RecordingScriptInputService();
        var runtimeServices = new ScriptExecutionRuntimeServices
        {
            Capture = new NullScriptCaptureService(),
            Input = input,
            GameStageState = new QueueGameStageStateService(
            [
                new GameStageStateSnapshot { IsPlacingMonkey = false },
                new GameStageStateSnapshot { IsPlacingMonkey = false },
                new GameStageStateSnapshot { IsPlacingMonkey = false },
                new GameStageStateSnapshot { IsPlacingMonkey = false },
                new GameStageStateSnapshot { IsPlacingMonkey = true },
                new GameStageStateSnapshot { IsPlacingMonkey = false }
            ])
        };

        var instruction = new ScriptInstructionDocument
        {
            CommandType = ScriptCommandType.PlaceMonkey.ToString(),
            SelectedMonkeyTower = "DartMonkey",
            MonkeyBindingId = "dart-bind",
            PositionX = 120,
            PositionY = 240,
            PlacementAttemptIntervalMilliseconds = 10,
            PlacementAdjustmentAttemptIntervalMilliseconds = 10
        };

        var monkeyObjects = new[]
        {
            new ScriptMonkeyObjectDocument
            {
                BindingId = "dart-bind",
                ObjectId = "Tower:DartMonkey",
                SelectionCode = "DartMonkey",
                PlacementOrder = 1
            }
        };

        var context = TestScriptExecutionContextFactory.Create(instruction, runtimeServices, monkeyObjects);
        var handler = new PlaceMonkeyInstructionHandler();

        await handler.HandleAsync(context, CancellationToken.None);

        Assert.Equal(3, input.PressedHotkeys.Count);
        Assert.All(input.PressedHotkeys, hotkey => Assert.Equal(KeyId.Q, hotkey.Key));
        Assert.Equal(new[] { new WpfPoint(120, 240) }, input.MovedCoordinates);

        var click = Assert.Single(input.Clicks);
        Assert.Equal(new WpfPoint(120, 240), click.Coordinate);
        Assert.Equal(1, click.ClickCount);
    }

    [Fact]
    public async Task HandleAsync_HeroSelection_IgnoresHeroAvailabilityCheckAndUsesHeroHotkey()
    {
        var expectedHeroHotkey = new HotkeyBinding
        {
            Modifiers = ModifierKeys.Alt,
            Key = KeyId.U
        };

        using var _ = new KeyBindingOverrideScope(expectedHeroHotkey);

        var input = new RecordingScriptInputService();
        var runtimeServices = new ScriptExecutionRuntimeServices
        {
            Capture = new NullScriptCaptureService(),
            Input = input,
            GameStageState = new QueueGameStageStateService(
            [
                // The initial cleanup and the attempt's cleanup each consume an idle frame.
                new GameStageStateSnapshot { IsPlacingMonkey = false },
                new GameStageStateSnapshot { IsPlacingMonkey = false },
                new GameStageStateSnapshot { IsPlacingMonkey = true },
                new GameStageStateSnapshot { IsPlacingMonkey = false }
            ])
        };

        var instruction = new ScriptInstructionDocument
        {
            CommandType = ScriptCommandType.PlaceMonkey.ToString(),
            SelectedMonkeyTower = "Hero:Geraldo",
            MonkeyBindingId = "hero-bind",
            PositionX = 120,
            PositionY = 240,
            PlacementAttemptIntervalMilliseconds = 10,
            PlacementAdjustmentAttemptIntervalMilliseconds = 10
        };

        var monkeyObjects = new[]
        {
            new ScriptMonkeyObjectDocument
            {
                BindingId = "hero-bind",
                ObjectId = "Hero:Geraldo",
                SelectionCode = "Hero:Geraldo",
                PlacementOrder = 1
            }
        };

        var context = TestScriptExecutionContextFactory.Create(instruction, runtimeServices, monkeyObjects);
        var handler = new PlaceMonkeyInstructionHandler();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await handler.HandleAsync(context, timeout.Token);

        Assert.Single(input.PressedHotkeys);
        Assert.All(input.PressedHotkeys, pressedHotkey =>
        {
            Assert.Equal(expectedHeroHotkey.Modifiers, pressedHotkey.Modifiers);
            Assert.Equal(expectedHeroHotkey.Key, pressedHotkey.Key);
        });

        Assert.Equal(
        [
            new WpfPoint(120, 240),
            new WpfPoint(120, 240)
        ], input.MovedCoordinates);

        var click = Assert.Single(input.Clicks);
        Assert.Equal(new WpfPoint(120, 240), click.Coordinate);
        Assert.Equal(1, click.ClickCount);

        Assert.True(context.State.TryGetMonkeyState("hero-bind", out var monkeyState));
        Assert.Equal("Hero:Geraldo", monkeyState.SelectionCode);
        Assert.Equal("Hero:Geraldo", monkeyState.ObjectId);
        Assert.NotNull(monkeyState.LastKnownCoordinate);
        Assert.Equal(120, monkeyState.LastKnownCoordinate!.Value.X);
        Assert.Equal(240, monkeyState.LastKnownCoordinate!.Value.Y);
    }

    [Fact]
    public async Task HandleAsync_PlacementDetectionDisabled_PressesAndClicksOnceWithoutStateVerification()
    {
        var input = new RecordingScriptInputService();
        var runtimeServices = new ScriptExecutionRuntimeServices
        {
            Capture = new NullScriptCaptureService(),
            Input = input,
            GameStageState = new QueueGameStageStateService(
            [
                new GameStageStateSnapshot { IsPlacingMonkey = false },
                new GameStageStateSnapshot { IsPlacingMonkey = false }
            ])
        };

        var instruction = new ScriptInstructionDocument
        {
            CommandType = ScriptCommandType.PlaceMonkey.ToString(),
            SelectedMonkeyTower = "DartMonkey",
            MonkeyBindingId = "dart-bind",
            MonkeyObjectId = "Tower:DartMonkey",
            PositionX = 120,
            PositionY = 240,
            PlacementDetectionEnabled = false,
            PlacementFailureAdjustmentEnabled = true
        };

        var monkeyObjects = new[]
        {
            new ScriptMonkeyObjectDocument
            {
                BindingId = "dart-bind",
                ObjectId = "Tower:DartMonkey",
                SelectionCode = "DartMonkey",
                PlacementOrder = 1
            }
        };

        var context = TestScriptExecutionContextFactory.Create(instruction, runtimeServices, monkeyObjects);
        var handler = new PlaceMonkeyInstructionHandler();

        await handler.HandleAsync(context, CancellationToken.None);

        Assert.Single(input.PressedHotkeys);
        Assert.Equal(KeyId.Q, input.PressedHotkeys[0].Key);
        Assert.Equal(new[] { new WpfPoint(120, 240) }, input.MovedCoordinates);

        var click = Assert.Single(input.Clicks);
        Assert.Equal(new WpfPoint(120, 240), click.Coordinate);
        Assert.Equal(1, click.ClickCount);

        Assert.True(context.State.TryGetMonkeyState("dart-bind", out var monkeyState));
        Assert.NotNull(monkeyState.LastKnownCoordinate);
        Assert.Equal(120, monkeyState.LastKnownCoordinate!.Value.X);
        Assert.Equal(240, monkeyState.LastKnownCoordinate!.Value.Y);
    }
}
