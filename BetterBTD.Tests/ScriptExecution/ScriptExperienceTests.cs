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
    public void PredictionUsesLatestVerifiedRangeAndDropsContradictedHistory()
    {
        var session = new ScriptExperienceSession(ScriptExperienceMode.Apply, new());
        session.RecordUpgrade("k", null, 3200);
        Assert.Null(session.EstimateStart("k"));
        session.RecordUpgrade("k", 100, 1500);
        session.RecordUpgrade("k", 1400, 1500);
        Assert.Equal(1330, session.EstimateStart("k"));
        session.RecordUpgrade("k", 1480, 1510);
        Assert.Equal(1406, session.EstimateStart("k"));
        Assert.Null(session.EstimateStart("other"));
        session.RecordUpgrade("k", null, 900);
        Assert.Equal(95, session.EstimateStart("k"));
        session.RecordUpgrade("k", null, 90);
        Assert.Null(session.EstimateStart("k"));
    }

    [Fact]
    public async Task OneVerifiedUpgradeIsAppliedOnTheNextRun()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var store = new ScriptExperienceStore(directory.FullName);
            var training = new ScriptExperienceSession(ScriptExperienceMode.Collect, new());
            var context = UpgradeContext(training, Runtime(new(), [Tower(0, 1490), Tower(0, 1510), Tower(1, 10)]), 1);
            var handler = new UpgradeMonkeyInstructionHandler();
            await handler.HandleAsync(context, timeout.Token);
            Assert.Single(training.Data.Upgrades["0:Top:0"]);
            Assert.Null(training.EstimateStart("0:Top:0"));
            var path = store.GetPath(context.TaskFlow);
            await store.SaveAsync(path, training, timeout.Token);

            var next = await store.LoadAsync(path, ScriptExperienceMode.Apply, timeout.Token);
            Assert.NotNull(next);
            Assert.Equal(1415, next.EstimateStart("0:Top:0"));
            var input = new RecordingScriptInputService();
            var runtime = Runtime(input, [Tower(0, 500), Tower(0, 1500), Tower(1, 10)]);
            await handler.HandleAsync(UpgradeContext(next, runtime, 1), timeout.Token);
            Assert.Single(input.PressedHotkeys);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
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
        Assert.Equal(50, session.Data.FirstPressUpperBounds["0:Top:1"]);
        Assert.Null(session.EstimateStart("0:Top:1"));
        Assert.Equal(mode == ScriptExperienceMode.Apply, session.Data.FirstPressUpperBounds.ContainsKey("0:Top:0"));
    }

    [Fact]
    public async Task FirstPressBoundsPersistForCooperationOnlyAndNeverOverrideFullRanges()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var store = new ScriptExperienceStore(directory.FullName);
            var training = new ScriptExperienceSession(ScriptExperienceMode.Collect, new());
            var context = UpgradeContext(training, Runtime(new(), [Tower(0, 2500), Tower(1, 2200), Tower(2, 500)]), 2);
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await new UpgradeMonkeyInstructionHandler().HandleAsync(context, stop.Token);
            Assert.Empty(training.Data.Upgrades);
            var path = store.GetPath(context.TaskFlow);
            await store.SaveAsync(path, training, stop.Token);
            var bytes = await File.ReadAllBytesAsync(path);
            var bounds = ScriptExperienceStore.UpgradeBounds(await store.LoadCooperativeAsync(context.TaskFlow, stop.Token));
            Assert.Equal(2500, bounds["0:Top:0"]);
            Assert.Equal(2200, bounds["0:Top:1"]);
            Assert.Equal(bytes, await File.ReadAllBytesAsync(path));

            var solo = await store.LoadAsync(path, ScriptExperienceMode.Apply, stop.Token);
            Assert.NotNull(solo);
            Assert.Null(solo.EstimateStart("0:Top:0"));
            Assert.Null(solo.EstimateStart("0:Top:1"));
            solo.RecordUpgrade("0:Top:0", 290, 310);
            solo.RecordUpgrade("0:Top:0", null, 9000, firstPress: true);
            await store.SaveAsync(path, solo, stop.Token);
            Assert.Equal(275, solo.EstimateStart("0:Top:0"));
            var updated = await store.LoadCooperativeAsync(context.TaskFlow, stop.Token);
            Assert.Equal(310, ScriptExperienceStore.UpgradeBounds(updated)["0:Top:0"]);
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public async Task MissingFailureBalanceDoesNotTurnSecondPressIntoFirstPress()
    {
        var training = new ScriptExperienceSession(ScriptExperienceMode.Collect, new());
        var runtime = Runtime(new(), [Tower(0, 500), Tower(0, 400), Tower(1, 10)]);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await new UpgradeMonkeyInstructionHandler().HandleAsync(UpgradeContext(training, runtime, 1), stop.Token);
        Assert.Empty(training.Data.FirstPressUpperBounds);
        Assert.False(training.Dirty);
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
    public async Task BriefPanelLossStopsPredictionWithoutReselectingOrTraining()
    {
        var session = Trained();
        var input = new RecordingScriptInputService();
        var runtime = Runtime(input, [Tower(0, 500), new(), Tower(0, 600), Tower(1, 0)]);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await new UpgradeMonkeyInstructionHandler().HandleAsync(UpgradeContext(session, runtime, 1), timeout.Token);
        Assert.Single(input.PressedHotkeys);
        Assert.Single(input.Clicks);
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
            var trained = Trained();
            trained.RecordPosition(4, new(), new(2, 1));
            trained.Data.Upgrades["0:Top:1"] = [new(70, 100)];
            trained.Data.Upgrades["0:Middle:0"] = [new(98, 120), new(99, 105)];
            trained.Data.Upgrades["1:Top:0"] = [];
            await store.SaveAsync(path, trained, CancellationToken.None);
            var loaded = await store.LoadAsync(path, ScriptExperienceMode.Apply, CancellationToken.None);
            Assert.NotNull(loaded);
            Assert.NotNull(loaded.EstimateStart("0:Top:0"));
            Assert.Null(await store.LoadAsync(path, ScriptExperienceMode.Off, CancellationToken.None));
            var original = await File.ReadAllBytesAsync(path);
            var coop = await store.LoadCooperativeAsync(flow, CancellationToken.None);
            coop.RecordPosition(4, new(), new());
            coop.RecordUpgrade("0:Top:0", 10, 20);
            Assert.False(coop.Dirty);
            Assert.Equal(loaded.EstimateStart("0:Top:0"), coop.EstimateStart("0:Top:0"));
            Assert.Equal(new Point(2, 1), coop.OrderPositions(4, new(), [new(), new(2, 1)]).First());
            var bounds = ScriptExperienceStore.UpgradeBounds(coop);
            Assert.Equal(3, bounds.Count);
            Assert.Equal(1510, bounds["0:Top:0"]);
            Assert.Equal(100, bounds["0:Top:1"]);
            Assert.Equal(105, bounds["0:Middle:0"]);
            Assert.False(bounds.ContainsKey("1:Top:0"));
            Assert.Equal(original, await File.ReadAllBytesAsync(path));
            flow.Document.Metadata.Mode = "Other";
            Assert.Empty(ScriptExperienceStore.UpgradeBounds(await store.LoadCooperativeAsync(flow, CancellationToken.None)));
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

    [Theory]
    [InlineData(3000, false, true)]
    [InlineData(2265, false, false)]
    [InlineData(3000, true, false)]
    [InlineData(3000, false, false, true)]
    public async Task CooperativeStallRequiresTwoRichBatchesAndFreshFrames(
        int gold, bool stale, bool shouldYield, bool staleFirstPress = false)
    {
        var input = new RecordingScriptInputService();
        var sequence = 0;
        var context = CooperativeUpgrade(input, () =>
        {
            var visible = input.Clicks.Count > input.PressedKeys.Count;
            return new()
            {
                IsInLevel = true, IsPlacingMonkey = false, Gold = gold,
                // A later cash-only poll cannot replace a missing post-press frame.
                CapturedAt = staleFirstPress && input.PressedHotkeys.Count == 1
                    ? DateTimeOffset.UtcNow.AddSeconds(-10) : DateTimeOffset.UtcNow,
                SourceFrameSequence = stale ? 1 : ++sequence,
                LeftUpgradePanel = new() { IsVisible = false },
                RightUpgradePanel = new()
                {
                    IsVisible = visible, MiddlePathLevel = 0, BottomPathLevel = 0,
                    TopPathLevel = input.PressedHotkeys.Count >= 11 ? 1 : 0
                }
            };
        });
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        await new UpgradeMonkeyInstructionHandler().HandleAsync(context, stop.Token);
        Assert.Equal(shouldYield ? 2 : 3, input.Clicks.Count);
        Assert.Equal(shouldYield ? 10 : 11, input.PressedHotkeys.Count);
        Assert.All(input.Clicks, click => Assert.Equal(new Point(120, 240), click.Coordinate));
        if (shouldYield) AssertYielded(context, "UpgradeStalled");
        else Assert.Equal(1, context.State.MonkeyStates["dart"].ExpectedUpgradeLevels.Top);
    }

    private static void AssertYielded(ScriptInstructionExecutionContext context, string reason)
    {
        var run = Assert.IsType<DeploymentRun>(context.Options.Deployment);
        run.Complete(context.Step, false);
        var snapshot = run.Snapshot();
        var tower = Assert.Single(snapshot.Objects);
        Assert.Equal("Yielded", tower.Status);
        Assert.Equal(reason, tower.Reason);
        Assert.Equal(0, snapshot.SuccessfulCount);
        Assert.True(run.Begin());
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task RepeatedHeroYieldsOnlyAfterConfirmedReselections(bool hero, bool expired)
    {
        var input = new RecordingScriptInputService();
        var sequence = 0;
        var context = CooperativeUpgrade(input, () =>
        {
            var selected = input.PressedKeys.Count == 0 && input.Clicks.Count is 1 or 3;
            return new()
            {
                SourceFrameSequence = ++sequence, IsInLevel = true, Gold = 304,
                ValidUntil = expired && selected ? DateTimeOffset.UtcNow.AddSeconds(-1) : null,
                IsPlacingMonkey = false,
                LeftUpgradePanel = new()
                {
                    IsVisible = selected, IsHeroPanel = selected && hero
                },
                RightUpgradePanel = new() { IsVisible = false }
            };
        }, withBounds: false);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var handler = new UpgradeMonkeyInstructionHandler();
        if (hero && !expired)
        {
            await handler.HandleAsync(context, stop.Token);
            Assert.Equal(3, input.Clicks.Count);
            Assert.Empty(input.PressedHotkeys);
            Assert.Single(input.PressedKeys);
            AssertYielded(context, "RepeatedHeroSelection");
        }
        else
        {
            await Assert.ThrowsAsync<ScriptExecutionException>(() => handler.HandleAsync(context, stop.Token));
            Assert.Equal(3, input.Clicks.Count);
            Assert.Empty(input.PressedHotkeys);
        }
        Assert.All(input.Clicks, click => Assert.Equal(new Point(120, 240), click.Coordinate));
    }

    [Fact]
    public async Task MissingPanelYieldsWithoutPurchasingAfterThreeFailedSelections()
    {
        var input = new RecordingScriptInputService();
        var context = CooperativeUpgrade(input, () => new()
        {
            IsInLevel = true, IsPlacingMonkey = false, Gold = 3000,
            LeftUpgradePanel = new() { IsVisible = false }, RightUpgradePanel = new() { IsVisible = false }
        });
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var result = await ScriptInstructionHandlerSupport.WaitForUpgradePanelVisibleAsync(
            context, new Point(120, 240), 4000, 15, 150, stop.Token);
        Assert.Null(result);
        Assert.Empty(input.PressedHotkeys);
        Assert.Equal(3, input.Clicks.Count);
        AssertYielded(context, "UpgradePanelUnavailable");
    }

    [Theory]
    [InlineData(200, 301, false)]
    [InlineData(200, 700, false)]
    [InlineData(200, 701, true)]
    [InlineData(999, 1499, false)]
    [InlineData(999, 1500, true)]
    [InlineData(1000, 1500, false)]
    [InlineData(1000, 1501, true)]
    [InlineData(1510, 2265, false)]
    [InlineData(1510, 2266, true)]
    public void UpgradeEvidenceRequiresStrictSurplus(int upper, int gold, bool expected)
    {
        var evidence = new CooperativeUpgradeEvidence(UpgradePathType.Top, 1, upper);
        var frame = new GameStageStateSnapshot
        {
            IsInLevel = true, IsPlacingMonkey = false, Gold = gold,
            LeftUpgradePanel = new() { IsVisible = true, TopPathLevel = 1, MiddlePathLevel = 3, BottomPathLevel = 0 }
        };
        Assert.Equal(expected, evidence.HasEvidence(frame, DateTimeOffset.MinValue, closed: false));
        Assert.False(evidence.HasEvidence(frame, DateTimeOffset.MinValue, closed: false));
    }

    [Fact]
    public void UpgradeEvidenceMatchesRouteAndLevelAcrossPlatformMoves()
    {
        var context = CooperativeUpgrade(new(), () => new());
        var tower = context.State.MonkeyStates["dart"];
        tower.LastKnownCoordinate = new Point(240, 120);
        tower.SetExpectedUpgradeLevel(UpgradePathType.Middle, 3);
        var evidence = CooperativeUpgradeEvidence.ForUpgrade(context);
        Assert.NotNull(evidence);
        Assert.False(evidence.HasEvidence(new() { IsInLevel = false, Gold = 3000 }, DateTimeOffset.MinValue, true));
        Assert.Null(CooperativeUpgradeEvidence.ForUpgrade(context, 1));
        context.Step.Instruction.UpgradeDetectionEnabled = false;
        Assert.Null(CooperativeUpgradeEvidence.ForUpgrade(context));
    }

    private static ScriptInstructionExecutionContext CooperativeUpgrade(
        RecordingScriptInputService input, Func<GameStageStateSnapshot> snapshot, bool withBounds = true)
    {
        var runtime = new ScriptExecutionRuntimeServices
        {
            Capture = new NullScriptCaptureService(), Input = input,
            GameStageState = new QueueGameStageStateService([]) { SnapshotFactory = snapshot }
        };
        var step = new DeploymentStep(0, "UpgradeMonkey", "dart", null, null, "Top", null, null, null, null, null);
        var context = TestScriptExecutionContextFactory.Create(
            [new ScriptInstructionDocument
            {
                CommandType = "UpgradeMonkey", TargetMonkeyBindingId = "dart",
                UpgradePath = "Top", UpgradeCount = 1, UpgradeOperationIntervalMilliseconds = 50
            }], 0, runtime, deployment: new DeploymentRun(new("test", "v1", [], [step, step with { Index = 1 }], []), cooperative: true),
            experience: new ScriptExperienceSession(ScriptExperienceMode.Apply, new(), readOnly: true),
            bounds: withBounds ? new Dictionary<string, int> { ["0:Top:0"] = 1510 } : null);
        var tower = context.State.UpsertMonkeyState("dart", "Tower:DartMonkey", "DartMonkey", 1);
        tower.HasVerifiedPlacement = true;
        tower.LastKnownCoordinate = new Point(120, 240);
        return context;
    }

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
