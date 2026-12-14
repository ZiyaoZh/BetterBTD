using System.IO;
using System.Windows;
using System.Windows.Input;
using BetterBTD.Core.Config;
using BetterBTD.Core.ScriptExecution;
using BetterBTD.Core.ScriptExecution.Handlers;
using BetterBTD.Core.ScriptExecution.Humanization;
using BetterBTD.Core.ScriptExecution.Runtime;
using BetterBTD.Core.Simulator;
using BetterBTD.Helpers;
using BetterBTD.Models;
using BetterBTD.Models.ScriptEditor;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Services;
using BetterBTD.Services.Settings;
using BetterBTD.Services.Shell.Localization;
using BetterBTD.Tests.TestDoubles;
using BetterBTD.ViewModels;
using InputMouseButton = Fischless.WindowsInput.MouseButton;

namespace BetterBTD.Tests.ScriptExecution;

public sealed class ScriptHumanizationTests
{
    [Fact]
    public void OffPolicy_ReturnsExactTimingsCoordinatesAndDirectMove()
    {
        var policy = ScriptHumanizationPolicy.Off;

        Assert.False(policy.IsEnabled);
        Assert.Equal(ScriptExecutionHumanizationProfile.Off, policy.Profile);
        Assert.Equal(200, policy.SampleDelayMilliseconds(200, ScriptDelayKind.InstructionInterval));
        Assert.Equal(0, policy.SampleDelayMilliseconds(0, ScriptDelayKind.OperationDelay));
        Assert.Equal(24, policy.SampleMouseMoveSettleMilliseconds(24));
        Assert.Equal(50, policy.SampleClickHoldMilliseconds(50));
        Assert.Equal(80, policy.SampleDoubleClickIntervalMilliseconds(80));
        Assert.Equal(32, policy.SampleKeyPressHoldMilliseconds(32));
        Assert.Equal(16, policy.SampleCombinationSettleMilliseconds(16));

        var point = new Point(450, 320);
        Assert.Equal(point, policy.ApplyClickOffset(point, ScriptClickPrecision.Area));
        Assert.Equal(point, policy.ApplyClickOffset(point, ScriptClickPrecision.Exact));

        var trajectory = policy.BuildCursorTrajectory(new Point(100, 100), new Point(900, 600));
        var step = Assert.Single(trajectory);
        Assert.Equal(new Point(900, 600), step.ScreenCoordinate);
        Assert.Equal(0, step.DelayMilliseconds);
    }

    [Theory]
    [InlineData(ScriptExecutionHumanizationProfile.Subtle)]
    [InlineData(ScriptExecutionHumanizationProfile.Natural)]
    public void EnabledPolicy_SamplesBoundedNonUniformDelays(ScriptExecutionHumanizationProfile profile)
    {
        var policy = ScriptHumanizationPolicy.Create(profile, new Random(42));

        Assert.True(policy.IsEnabled);
        Assert.Equal(profile, policy.Profile);
        Assert.Equal(0, policy.SampleDelayMilliseconds(0, ScriptDelayKind.InstructionInterval));

        var instructionSamples = Enumerable.Range(0, 40)
            .Select(_ => policy.SampleDelayMilliseconds(200, ScriptDelayKind.InstructionInterval))
            .ToList();
        Assert.True(instructionSamples.Distinct().Count() > 5);
        Assert.All(instructionSamples, value => Assert.InRange(value, 140, 360));

        var explicitWaitSamples = Enumerable.Range(0, 40)
            .Select(_ => policy.SampleDelayMilliseconds(1000, ScriptDelayKind.ExplicitWait))
            .ToList();
        var maxExplicitDelta = profile == ScriptExecutionHumanizationProfile.Subtle ? 60 : 120;
        Assert.All(explicitWaitSamples, value => Assert.InRange(value, 1000 - maxExplicitDelta, 1000 + maxExplicitDelta));

        var keyHoldSamples = Enumerable.Range(0, 40)
            .Select(_ => policy.SampleKeyPressHoldMilliseconds(32))
            .ToList();
        Assert.True(keyHoldSamples.Distinct().Count() > 3);
        Assert.All(keyHoldSamples, value => Assert.InRange(value, 20, 70));

        // Large sentinel waits such as int.MaxValue must never overflow.
        var maxDelaySample = policy.SampleDelayMilliseconds(int.MaxValue, ScriptDelayKind.ExplicitWait);
        Assert.InRange(maxDelaySample, int.MaxValue - maxExplicitDelta, int.MaxValue);
    }

