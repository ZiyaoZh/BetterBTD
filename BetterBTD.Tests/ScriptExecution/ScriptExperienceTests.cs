using System.IO;
using System.Windows;
using BetterBTD.Core.ScriptExecution;
using BetterBTD.Core.ScriptExecution.Handlers;
using BetterBTD.Core.ScriptExecution.Runtime;
using BetterBTD.Models.ScriptEditor;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Services;
using BetterBTD.Services.Diagnostics;
using BetterBTD.Services.Settings;
using BetterBTD.Services.Shared;
using BetterBTD.Services.Updates;
using BetterBTD.ViewModels;
using BetterBTD.Services.Tasks.ScriptExecution;
using BetterBTD.Tests.TestDoubles;

namespace BetterBTD.Tests.ScriptExecution;

public sealed class ScriptExperienceTests
{
    private static ScriptExperienceSession Trained()
    {
        var session = new ScriptExperienceSession(ScriptExperienceMode.Apply, new());
        foreach (var miss in new[] { 1480, 1490, 1495 })
        {
            session.RecordUpgrade("0:Top:0", miss, 1510);
        }

        return session;
    }

    [Fact]
    public void PredictionRequiresConsistentBracketsAndResetsOnCheaperSuccess()
    {
        var session = new ScriptExperienceSession(ScriptExperienceMode.Apply, new());
        session.RecordUpgrade("k", null, 3200);
        session.RecordUpgrade("k", 100, 1500);
        session.RecordUpgrade("k", 1450, 1500);
        session.RecordUpgrade("k", 1490, 1500);
        Assert.Null(session.EstimateStart("k"));
        session.RecordUpgrade("k", 1480, 1510);
        Assert.InRange(session.EstimateStart("k").GetValueOrDefault(), 1300, 1450);
        Assert.Null(session.EstimateStart("other"));
        session.RecordUpgrade("k", null, 900);
        Assert.Null(session.EstimateStart("k"));
    }

    [Fact]
    public void AdaptivePollingIsBoundedAndFallsBackOnStaleOrMissingGold()
    {
        var policy = new UpgradeRetryPolicy(1400);
        Assert.Equal(400, policy.NextObservationDelay(500, 200));
        Assert.Equal(400, policy.NextObservationDelay(600, 200));
        Assert.Equal(0, policy.NextObservationDelay(700, 200));
        Assert.Equal(200, policy.NextObservationDelay(1200, 200));
        Assert.Equal(0, policy.NextObservationDelay(1200, 200));
        Assert.Equal(0, policy.NextObservationDelay(1300, 200));
        Assert.Equal(0, new UpgradeRetryPolicy(1400).NextObservationDelay(null, 200));
        Assert.Equal(0, new UpgradeRetryPolicy(1400).NextObservationDelay(1400, 200));
        var cold = new UpgradeRetryPolicy(null);
        Assert.Equal([0, 0, 0, 200, 0], Enumerable.Range(0, 5).Select(_ => cold.NextObservationDelay(100, 200)));
    }

    [Fact]
    public void PositionReorderingPreservesOriginalCandidatesAndIgnoresUnknownOffsets()
    {
        var session = Trained();
        Point[] points = [new(120, 240), new(121, 240), new(121, 241)];
        session.RecordPosition(0, points[0], points[2]);
        Assert.Equal([points[2], points[0], points[1]], session.OrderPositions(0, points[0], points));
        Assert.Equal(points, session.OrderPositions(1, points[0], points));
        session.RecordPosition(0, points[0], new Point(800, 800));
        Assert.Equal(points, session.OrderPositions(0, points[0], points));
        session.RecordPosition(0, points[0], points[0]);
        Assert.Empty(session.Data.Positions);
    }

