using System.Text.Json;
using BetterBTD.Core.GameControl;
using BetterBTD.Core.RobotControl;
using BetterBTD.Core.ScriptExecution;
using BetterBTD.Core.ScriptExecution.Humanization;
using BetterBTD.Models.GameElements;
using BetterBTD.Models.RobotControl;
using BetterBTD.Models.ScriptEditor;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Tests.TestDoubles;
using BetterBTD.Views.Windows.Overlay;

namespace BetterBTD.Tests.ScriptExecution;

public sealed class DeploymentTests
{
    private readonly RecordingScriptInputService _input = new();
    private readonly ScriptTaskFlowExecutor _executor = new(new GameControlLeaseCoordinator(), () => false);
    private long _sequence;

    [Fact]
    public void AllTowersAndHeroesHaveDistinctFrozenArtwork()
    {
        var keys = Enum.GetNames<MonkeyTowerType>().Select(name => $"Tower:{name}")
            .Concat(Enum.GetNames<HeroType>().Select(name => $"Hero:{name}")).ToArray();
        var images = keys.Select(DeploymentOverlayElement.TowerImage).ToArray();
        Assert.Equal(keys.Length, images.Distinct().Count());
        Assert.DoesNotContain(DeploymentOverlayElement.TowerImage("unknown"), images);
        Assert.All(images, image => Assert.True(image.IsFrozen && image.PixelWidth > 0));
        Assert.Same(images[0], DeploymentOverlayElement.TowerImage(keys[0].ToLowerInvariant()));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(900, 470)]
    [InlineData(1817, 977)]
    public void DenseBadgesStayOnCanvasClearOfTargetsAndEachOther(int x, int y)
    {
        var targets = Enumerable.Range(0, 16)
            .Select(i => new System.Windows.Point(x + i % 4 * 34, y + i / 4 * 34)).ToArray();
        var badges = DeploymentOverlayElement.Layout(targets);
        Assert.Equal(badges, DeploymentOverlayElement.Layout(targets));
        var occupied = new List<System.Windows.Rect>();
        foreach (var badge in badges)
        {
            Assert.True(badge.HasValue);
            var bounds = DeploymentOverlayElement.BadgeBounds(badge.Value);
            Assert.True(new System.Windows.Rect(0, 0, 1920, 1080).Contains(bounds));
            Assert.DoesNotContain(occupied, other => other.IntersectsWith(bounds));
            Assert.DoesNotContain(targets, p => System.Windows.Rect.Inflate(bounds, 24, 24).Contains(p));
            occupied.Add(bounds);
        }
    }

    [Fact]
    public void IsolatedBadgesPreferShortVerticalLeaders()
    {
        System.Windows.Point[] targets = [new(450, 600), new(800, 600)];
        var badges = DeploymentOverlayElement.Layout(targets);
        for (var i = 0; i < targets.Length; i++)
        {
            Assert.True(badges[i].HasValue);
            var offset = badges[i].GetValueOrDefault() - targets[i];
            Assert.Equal(0, offset.X);
            Assert.InRange(offset.Y, -100, -80);
        }
    }

    private static ScriptInstructionDocument Place(string id, int x) => new()
    {
        CommandType = "PlaceMonkey", MonkeyBindingId = id, SelectedMonkeyTower = "DartMonkey",
        PositionX = x, PositionY = 400, PlacementDetectionEnabled = false
    };

