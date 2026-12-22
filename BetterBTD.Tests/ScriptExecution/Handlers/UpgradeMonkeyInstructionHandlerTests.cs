using BetterBTD.Core.Config;
using BetterBTD.Core.ScriptExecution;
using BetterBTD.Core.ScriptExecution.Handlers;
using BetterBTD.Core.ScriptExecution.Runtime;
using BetterBTD.Models.GameElements;
using BetterBTD.Models.ScriptEditor;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Tests.TestDoubles;
using WpfPoint = System.Windows.Point;

namespace BetterBTD.Tests.ScriptExecution.Handlers;

public sealed class UpgradeMonkeyInstructionHandlerTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConfirmedUpgrade_DoesNotReselectDuringFurtherPressesOnSamePanel(bool split)
    {
        var input = new RecordingScriptInputService();
        var run = new DeploymentRun(new("test", "v1", [], [], []), cooperative: true);
        var services = new ScriptExecutionRuntimeServices
        {
            Capture = new NullScriptCaptureService(), Input = input,
            GameStageState = new QueueGameStageStateService([])
            {
                SnapshotFactory = () => new GameStageStateSnapshot
                {
                    IsInLevel = true, IsPlacingMonkey = false,
                    LeftUpgradePanel = new() { IsVisible = false },
                    RightUpgradePanel = new()
                    {
                        IsVisible = input.Clicks.Count > input.PressedKeys.Count,
                        TopPathLevel = input.PressedHotkeys.Count switch
                        {
                            0 => 0,
                            >= 8 when !split => 2,
                            _ => 1
                        },
                        BottomPathLevel = input.PressedHotkeys.Count >= 8 ? 1 : 0
                    }
                }
            }
        };
        ScriptInstructionDocument Upgrade(string path, int count) => new()
        {
            CommandType = "UpgradeMonkey", TargetMonkeyBindingId = "tower", UpgradePath = path,
            UpgradeCount = count, UpgradeOperationIntervalMilliseconds = 50
        };
        ScriptInstructionDocument[] instructions = split
            ? [Upgrade("Top", 1), Upgrade("Bottom", 1)]
            : [Upgrade("Top", 2)];
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var handler = new UpgradeMonkeyInstructionHandler();
        for (var index = 0; index < instructions.Length; index++)
        {
            var context = TestScriptExecutionContextFactory.Create(instructions, index, services,
                [new ScriptMonkeyObjectDocument { BindingId = "tower", ObjectId = "Tower:Druid", SelectionCode = "Druid" }],
                deployment: run);
            context.State.UpsertMonkeyState("tower", "Tower:Druid", "Druid", 1).LastKnownCoordinate = new WpfPoint(124, 240);
            await handler.HandleAsync(context, timeout.Token);
            Assert.Equal(index + 1 < instructions.Length, run.CurrentPanelUpgradeConfirmed);
        }
        Assert.Equal(8, input.PressedHotkeys.Count);
        Assert.Single(input.Clicks);
        Assert.Single(input.PressedKeys);
    }

    [Theory]
    [InlineData(true, 5, 2)]
    [InlineData(false, 6, 1)]
    public async Task UnchangedReadablePanel_ReselectsRuntimePointOnlyInCooperativeMode(
        bool cooperative, int presses, int clicks)
    {
        var input = new RecordingScriptInputService();
        var services = new ScriptExecutionRuntimeServices
        {
            Capture = new NullScriptCaptureService(), Input = input,
            GameStageState = new QueueGameStageStateService([])
            {
                SnapshotFactory = () => new GameStageStateSnapshot
                {
                    IsInLevel = true, IsPlacingMonkey = false,
                    LeftUpgradePanel = new() { IsVisible = false },
                    RightUpgradePanel = new()
                    {
                        IsVisible = input.Clicks.Count > input.PressedKeys.Count,
                        TopPathLevel = input.Clicks.Count >= 2 || input.PressedHotkeys.Count >= 6 ? 1 : 0
                    }
                }
            }
        };
        var instruction = new ScriptInstructionDocument
        {
            CommandType = "UpgradeMonkey", TargetMonkeyBindingId = "tower", UpgradePath = "Top",
            UpgradeCount = 1, UpgradeOperationIntervalMilliseconds = 50
        };
        var context = TestScriptExecutionContextFactory.Create(instruction, services,
            [new ScriptMonkeyObjectDocument { BindingId = "tower", ObjectId = "Tower:Druid", SelectionCode = "Druid" }],
            deployment: cooperative ? new DeploymentRun(new("test", "v1", [], [], []), cooperative: true) : null);
        var target = new WpfPoint(124, 240);
        context.State.UpsertMonkeyState("tower", "Tower:Druid", "Druid", 1).LastKnownCoordinate = target;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await new UpgradeMonkeyInstructionHandler().HandleAsync(context, timeout.Token);
        Assert.Equal(presses, input.PressedHotkeys.Count);
        Assert.Equal(clicks, input.Clicks.Count);
        Assert.All(input.Clicks, c => Assert.Equal(target, c.Coordinate));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true, true)]
    [InlineData(true, false, false, false)]
    [InlineData(false, false, false, false)]
    public async Task TowerUpgradeWaitsForPlacementAndReselectsWithoutUpgradingHero(
        bool hero, bool recovers, bool firstClickClosesPanel = false, bool cooperative = true)
    {
        var input = new RecordingScriptInputService();
        var time = DateTimeOffset.UtcNow;
        GameStageStateSnapshot Panel(int index, int? level, bool wrong) => new()
        {
            CapturedAt = time.AddMilliseconds(index * 100),
            IsInLevel = true,
            IsPlacingMonkey = false,
            RightUpgradePanel = new()
            {
                IsVisible = true,
                IsHeroPanel = wrong && hero,
                TopPathLevel = level
            }
        };
        var frames = new List<GameStageStateSnapshot> { new() };
        for (var i = 0; i < (recovers ? 11 : 32); i++)
            frames.Add(Panel(i, hero ? 0 : null, true));
        if (firstClickClosesPanel)
        {
            for (var i = 11; i < 21; i++)
                frames.Add(new GameStageStateSnapshot
                {
                    CapturedAt = time.AddMilliseconds(i * 100),
                    IsInLevel = true,
                    IsPlacingMonkey = false,
                    LeftUpgradePanel = new() { IsVisible = false },
                    RightUpgradePanel = new() { IsVisible = false }
                });
        }
        if (recovers)
        {
            frames.Add(Panel(22, 0, false));
            frames.Add(Panel(23, 1, false));
        }
        var services = new ScriptExecutionRuntimeServices
        {
            Capture = new NullScriptCaptureService(),
            Input = input,
            GameStageState = new QueueGameStageStateService(frames)
        };
        var instruction = new ScriptInstructionDocument
        {
            CommandType = ScriptCommandType.UpgradeMonkey.ToString(),
            TargetMonkeyBindingId = "druid",
            TargetMonkeyObjectId = "Tower:Druid",
            UpgradePath = UpgradePathType.Top.ToString(),
            UpgradeCount = 1,
            UpgradeOperationIntervalMilliseconds = 0
        };
        var context = TestScriptExecutionContextFactory.Create(instruction, services,
            [new ScriptMonkeyObjectDocument { BindingId = "druid", ObjectId = "Tower:Druid", SelectionCode = "Druid", PlacementOrder = 1 }],
            deployment: cooperative ? new DeploymentRun(new("test", "v1", [], [], []), cooperative: true) : null);
        var target = new WpfPoint(120, 240);
        context.State.UpsertMonkeyState("druid", "Tower:Druid", "Druid", 1).LastKnownCoordinate = target;
        var handler = new UpgradeMonkeyInstructionHandler();
        if (recovers)
        {
            await handler.HandleAsync(context, CancellationToken.None);
            Assert.Single(input.PressedHotkeys);
            Assert.Equal(firstClickClosesPanel ? 3 : 2, input.Clicks.Count);
        }
        else
        {
            await Assert.ThrowsAsync<ScriptExecutionException>(() => handler.HandleAsync(context, CancellationToken.None));
            Assert.Empty(input.PressedHotkeys);
            Assert.Equal(cooperative ? 3 : 1, input.Clicks.Count);
            Assert.Empty(input.PressedKeys);
        }
        Assert.All(input.Clicks, click => Assert.Equal(target, click.Coordinate));
    }

    [Theory]
    [InlineData("Hero:Geraldo")]
    [InlineData("Hero:Geraldo:2")]
    public async Task HandleAsync_HeroUpgrade_PressesHotkeyWithoutDetectionAndClosesPanel(string objectId)
    {
        var input = new RecordingScriptInputService();
        var runtimeServices = new ScriptExecutionRuntimeServices
        {
            Capture = new NullScriptCaptureService(),
            Input = input,
            GameStageState = new QueueGameStageStateService([])
        };

        var instruction = new ScriptInstructionDocument
        {
            CommandType = ScriptCommandType.UpgradeMonkey.ToString(),
            TargetMonkeyBindingId = "hero-bind",
            TargetMonkeyObjectId = objectId,
            UpgradeCount = 3,
            UpgradeOperationIntervalMilliseconds = 0
        };

        var monkeyObjects = new[]
        {
            new ScriptMonkeyObjectDocument
            {
                BindingId = "hero-bind",
                ObjectId = objectId,
                SelectionCode = "Hero:Geraldo",
                PlacementOrder = 1
            }
        };

        var context = TestScriptExecutionContextFactory.Create(instruction, runtimeServices, monkeyObjects);
        var handler = new UpgradeMonkeyInstructionHandler();

        await handler.HandleAsync(context, CancellationToken.None);

        Assert.Single(input.PressedHotkeys);
        Assert.Equal(KeyId.U, input.PressedHotkeys[0].Key);
        Assert.Empty(input.Clicks);
        Assert.Equal(
        [
            KeyId.Comma,
            KeyId.Comma,
            KeyId.Comma,
            KeyId.Escape
        ], input.PressedKeys);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HandleAsync_TowerUpgrade_RetriesUnreadableLevelsOrMissingPanelWithoutReclicking(bool visibleAfterPress)
    {
        var input = new RecordingScriptInputService();
        var runtimeServices = new ScriptExecutionRuntimeServices
        {
            Capture = new NullScriptCaptureService(),
            Input = input,
            GameStageState = new QueueGameStageStateService(
            [
                new GameStageStateSnapshot(),
                new GameStageStateSnapshot { RightUpgradePanel = new GameStageUpgradePanelState { IsVisible = true } },
                new GameStageStateSnapshot
                {
                    RightUpgradePanel = new GameStageUpgradePanelState
                    {
                        IsVisible = true,
                        TopPathLevel = 0,
                        MiddlePathLevel = 0,
                        BottomPathLevel = 0
                    }
                },
                new GameStageStateSnapshot { RightUpgradePanel = new GameStageUpgradePanelState { IsVisible = visibleAfterPress } },
                new GameStageStateSnapshot
                {
                    RightUpgradePanel = new GameStageUpgradePanelState
                    {
                        IsVisible = true,
                        TopPathLevel = 1,
                        MiddlePathLevel = 0,
                        BottomPathLevel = 0
                    }
                }
            ])
        };

        var instruction = new ScriptInstructionDocument
        {
            CommandType = ScriptCommandType.UpgradeMonkey.ToString(),
            TargetMonkeyBindingId = "dart-bind",
            TargetMonkeyObjectId = "Tower:DartMonkey",
            UpgradePath = UpgradePathType.Top.ToString(),
            UpgradeCount = 1,
            UpgradeOperationIntervalMilliseconds = 0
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
        context.State.UpsertMonkeyState("dart-bind", "Tower:DartMonkey", "DartMonkey", 1).LastKnownCoordinate =
            new WpfPoint(120, 240);

        var handler = new UpgradeMonkeyInstructionHandler();

        await handler.HandleAsync(context, CancellationToken.None);

        var click = Assert.Single(input.Clicks);
        Assert.Equal(new WpfPoint(120, 240), click.Coordinate);
        Assert.Single(input.PressedHotkeys);
        Assert.Equal(KeyId.Comma, input.PressedHotkeys[0].Key);
        Assert.Equal([KeyId.Escape], input.PressedKeys);
        Assert.Equal(5, ((QueueGameStageStateService)runtimeServices.GameStageState).CaptureSnapshotCallCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HandleAsync_TowerUpgradeDetectionDisabled_ClicksOnceThenPressesUpgradeHotkeyAndClosesPanel(bool cooperative)
    {
        var input = new RecordingScriptInputService();
        var runtimeServices = new ScriptExecutionRuntimeServices
        {
            Capture = new NullScriptCaptureService(),
            Input = input,
            GameStageState = new QueueGameStageStateService([])
        };

        var instruction = new ScriptInstructionDocument
        {
            CommandType = ScriptCommandType.UpgradeMonkey.ToString(),
            TargetMonkeyBindingId = "dart-bind",
            TargetMonkeyObjectId = "Tower:DartMonkey",
            UpgradePath = UpgradePathType.Top.ToString(),
            UpgradeCount = 2,
            UpgradeDetectionEnabled = false,
            UpgradeOperationIntervalMilliseconds = 0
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

        var context = TestScriptExecutionContextFactory.Create(instruction, runtimeServices, monkeyObjects,
            deployment: cooperative ? new DeploymentRun(new("test", "v1", [], [], []), cooperative: true) : null);
        context.State.UpsertMonkeyState("dart-bind", "Tower:DartMonkey", "DartMonkey", 1).LastKnownCoordinate =
            new WpfPoint(120, 240);

        var handler = new UpgradeMonkeyInstructionHandler();

        await handler.HandleAsync(context, CancellationToken.None);

        var click = Assert.Single(input.Clicks);
        Assert.Equal(new WpfPoint(120, 240), click.Coordinate);
        Assert.Empty(input.PressedHotkeys);
        Assert.Equal(
        [
            KeyId.Comma,
            KeyId.Comma,
            KeyId.Escape
        ], input.PressedKeys);
    }

    [Fact]
    public async Task HandleAsync_TowerUpgrade_SameAdjacentMonkeyInstructions_ReusesOpenPanelWithoutClickingOrClosing()
    {
        var input = new RecordingScriptInputService();
        var gameStageState = new QueueGameStageStateService(
        [
            new GameStageStateSnapshot
            {
                RightUpgradePanel = new GameStageUpgradePanelState
                {
                    IsVisible = true,
                    TopPathLevel = 0,
                    MiddlePathLevel = 0,
                    BottomPathLevel = 0
                }
            },
            new GameStageStateSnapshot
            {
                RightUpgradePanel = new GameStageUpgradePanelState
                {
                    IsVisible = true,
                    TopPathLevel = 1,
                    MiddlePathLevel = 0,
                    BottomPathLevel = 0
                }
            }
        ]);
        var runtimeServices = new ScriptExecutionRuntimeServices
        {
            Capture = new NullScriptCaptureService(),
            Input = input,
            GameStageState = gameStageState
        };

        var instructions = new[]
        {
            new ScriptInstructionDocument
            {
                CommandType = ScriptCommandType.SwitchMonkeyTarget.ToString(),
                TargetMonkeyBindingId = "dart-bind",
                SwitchDirection = SwitchDirectionType.Right.ToString(),
                SwitchCount = 1
            },
            new ScriptInstructionDocument
            {
                CommandType = ScriptCommandType.UpgradeMonkey.ToString(),
                TargetMonkeyBindingId = "dart-bind",
                TargetMonkeyObjectId = "Tower:DartMonkey",
                UpgradePath = UpgradePathType.Top.ToString(),
                UpgradeCount = 1,
                UpgradeOperationIntervalMilliseconds = 0
            },
            new ScriptInstructionDocument
            {
                CommandType = ScriptCommandType.SetMonkeyAbility.ToString(),
                TargetMonkeyBindingId = "dart-bind",
                SelectedAbility = MonkeyAbilityType.Ability1.ToString()
            }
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

        var context = TestScriptExecutionContextFactory.Create(
            instructions,
            currentStepPosition: 1,
            runtimeServices,
            monkeyObjects);
        context.State.UpsertMonkeyState("dart-bind", "Tower:DartMonkey", "DartMonkey", 1).LastKnownCoordinate =
            new WpfPoint(120, 240);

        var handler = new UpgradeMonkeyInstructionHandler();

        await handler.HandleAsync(context, CancellationToken.None);

        Assert.Empty(input.Clicks);
        var upgradeHotkey = Assert.Single(input.PressedHotkeys);
        Assert.Equal(KeyId.Comma, upgradeHotkey.Key);
        Assert.Empty(input.PressedKeys);
        Assert.Equal(2, gameStageState.CaptureSnapshotCallCount);
    }

    [Fact]
    public async Task HandleAsync_SetMonkeyAbilityWithCoordinateFollowedByUpgrade_WaitsForPanelRestoreWithoutFallbackClick()
    {
        var input = new RecordingScriptInputService();
        var gameStageState = new QueueGameStageStateService(
        [
            // Step 0: open panel for SetMonkeyAbility
            new GameStageStateSnapshot
            {
                RightUpgradePanel = new GameStageUpgradePanelState
                {
                    IsVisible = true,
                    TopPathLevel = 0,
                    MiddlePathLevel = 0,
                    BottomPathLevel = 0
                }
            },
            // Step 0: panel temporarily hidden right after clicking ability coordinate
            new GameStageStateSnapshot(),
            new GameStageStateSnapshot(),
            // Step 0: panel reappears
            new GameStageStateSnapshot
            {
                RightUpgradePanel = new GameStageUpgradePanelState
                {
                    IsVisible = true,
                    TopPathLevel = 0,
                    MiddlePathLevel = 0,
                    BottomPathLevel = 0
                }
            },
            // Step 1: UpgradeMonkey reuses panel
            new GameStageStateSnapshot
            {
                RightUpgradePanel = new GameStageUpgradePanelState
                {
                    IsVisible = true,
                    TopPathLevel = 0,
                    MiddlePathLevel = 0,
                    BottomPathLevel = 0
                }
            },
            // Step 1: upgrade succeeded
            new GameStageStateSnapshot
            {
                RightUpgradePanel = new GameStageUpgradePanelState
                {
                    IsVisible = true,
                    TopPathLevel = 1,
                    MiddlePathLevel = 0,
                    BottomPathLevel = 0
                }
            }
        ]);
        var runtimeServices = new ScriptExecutionRuntimeServices
        {
            Capture = new NullScriptCaptureService(),
            Input = input,
            GameStageState = gameStageState
        };

        var instructions = new[]
        {
            new ScriptInstructionDocument
            {
                CommandType = ScriptCommandType.SetMonkeyAbility.ToString(),
                TargetMonkeyBindingId = "mortar-bind",
                TargetMonkeyObjectId = "Tower:MortarMonkey",
                SelectedAbility = MonkeyAbilityType.Ability1.ToString(),
                RequiresAbilityCoordinate = true,
                AbilityCoordinateX = 500,
                AbilityCoordinateY = 300,
                MonkeyPanelOperationIntervalMilliseconds = 0
            },
            new ScriptInstructionDocument
            {
                CommandType = ScriptCommandType.UpgradeMonkey.ToString(),
                TargetMonkeyBindingId = "mortar-bind",
                TargetMonkeyObjectId = "Tower:MortarMonkey",
                UpgradePath = UpgradePathType.Top.ToString(),
                UpgradeCount = 1,
                UpgradeOperationIntervalMilliseconds = 0
            }
        };

        var monkeyObjects = new[]
        {
            new ScriptMonkeyObjectDocument
            {
                BindingId = "mortar-bind",
                ObjectId = "Tower:MortarMonkey",
                SelectionCode = "MortarMonkey",
                PlacementOrder = 1
            }
        };

        var setAbilityContext = TestScriptExecutionContextFactory.Create(
            instructions,
            currentStepPosition: 0,
            runtimeServices,
            monkeyObjects);
        setAbilityContext.State.UpsertMonkeyState("mortar-bind", "Tower:MortarMonkey", "MortarMonkey", 1).LastKnownCoordinate =
            new WpfPoint(120, 240);

        var setAbilityHandler = new SetMonkeyAbilityInstructionHandler(
            abilityCoordinatePanelRestoreTimeoutMilliseconds: 300,
            abilityCoordinatePanelRestorePollIntervalMilliseconds: 10);
        await setAbilityHandler.HandleAsync(setAbilityContext, CancellationToken.None);

        var upgradeContext = new ScriptInstructionExecutionContext
        {
            TaskFlow = setAbilityContext.TaskFlow,
            Step = setAbilityContext.TaskFlow.Steps[1],
            State = setAbilityContext.State,
            Options = setAbilityContext.Options,
            RuntimeServices = setAbilityContext.RuntimeServices,
            ExecutionSession = setAbilityContext.ExecutionSession
        };

        var upgradeHandler = new UpgradeMonkeyInstructionHandler();
        await upgradeHandler.HandleAsync(upgradeContext, CancellationToken.None);

        Assert.Equal(
        [
            new WpfPoint(120, 240),
            new WpfPoint(500, 300)
        ], input.Clicks.Select(x => x.Coordinate).ToArray());
        Assert.Equal([KeyId.PageDown, KeyId.Comma], input.PressedHotkeys.Select(x => x.Key).ToArray());
        Assert.Equal([KeyId.Escape], input.PressedKeys);
        Assert.Equal(6, gameStageState.CaptureSnapshotCallCount);
    }
}