    [Theory]
    [InlineData(ScriptExecutionHumanizationProfile.Subtle, 1.55)]
    [InlineData(ScriptExecutionHumanizationProfile.Natural, 2.55)]
    public void ApplyClickOffset_PreservesExactPrecisionAndBoundsAreaScatter(
        ScriptExecutionHumanizationProfile profile,
        double maxRadius)
    {
        var policy = ScriptHumanizationPolicy.Create(profile, new Random(123));
        var origin = new Point(960, 540);

        for (var i = 0; i < 30; i++)
        {
            Assert.Equal(origin, policy.ApplyClickOffset(origin, ScriptClickPrecision.Exact));
        }

        var areaSamples = Enumerable.Range(0, 50)
            .Select(_ => policy.ApplyClickOffset(origin, ScriptClickPrecision.Area))
            .ToList();

        Assert.True(areaSamples.Distinct().Count() > 10);
        Assert.All(areaSamples, point =>
        {
            var distance = Math.Sqrt(Math.Pow(point.X - origin.X, 2) + Math.Pow(point.Y - origin.Y, 2));
            Assert.InRange(distance, 0d, maxRadius);
        });
    }

    [Theory]
    [InlineData(ScriptExecutionHumanizationProfile.Subtle)]
    [InlineData(ScriptExecutionHumanizationProfile.Natural)]
    public void BuildCursorTrajectory_GeneratesMultiStepPathAndEndsAtExactTarget(ScriptExecutionHumanizationProfile profile)
    {
        var policy = ScriptHumanizationPolicy.Create(profile, new Random(7));
        var start = new Point(120, 180);
        var target = new Point(1320, 780);

        var trajectory = policy.BuildCursorTrajectory(start, target);

        Assert.True(trajectory.Count >= 3);
        Assert.Equal(target, trajectory[^1].ScreenCoordinate);
        Assert.Equal(0, trajectory[^1].DelayMilliseconds);
        Assert.All(trajectory.Take(trajectory.Count - 1), step => Assert.True(step.DelayMilliseconds > 0));

        // Short micro-movement should move directly without unnecessary intermediate steps.
        var microMove = policy.BuildCursorTrajectory(new Point(500, 500), new Point(502, 501));
        var singleStep = Assert.Single(microMove);
        Assert.Equal(new Point(502, 501), singleStep.ScreenCoordinate);
        Assert.Equal(0, singleStep.DelayMilliseconds);
    }

    [Fact]
    public void ScriptInputSimulationService_WithHumanizationScope_EmitsCurvedTrajectoryAndRestoresOnDispose()
    {
        var dispatcher = new RecordingInputSimulationCommandDispatcher();
        var windowInfo = new GameWindowInfo(
            (nint)123,
            "Test Window",
            new NativeWindowBounds(0, 0, 1920, 1080),
            new NativeWindowBounds(0, 0, 1920, 1080),
            1d);
        var environment = new FakeScriptInputSimulationEnvironment(
            windowInfo,
            getCursorScreenPosition: () => new Point(100, 100));
        var service = new ScriptInputSimulationService(environment, dispatcher);

        var policy = ScriptHumanizationPolicy.Create(ScriptExecutionHumanizationProfile.Natural, new Random(99));
        using (ScriptInputHumanizationScope.Push(policy))
        {
            service.ClickMouseAtScreenCoordinate(new Point(900, 600), InputMouseButton.LeftButton, clickCount: 1, holdMilliseconds: 50);
            service.PressHotkey(new HotkeyBinding { Modifiers = ModifierKeys.Control, Key = KeyId.Q });
        }

        var moveCommands = dispatcher.Commands
            .Where(command => command.Type == InputSimulationCommandType.MoveMouseToVirtualDesktop)
            .ToList();
        Assert.True(moveCommands.Count >= 4);
        Assert.Equal(900, moveCommands[^1].X);
        Assert.Equal(600, moveCommands[^1].Y);
        Assert.Contains(dispatcher.Commands, command => command.Type == InputSimulationCommandType.MouseButtonDown);
        Assert.Contains(dispatcher.Commands, command => command.Type == InputSimulationCommandType.MouseButtonUp);

        // After disposing the scope, input simulation must return to exact single-move behavior.
        dispatcher.Commands.Clear();
        service.MoveMouseToScreenCoordinate(new Point(300, 400));
        var directMove = Assert.Single(dispatcher.Commands);
        Assert.Equal(InputSimulationCommandType.MoveMouseToVirtualDesktop, directMove.Type);
        Assert.Equal(300, directMove.X);
        Assert.Equal(400, directMove.Y);
    }