    private static ScriptTaskFlow Flow() => ScriptTaskFlowService.Instance.Build(new ScriptDocument
    {
        Instructions =
        [
            Place("A", 200), Place("B", 800),
            new() { CommandType = "UpgradeMonkey", TargetMonkeyBindingId = "a", UpgradePath = "Top", UpgradeCount = 2 },
            new() { CommandType = "SwitchMonkeyTarget", TargetMonkeyBindingId = "A" },
            new() { CommandType = "SetMonkeyAbility", TargetMonkeyBindingId = "A" },
            new() { CommandType = "ModifyMonkeyCoordinate", TargetMonkeyBindingId = "A", PositionX = 500 },
            new() { CommandType = "Wait", WaitMode = "Time", WaitTimeMilliseconds = 10, TargetMonkeyBindingId = "A" },
            new() { CommandType = "ActivateAbility", SelectedActivatedAbility = "ActivatedAbility1", TargetMonkeyBindingId = "A" },
            new() { CommandType = "ModifyMonkeyCoordinate", TargetMonkeyBindingId = "B", PositionX = 910, PositionY = 420 },
            new() { CommandType = "SellMonkey", TargetMonkeyBindingId = "A" },
            Place("C", 200)
        ]
    });

    [Fact]
    public void ManualOverlayUsesReplayedStateWithoutClaimingMeasurements()
    {
        var flow = Flow();
        var state = new ScriptExecutionState();
        state.SeedMonkeyStates(flow.Document.MonkeyObjects);
        ScriptExecutionRuntimeContextBuilder.Build(flow, state, 9);
        var run = DeploymentRun.ForOverlay(flow, state, 9);
        Assert.Same(state, run.State);
        var snap = run.Snapshot();
        Assert.Equal("A", snap.Current?.BindingId);
        Assert.Equal("C", snap.Next?.BindingId);
        var b = Assert.Single(snap.Objects, o => o.BindingId == "B");
        Assert.Equal(910d, b.X);
        Assert.Null(b.ObservedLevels);
        Assert.DoesNotContain(DeploymentMarker.Build(run.Plan, snap), m => m.Tower.BindingId == "B");
        Assert.False(run.Begin());
        run.Complete(flow.Steps[9], false);
        Assert.Equal("C", Assert.Single(DeploymentMarker.Build(run.Plan, run.Snapshot())).Tower.BindingId);
    }

    [Fact]
    public void OverlayOverridePreservesAbsentAndExplicitFalse()
    {
        var args = new Dictionary<string, object?>();
        var request = new RobotActionRequest { Parameters = args };
        Assert.Null(RobotScriptAction.OverlayOverride(request));
        args["overlay"] = JsonSerializer.SerializeToElement(false);
        Assert.False(RobotScriptAction.OverlayOverride(request));
        args["overlay"] = true;
        Assert.True(RobotScriptAction.OverlayOverride(request));
        args["overlay"] = "true";
        Assert.Null(RobotScriptAction.Prepare(DeploymentPlan.Build(Flow()), request));
    }

    private static DeploymentRun Cooperate(DeploymentPlan plan) =>
        new(plan, new Dictionary<string, int> { ["A"] = 200, ["B"] = 200, ["C"] = 200 });

    private ScriptExecutionOptions Options(DeploymentRun run, Func<GameStageStateSnapshot?> frames,
        int start = 0, int? end = null) => new()
    {
        Deployment = run, RequireCaptureService = false, RequireTargetWindow = false,
        StartStepIndex = start, EndStepIndexExclusive = end, OverrideInstructionIntervalMs = 0,
        HumanizationPolicy = ScriptHumanizationPolicy.Off,
        RuntimeServices = new()
        {
            Capture = new NullScriptCaptureService(), Input = _input,
            GameStageState = new QueueGameStageStateService([]) { SnapshotFactory = frames }
        }
    };

    private GameStageStateSnapshot Frame(bool placing, int gold = 500, bool battle = true) => new()
    {
        SourceFrameSequence = ++_sequence, IsInLevel = battle, IsPlacingMonkey = placing, Gold = gold
    };