    [Theory]
    [InlineData(ScriptExperienceMode.Apply, true, 121)]
    [InlineData(ScriptExperienceMode.Collect, true, 120)]
    [InlineData(ScriptExperienceMode.Apply, false, 120)]
    public async Task PlacementUsesOnlyAllowedOffsetsAndUpdatesTowerState(ScriptExperienceMode mode, bool adjust, int expectedX)
    {
        var session = new ScriptExperienceSession(mode, new());
        session.RecordPosition(0, new Point(120, 240), new Point(121, 240));
        var input = new RecordingScriptInputService();
        var runtime = Runtime(input, [new(), new(), new() { IsPlacingMonkey = true },
            new() { IsInLevel = true, IsPlacingMonkey = false }]);
        var context = TestScriptExecutionContextFactory.Create(new ScriptInstructionDocument
        {
            CommandType = nameof(ScriptCommandType.PlaceMonkey),
            SelectedMonkeyTower = "DartMonkey",
            MonkeyBindingId = "dart",
            PlacementFailureAdjustmentEnabled = adjust,
            PositionX = 120,
            PositionY = 240
        }, runtime, experience: session);

        await new PlaceMonkeyInstructionHandler().HandleAsync(context, CancellationToken.None);

        Assert.Equal(new Point(expectedX, 240), Assert.Single(input.Clicks).Coordinate);
        Assert.True(context.State.TryGetMonkeyState("dart", out var state));
        Assert.Equal(new Point(expectedX, 240), state.LastKnownCoordinate);
    }

    [Theory]
    [InlineData(ScriptExperienceMode.Collect, 3)]
    [InlineData(ScriptExperienceMode.Apply, 2)]
    public async Task UpgradeUsesSameFramesAndLearnsEachLevelSeparately(ScriptExperienceMode mode, int presses)
    {
        var session = new ScriptExperienceSession(mode, Trained().Data);
        var input = new RecordingScriptInputService();
        var runtime = Runtime(input, [Tower(0, 500), Tower(0, 1500), Tower(1, 50), Tower(2, 0)]);
        var context = UpgradeContext(session, runtime, 2);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await new UpgradeMonkeyInstructionHandler().HandleAsync(context, timeout.Token);
        Assert.Equal(presses, input.PressedHotkeys.Count);
        Assert.Equal(4, ((QueueGameStageStateService)runtime.GameStageState).CaptureSnapshotCallCount);
        Assert.False(session.Data.Upgrades.ContainsKey("0:Top:1"));
    }

    [Fact]
    public async Task UnreadableFrameUsesGoldFromActualLevelReading()
    {
        var session = new ScriptExperienceSession(ScriptExperienceMode.Collect, new());
        var runtime = Runtime(new(), [Tower(null, 9000), Tower(0, 1490), Tower(0, 1510), Tower(1, 10)]);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await new UpgradeMonkeyInstructionHandler().HandleAsync(UpgradeContext(session, runtime, 1), timeout.Token);
        Assert.Equal(new GoldRange(1490, 1510), Assert.Single(session.Data.Upgrades["0:Top:0"]));
    }

    [Fact]
    public async Task EachLevelTrainsFromItsOwnFailedAndSuccessfulPress()
    {
        var session = new ScriptExperienceSession(ScriptExperienceMode.Collect, new());
        var runtime = Runtime(new(), [Tower(0, 140), Tower(0, 160), Tower(1, 10),
            Tower(1, 290), Tower(1, 310), Tower(2, 10)]);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await new UpgradeMonkeyInstructionHandler().HandleAsync(UpgradeContext(session, runtime, 2), timeout.Token);
        Assert.Equal(new GoldRange(140, 160), Assert.Single(session.Data.Upgrades["0:Top:0"]));
        Assert.Equal(new GoldRange(290, 310), Assert.Single(session.Data.Upgrades["0:Top:1"]));
    }

    [Fact]
    public async Task LostPanelStopsPredictionAndDiscardsAmbiguousSample()
    {
        var session = Trained();
        var input = new RecordingScriptInputService();
        var runtime = Runtime(input, [Tower(0, 500), new(), Tower(0, 600), Tower(1, 0)]);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await new UpgradeMonkeyInstructionHandler().HandleAsync(UpgradeContext(session, runtime, 1), timeout.Token);
        Assert.Single(input.PressedHotkeys);
        Assert.Equal(2, input.Clicks.Count);
        Assert.Equal(3, session.Data.Upgrades["0:Top:0"].Count);
    }