    [Fact]
    public async Task PlaceMonkeyHandler_WithNaturalHumanization_ClicksExactPlacementCoordinate()
    {
        var input = new RecordingScriptInputService();
        var stageState = new QueueGameStageStateService(
            [
                new GameStageStateSnapshot { IsInLevel = true, IsPlacingMonkey = false },
                new GameStageStateSnapshot { IsInLevel = true, IsPlacingMonkey = false },
                new GameStageStateSnapshot { IsInLevel = true, IsPlacingMonkey = true },
                new GameStageStateSnapshot { IsInLevel = true, IsPlacingMonkey = false }
            ]);

        var instruction = new ScriptInstructionDocument
        {
            CommandType = nameof(ScriptCommandType.PlaceMonkey),
            SelectedMonkeyTower = "DartMonkey",
            MonkeyBindingId = "dart-1",
            MonkeyObjectId = "DartMonkey-1",
            PositionX = 640,
            PositionY = 480,
            PlacementDetectionEnabled = true,
            PlacementFailureAdjustmentEnabled = false,
            PlacementAttemptIntervalMilliseconds = 10,
            PlacementAdjustmentAttemptIntervalMilliseconds = 10
        };

        var policy = ScriptHumanizationPolicy.Create(ScriptExecutionHumanizationProfile.Natural, new Random(2026));
        var runtimeServices = new ScriptExecutionRuntimeServices
        {
            Capture = new NullScriptCaptureService(),
            Input = input,
            GameStageState = stageState
        };
        var context = TestScriptExecutionContextFactory.Create(
            instruction,
            runtimeServices,
            humanizationPolicy: policy);

        var handler = new PlaceMonkeyInstructionHandler();
        await handler.HandleAsync(context, CancellationToken.None);

        var click = Assert.Single(input.Clicks);
        Assert.Equal(new Point(640, 480), click.Coordinate);
    }

    [Fact]
    public void ConfigurationService_PersistsAndNormalizesHumanizationProfile()
    {
        var tempDirectory = Path.Combine(Path.GetTempPath(), $"betterbtd-humanization-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDirectory);
        try
        {
            var configPath = Path.Combine(tempDirectory, "appsettings.json");
            var configService = new ConfigurationService(configPath);

            Assert.Equal(
                ScriptExecutionHumanizationProfile.Natural,
                configService.GetScriptExecutionWindowSettings().HumanizationProfile);
            Assert.Equal(
                ScriptExecutionHumanizationProfile.Natural,
                configService.GetAutoTaskExecutionOptions().ScriptHumanizationProfile);

            configService.SaveScriptExecutionWindowSettings(new ScriptExecutionWindowSettings
            {
                IntervalStrategy = ScriptExecutionOperationIntervalStrategy.CommonOperationInterval,
                CommonOperationIntervalMs = 250,
                HumanizationProfile = ScriptExecutionHumanizationProfile.Subtle
            });

            var reloaded = new ConfigurationService(configPath);
            Assert.Equal(
                ScriptExecutionHumanizationProfile.Subtle,
                reloaded.GetScriptExecutionWindowSettings().HumanizationProfile);
            Assert.Equal(
                ScriptExecutionHumanizationProfile.Subtle,
                reloaded.GetAutoTaskExecutionOptions().ScriptHumanizationProfile);

            // Invalid profile string falls back safely to the default (Natural).
            Assert.Equal(
                ScriptExecutionHumanizationProfile.Natural,
                ScriptHumanizationPolicy.ParseProfile("UnknownMode"));
        }
        finally
        {
            if (Directory.Exists(tempDirectory))
            {
                Directory.Delete(tempDirectory, recursive: true);
            }
        }
    }

    [Fact]
    public void ScriptExecutionWindowViewModel_LoadsAndPersistsHumanizationProfile()
    {
        var persistedSettings = new List<ScriptExecutionWindowSettings>();
        var viewModel = new ScriptExecutionWindowViewModel(
            LocalizationService.Instance,
            "Test Script",
            "test.btd",
            [],
            static (_, _) => Task.CompletedTask,
            static () => { },
            new ScriptExecutionWindowSettings
            {
                HumanizationProfile = ScriptExecutionHumanizationProfile.Subtle
            },
            persistedSettings.Add);

        Assert.Equal(ScriptExecutionHumanizationProfile.Subtle, viewModel.SelectedHumanizationProfileValue);
        Assert.Empty(persistedSettings);

        viewModel.SelectedHumanizationProfile = viewModel.HumanizationProfiles
            .First(item => item.Profile == ScriptExecutionHumanizationProfile.Natural);

        Assert.Single(persistedSettings);
        Assert.Equal(ScriptExecutionHumanizationProfile.Natural, persistedSettings[0].HumanizationProfile);

        var defaultViewModel = new ScriptExecutionWindowViewModel(
            LocalizationService.Instance,
            "Default Script",
            "default.btd",
            [],
            static (_, _) => Task.CompletedTask,
            static () => { });
        Assert.Equal(ScriptExecutionHumanizationProfile.Natural, defaultViewModel.SelectedHumanizationProfileValue);
    }
}