    [Fact]
    public async Task OccupiedOrigin_ResumeFromActualState_SkipsOnlyAAndRechecksC()
    {
        var flow = Flow();
        var plan = DeploymentPlan.Build(flow);
        var run = Cooperate(plan);
        Assert.Empty(_input.Clicks);
        Assert.Equal(2, DeploymentMarker.Build(plan, null).Count());
        Assert.Equal(2, plan.Towers[0].FinalLevels?.Top);
        Assert.Equal(9, plan.Towers[0].SellIndex);
        Assert.Equal(500, plan.Steps[5].X);
        Assert.Null(plan.Steps[6].BindingId);
        Assert.Null(plan.Steps[7].BindingId);
        GameStageStateSnapshot Observe()
        {
            var presses = _input.PressedHotkeys.Count;
            return Frame(presses switch
            {
                1 => _input.PressedKeys.Count == 0,
                2 => _input.Clicks.Count < 6,
                4 => _input.Clicks.Count < 7,
                _ => false
            });
        }
        var first = await _executor.ExecuteAsync(flow, Options(run, Observe, end: 2));
        Assert.True(first.Status == ScriptExecutionStatus.Completed, first.Exception?.ToString());
        var snapshot = run.Snapshot();
        Assert.Equal("A", snapshot.Current?.BindingId);
        var marker = Assert.Single(DeploymentMarker.Build(plan, snapshot));
        Assert.Equal("Yielded", marker.Object?.Status);
        Assert.Null(marker.Object?.ObservedLevels);
        Assert.Equal(2, marker.Tower.FinalLevels?.Top);
        Assert.False(run.State.TryGetMonkeyState("A", out _));
        Assert.Throws<InvalidOperationException>(() => run.Restore(Flow(), 2));
        Assert.Equal(0, Cooperate(plan).Snapshot().YieldedCount);

        var paused = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _executor.ProgressChanged += (_, state) =>
        {
            if (state.CurrentStepIndex == 6 && state.CurrentCheckpoint == "StepEntered") _executor.RequestPause();
            if (state.RunState == ScriptExecutionRunState.Paused) paused.TrySetResult();
        };
        var second = _executor.ExecuteAsync(flow, Options(run, Observe, start: 2));
        await paused.Task.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.True(_executor.Resume());
        var result = await second.WaitAsync(TimeSpan.FromSeconds(6));
        Assert.True(result.Status == ScriptExecutionStatus.Completed, result.Exception?.ToString());
        var final = run.Snapshot();
        Assert.Equal([2, 3, 4, 5, 9], final.SkippedIndices);
        Assert.Equal("BindingYielded", final.SkipReason);
        Assert.Equal([200d, 204d, 200d, 196d, 200d, 800d, 200d], _input.Clicks.Select(c => c.Coordinate.X));
        Assert.Equal(910, final.Objects.Single(o => o.BindingId == "B").X);
        Assert.Equal("Placed", final.Objects.Single(o => o.BindingId == "C").Status);
        Assert.Single(_input.PressedKeys);
        Assert.Equal(4, _input.PressedHotkeys.Count);
        Assert.Equal(1, snapshot.YieldedCount);
        Assert.Empty(snapshot.SkippedIndices);
    }

    [Fact]
    public async Task AdjustmentAfterInterruptedPlacement_RearmsOnceAndRecordsActualPoint()
    {
        var flow = Flow();
        var run = Cooperate(DeploymentPlan.Build(flow));
        var adjustmentFrames = 0;
        GameStageStateSnapshot Observe()
        {
            if (run.PlacementPhase == "PlacementAdjustment")
            {
                adjustmentFrames++;
                return Frame(_input.PressedHotkeys.Count == 2, battle: adjustmentFrames > 2);
            }
            return Frame(_input.PressedHotkeys.Count > 0 && _input.Clicks.Count < 2);
        }
        var result = await _executor.ExecuteAsync(flow, Options(run, Observe, end: 1));
        Assert.True(result.Status == ScriptExecutionStatus.Completed, result.Exception?.ToString());
        Assert.Equal(2, _input.PressedHotkeys.Count);
        Assert.Equal([200d, 204d], _input.Clicks.Select(c => c.Coordinate.X));
        Assert.Equal(204, Assert.Single(run.Snapshot().Objects).X);
        Assert.Equal(0, run.Snapshot().YieldedCount);
    }