    [Fact]
    public async Task PredictionCanBeCancelledBeforeFirstInput()
    {
        var input = new RecordingScriptInputService();
        var context = UpgradeContext(Trained(), Runtime(input, [Tower(0, 500)]), 1);
        using var stop = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new UpgradeMonkeyInstructionHandler().HandleAsync(context, stop.Token));
        Assert.Empty(input.PressedHotkeys);
    }

    [Fact]
    public async Task LocalCacheIsIsolatedByScriptContentAndSurvivesCorruption()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var store = new ScriptExperienceStore(directory.FullName);
            var flow = UpgradeContext(Trained(), Runtime(new(), []), 1).TaskFlow;
            var path = store.GetPath(flow);
            await store.SaveAsync(path, Trained(), CancellationToken.None);
            var loaded = await store.LoadAsync(path, ScriptExperienceMode.Apply, CancellationToken.None);
            Assert.NotNull(loaded);
            Assert.NotNull(loaded.EstimateStart("0:Top:0"));
            Assert.Null(await store.LoadAsync(path, ScriptExperienceMode.Off, CancellationToken.None));
            flow.Document.Metadata.Mode = "Other";
            Assert.NotEqual(path, store.GetPath(flow));
            await File.WriteAllTextAsync(path, "{");
            var empty = await store.LoadAsync(path, ScriptExperienceMode.Apply, CancellationToken.None);
            Assert.NotNull(empty);
            Assert.Empty(empty.Data.Upgrades);
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public void ConfigurationDefaultsOffAndSharesModeWithAutoTasks()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var configPath = Path.Combine(directory.FullName, "appsettings.json");
            var config = new ConfigurationService(configPath);
            using var settings = new SettingsPageViewModel(
                config, LocalizationService.Instance, ThemeService.Instance, ApplicationUpdateService.Instance,
                new RuntimeLogManagementService(directory.FullName, _ => { }), _ => AppDialogResult.Close);
            Assert.Equal(ScriptExperienceMode.Off, settings.SelectedScriptExperienceOption?.Mode);
            var windowSettings = config.GetScriptExecutionWindowSettings();
            foreach (var mode in new[] { ScriptExperienceMode.Collect, ScriptExperienceMode.Apply, ScriptExperienceMode.Off })
            {
                settings.SelectedScriptExperienceOption = settings.ScriptExperienceOptions.Single(option => option.Mode == mode);
                Assert.Equal(mode, new ConfigurationService(configPath).ExperienceMode);
                config.SaveScriptExecutionWindowSettings(windowSettings);
                Assert.Equal(mode, config.ExperienceMode);
                Assert.Equal(mode, new ConfigurationService(configPath).GetAutoTaskExecutionOptions().ExperienceMode);
            }
        }
        finally
        {
            directory.Delete(true);
        }
    }

    private static GameStageStateSnapshot Tower(int? level, int gold) => new()
    {
        IsInLevel = true,
        Gold = gold,
        RightUpgradePanel = new() { IsVisible = true, TopPathLevel = level }
    };

    private static ScriptExecutionRuntimeServices Runtime(RecordingScriptInputService input, GameStageStateSnapshot[] frames) => new()
    {
        Capture = new NullScriptCaptureService(),
        Input = input,
        GameStageState = new QueueGameStageStateService(frames)
    };

    private static ScriptInstructionExecutionContext UpgradeContext(
        ScriptExperienceSession session, ScriptExecutionRuntimeServices runtime, int count)
    {
        var context = TestScriptExecutionContextFactory.Create(new ScriptInstructionDocument
        {
            CommandType = nameof(ScriptCommandType.UpgradeMonkey),
            TargetMonkeyBindingId = "dart",
            TargetMonkeyObjectId = "Tower:DartMonkey",
            UpgradePath = nameof(UpgradePathType.Top),
            UpgradeCount = count,
            UpgradeOperationIntervalMilliseconds = 0
        }, runtime, experience: session);
        context.State.UpsertMonkeyState("dart", "Tower:DartMonkey", "DartMonkey", 1).LastKnownCoordinate = new Point(120, 240);
        return context;
    }
}