    [Fact]
    public async Task DebitBeforePlacementExit_WaitsForTwoConsecutiveExitsWithoutAnotherClick()
    {
        var flow = Flow();
        var run = Cooperate(DeploymentPlan.Build(flow));
        var observations = 0;
        GameStageStateSnapshot Observe()
        {
            if (_input.Clicks.Count == 0) return Frame(_input.PressedHotkeys.Count > 0, 450);
            // The balance updates while cancelPlacement is still visible. A single
            // pause frame between two placement frames must not end verification.
            return ++observations switch
            {
                1 or 2 => Frame(true, 150),
                3 => Frame(false, 150),
                4 => Frame(true, 155),
                _ => Frame(false, 155)
            };
        }
        var result = await _executor.ExecuteAsync(flow, Options(run, Observe, end: 1));
        Assert.True(result.Status == ScriptExecutionStatus.Completed, result.Exception?.ToString());
        Assert.True(observations >= 6);
        Assert.Equal("Placed", Assert.Single(run.Snapshot().Objects).Status);
        Assert.Single(_input.Clicks);
        Assert.Single(_input.PressedHotkeys);
        Assert.Empty(_input.PressedKeys);
    }

    [Fact]
    public async Task IncomeAfterDebit_NeverReenablesAdjustmentOrYieldWhilePlacementRemainsActive()
    {
        var flow = Flow();
        var run = Cooperate(DeploymentPlan.Build(flow));
        var clicked = DateTimeOffset.MaxValue;
        GameStageStateSnapshot Observe()
        {
            if (_input.Clicks.Count == 0) return Frame(_input.PressedHotkeys.Count > 0, 450);
            if (clicked == DateTimeOffset.MaxValue) clicked = DateTimeOffset.UtcNow;
            return Frame(true, DateTimeOffset.UtcNow - clicked < TimeSpan.FromSeconds(1) ? 150 : 500);
        }
        var result = await _executor.ExecuteAsync(flow, Options(run, Observe, end: 1));
        Assert.Equal(ScriptExecutionStatus.Failed, result.Status);
        Assert.Equal("PlacementUncertain", Assert.IsType<ScriptExecutionException>(result.Exception).Checkpoint);
        Assert.Empty(run.Snapshot().Objects);
        Assert.Single(_input.Clicks);
        Assert.Single(_input.PressedHotkeys);
        Assert.Empty(_input.PressedKeys);
    }

    [Fact]
    public async Task LateExitIsPlacementAndFailedCleanupDoesNotYield()
    {
        var flow = Flow();
        var plan = DeploymentPlan.Build(flow);
        var run = Cooperate(plan);
        var postClick = 0;
        var result = await _executor.ExecuteAsync(flow, Options(run, () =>
            Frame(_input.PressedHotkeys.Count > 0 && (_input.Clicks.Count == 0 || ++postClick < 6)), end: 1));
        Assert.Equal(ScriptExecutionStatus.Completed, result.Status);
        Assert.Equal("Placed", Assert.Single(run.Snapshot().Objects).Status);
        Assert.Empty(_input.PressedKeys);

        var second = Cooperate(plan);
        var failure = await _executor.ExecuteAsync(flow, Options(second, () =>
            Frame(_input.PressedHotkeys.Count > 1, battle: _input.PressedKeys.Count == 0), end: 1));
        Assert.Equal(ScriptExecutionStatus.Failed, failure.Status);
        Assert.Single(_input.PressedKeys);
        Assert.Empty(second.Snapshot().Objects);
    }

    [Fact]
    public void PreviewKeepsUnresolvedStepIndexAndHeroDoesNotGetATowerRoute()
    {
        var document = new ScriptDocument
        {
            Instructions =
            [
                new() { CommandType = "PlaceMonkey", SelectedMonkeyTower = "Hero:Quincy", MonkeyBindingId = "hero" },
                new() { CommandType = "FutureJump" },
                new() { CommandType = "SellMonkey", TargetMonkeyBindingId = "missing" }
            ]
        };
        var plan = DeploymentPlan.Build(ScriptTaskFlowService.Instance.BuildPreview(document));
        Assert.Null(Assert.Single(plan.Towers).FinalLevels);
        Assert.Equal("FutureJump", plan.Steps[1].Command);
        Assert.Contains(plan.Warnings, w => w.Index == 1 && w.Code == "UnknownCommand" && w.Blocking);
        Assert.Contains(plan.Warnings, w => w.Index == 2 && w.Code == "UnresolvedTarget" && w.Blocking);
        Assert.False(plan.CooperativeCompatible);
        Assert.Throws<System.IO.InvalidDataException>(() => ScriptTaskFlowService.Instance.Build(document));
    }

    [Theory]
    [InlineData("funds")]
    [InlineData("inactive")]
    [InlineData("network")]
    [InlineData("expired")]
    [InlineData("duplicate")]
    [InlineData("spent")]
    public async Task InsufficientEvidence_NeverYieldsOrRepeatsPurchase(string reason)
    {
        var flow = Flow();
        var run = Cooperate(DeploymentPlan.Build(flow));
        var frozen = Frame(true);
        GameStageStateSnapshot Observe()
        {
            if (reason == "funds") return Frame(false, 199);
            if (_input.Clicks.Count == 0) return Frame(reason != "inactive" && _input.PressedHotkeys.Count > 0);
            return reason switch
            {
                "network" => Frame(true, battle: false),
                "spent" => Frame(true, 100),
                "expired" => new() { SourceFrameSequence = ++_sequence, IsInLevel = true, IsPlacingMonkey = true,
                    Gold = 500, ValidUntil = DateTimeOffset.UtcNow.AddSeconds(-1) },
                _ => frozen
            };
        }
        using var stop = new CancellationTokenSource(900);
        var result = await _executor.ExecuteAsync(flow, Options(run, Observe, end: 1), stop.Token);
        Assert.NotEqual(ScriptExecutionStatus.Completed, result.Status);
        Assert.Empty(run.Snapshot().Objects);
        Assert.Equal(reason is "funds" or "inactive" ? 0 : 1, _input.Clicks.Count);
        Assert.Throws<InvalidOperationException>(() => run.Restore(flow, 0));
    }

    [Fact]
    public void Contract_RequiresMatchingRevisionAndPrices_RejectsUnsafeCommands()
    {
        var flow = Flow();
        var plan = DeploymentPlan.Build(flow);
        var args = new Dictionary<string, object?>();
        var request = new RobotActionRequest { Parameters = args };
        Assert.False(RobotScriptAction.Prepare(plan, request)?.Cooperative);
        args["executionMode"] = "coop";
        Assert.Null(RobotScriptAction.Prepare(plan, request));
        args["executionMode"] = "cooperative";
        args["planRevision"] = plan.PlanRevision;
        Assert.Null(RobotScriptAction.Prepare(plan, request));
        args["minimumGold"] = JsonSerializer.SerializeToElement(new { A = 170, B = 170, C = 170 });
        Assert.True(RobotScriptAction.Prepare(plan, request)?.Cooperative);
        flow.Document.Instructions[0].PositionX++;
        Assert.Null(RobotScriptAction.Prepare(DeploymentPlan.Build(flow), request));
        flow.Document.Instructions.Add(new() { CommandType = "MouseClick" });
        var unsafePlan = DeploymentPlan.Build(ScriptTaskFlowService.Instance.Build(flow.Document));
        Assert.False(unsafePlan.CooperativeCompatible);
        Assert.Contains(new RobotScriptAction().Metadata.Parameters,
            p => p.Key == "executionMode" && p.AllowedValues.Contains("cooperative"));
    }
}
