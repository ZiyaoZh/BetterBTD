using System.Text.Json;
using BetterBTD.Core.Config;
using BetterBTD.Core.GameControl;
using BetterBTD.Core.RobotControl;
using BetterBTD.Core.ScriptExecution;
using BetterBTD.Core.ScriptExecution.Humanization;
using BetterBTD.Models.AutoTasks;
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
        PositionX = x, PositionY = 400, PlacementDetectionEnabled = true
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
        new(plan, cooperative: true);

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

    private bool ProbeActive(int press) =>
        _input.PressedHotkeys.Count == press && _input.PressedKeys.Count == 0;

    [Fact]
    public async Task ProbeRepeatsAfterDelayedExitAndRequiresEscapeBeforeCommit()
    {
        var flow = Flow();
        var run = Cooperate(DeploymentPlan.Build(flow));
        var delayed = 0;
        var escapeReads = 0;
        GameStageStateSnapshot Observe()
        {
            if (_input.PressedKeys.Count > 0)
            {
                Assert.Empty(run.Snapshot().Objects);
                return Frame(++escapeReads <= 2);
            }
            return Frame(_input.PressedHotkeys.Count switch
            {
                1 => _input.Clicks.Count == 0,
                2 => _input.Clicks.Count == 1 || ++delayed <= 4,
                3 => true,
                _ => false
            });
        }
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var result = await _executor.ExecuteAsync(flow, Options(run, Observe, end: 1), stop.Token);
        Assert.True(result.Status == ScriptExecutionStatus.Completed, result.Exception?.ToString());
        Assert.Equal(3, _input.PressedHotkeys.Count);
        Assert.Single(_input.PressedHotkeys.Select(h => (h.Key, h.Modifiers)).Distinct());
        Assert.Equal([200d, 200d, 200d], _input.Clicks.Select(c => c.Coordinate.X));
        Assert.Equal(KeyId.Escape, Assert.Single(_input.PressedKeys));
        Assert.True(escapeReads >= 4);
        Assert.Equal("Placed", Assert.Single(run.Snapshot().Objects).Status);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task ProbeWithoutAffordablePreviewAcceptsPreviousClickAfterOneSecond(int purchases)
    {
        var flow = Flow();
        var run = Cooperate(DeploymentPlan.Build(flow));
        DateTimeOffset? beforeRetry = null;
        GameStageStateSnapshot Observe()
        {
            var clicks = _input.Clicks.Count;
            if (clicks == purchases && _input.PressedHotkeys.Count == purchases)
                beforeRetry = DateTimeOffset.UtcNow;
            return Frame(clicks < purchases && _input.PressedHotkeys.Count > clicks,
                gold: clicks == purchases ? 0 : 500);
        }

        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var result = await _executor.ExecuteAsync(flow, Options(run, Observe, end: 1), stop.Token);
        Assert.True(result.Status == ScriptExecutionStatus.Completed, result.Exception?.ToString());
        Assert.True(_input.PressedHotkeys.Count > purchases);
        Assert.True(DateTimeOffset.UtcNow - beforeRetry >= TimeSpan.FromSeconds(1));
        Assert.Equal(purchases, _input.Clicks.Count);
        Assert.Empty(_input.PressedKeys);
        Assert.Equal("Placed", Assert.Single(run.Snapshot().Objects).Status);
    }

    [Theory]
    [InlineData("noPreview")]
    [InlineData("unknownOutcome")]
    [InlineData("noEscapeExit")]
    public async Task InconclusiveProbeNeverCommitsOrResumesSearch(string failure)
    {
        var flow = Flow();
        var run = Cooperate(DeploymentPlan.Build(flow));
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var reads = 0;
        GameStageStateSnapshot? Observe()
        {
            if (_input.PressedHotkeys.Count < 2)
                return Frame(_input.PressedHotkeys.Count == 1 && _input.Clicks.Count == 0);
            if (failure == "noPreview")
            {
                if (++reads == 6) stop.Cancel();
                return reads switch
                {
                    1 => new() { IsInLevel = true, IsPlacingMonkey = true, SourceFrameSequence = ++_sequence,
                        CapturedAt = DateTimeOffset.UtcNow.AddSeconds(-1) },
                    2 => Frame(true, battle: false),
                    _ => null
                };
            }
            if (_input.Clicks.Count == 1 || failure == "noEscapeExit") return Frame(true);
            return (++reads % 4) switch
            {
                0 => null,
                1 => Frame(true, battle: false),
                2 => new() { IsInLevel = true, IsPlacingMonkey = true, SourceFrameSequence = ++_sequence,
                    ValidUntil = DateTimeOffset.UtcNow.AddSeconds(-1) },
                _ => new() { IsInLevel = true, IsPlacingMonkey = true, SourceFrameSequence = 1 }
            };
        }
        var result = await _executor.ExecuteAsync(flow, Options(run, Observe, end: 1), stop.Token);
        Assert.NotEqual(ScriptExecutionStatus.Completed, result.Status);
        Assert.Equal(failure == "noPreview", stop.IsCancellationRequested);
        Assert.Empty(run.Snapshot().Objects);
        Assert.Equal(failure == "noPreview" ? 1 : 2, _input.Clicks.Count);
        Assert.Equal(failure == "noEscapeExit" ? 1 : 0, _input.PressedKeys.Count);
        Assert.All(_input.Clicks, c => Assert.Equal(200, c.Coordinate.X));
    }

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
                3 => _input.PressedKeys.Count == 1,
                5 => _input.Clicks.Count < 8,
                6 => _input.PressedKeys.Count == 2,
                _ => false
            });
        }
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var first = await _executor.ExecuteAsync(flow, Options(run, Observe, end: 2), stop.Token);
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
        var second = _executor.ExecuteAsync(flow, Options(run, Observe, start: 2), stop.Token);
        await paused.Task.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.True(_executor.Resume());
        var result = await second.WaitAsync(TimeSpan.FromSeconds(6));
        Assert.True(result.Status == ScriptExecutionStatus.Completed, result.Exception?.ToString());
        var final = run.Snapshot();
        Assert.Equal([2, 3, 4, 5, 9], final.SkippedIndices);
        Assert.Equal("BindingYielded", final.SkipReason);
        Assert.Equal([200d, 201d, 201d, 200d, 199d, 800d, 800d, 200d, 200d], _input.Clicks.Select(c => c.Coordinate.X));
        Assert.Equal(910, final.Objects.Single(o => o.BindingId == "B").X);
        Assert.Equal("Placed", final.Objects.Single(o => o.BindingId == "C").Status);
        Assert.Equal([KeyId.Escape, KeyId.Escape, KeyId.Escape], _input.PressedKeys);
        Assert.Equal(6, _input.PressedHotkeys.Count);
        Assert.Equal(1, snapshot.YieldedCount);
        Assert.Empty(snapshot.SkippedIndices);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PlacementRetriesUntilSelectedRegardlessOfGold(bool cooperative)
    {
        var flow = Flow();
        var run = new DeploymentRun(DeploymentPlan.Build(flow), cooperative);
        GameStageStateSnapshot Observe() => new()
        {
            IsInLevel = true, SourceFrameSequence = ++_sequence,
            IsPlacingMonkey = _input.PressedHotkeys.Count >= 7 && (_input.Clicks.Count == 0 || ProbeActive(8)),
            Gold = _sequence % 2 == 0 ? null : 0
        };
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var result = await _executor.ExecuteAsync(flow, Options(run, Observe, end: 1), stop.Token);
        Assert.True(result.Status == ScriptExecutionStatus.Completed, result.Exception?.ToString());
        Assert.Equal(cooperative ? 8 : 7, _input.PressedHotkeys.Count);
        Assert.All(_input.MovedCoordinates, point => Assert.Equal(200, point.X));
        Assert.Equal(cooperative ? 2 : 1, _input.Clicks.Count);
        Assert.Equal("Placed", Assert.Single(run.Snapshot().Objects).Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DisabledDetectionUsesSingleUncheckedClick(bool cooperative)
    {
        var flow = Flow();
        flow.Steps[0].Instruction.PlacementDetectionEnabled = false;
        var run = new DeploymentRun(DeploymentPlan.Build(flow), cooperative);
        var result = await _executor.ExecuteAsync(flow, Options(run, () => Frame(false, 0), end: 1));
        Assert.Equal(ScriptExecutionStatus.Completed, result.Status);
        Assert.Single(_input.PressedHotkeys);
        Assert.Single(_input.Clicks);
        Assert.Equal("Unverified", Assert.Single(run.Snapshot().Objects).Status);
    }

    [Fact]
    public async Task DisabledAdjustmentRetriesOnlyOriginalPointBeforeYielding()
    {
        var flow = Flow();
        flow.Steps[0].Instruction.PlacementFailureAdjustmentEnabled = false;
        var run = Cooperate(DeploymentPlan.Build(flow));
        GameStageStateSnapshot Observe() => Frame(_input.PressedHotkeys.Count > _input.PressedKeys.Count);
        var result = await _executor.ExecuteAsync(flow, Options(run, Observe, end: 1));
        Assert.Equal(ScriptExecutionStatus.Completed, result.Status);
        Assert.Equal([200d, 200d, 200d], _input.Clicks.Select(c => c.Coordinate.X));
        Assert.Equal(1, run.Snapshot().YieldedCount);
    }

    [Fact]
    public async Task CyclicPlacement_HiddenRoundDuringAdjustment_ExhaustsCandidatesAndYields()
    {
        var flow = Flow();
        flow.Steps[0].Instruction.AdditionalCoordinates = [new(300, 400)];
        var run = Cooperate(DeploymentPlan.Build(flow));
        GameStageStateSnapshot Observe() => _input.PressedHotkeys.Count == 0
            ? new GameStageStateSnapshot
            {
                SourceFrameSequence = ++_sequence, IsInLevel = true, IsPlacingMonkey = false,
                Round = 7, IsWaitingForRoundStart = false
            }
            : Frame(_input.PressedKeys.Count == 0);

        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var result = await _executor.ExecuteAsync(flow, Options(run, Observe, end: 1), stop.Token);

        Assert.True(result.Status == ScriptExecutionStatus.Completed, result.Exception?.ToString());
        Assert.Equal([300d, 301d, 301d, 300d, 299d], _input.Clicks.Select(c => c.Coordinate.X));
        Assert.Single(_input.PressedHotkeys);
        Assert.Equal(1, run.Snapshot().YieldedCount);
    }

    [Fact]
    public async Task CyclicPlacement_AdjustmentUsesNewRoundThenRetainsItWhenHidden()
    {
        var flow = Flow();
        flow.Steps[0].Instruction.AdditionalCoordinates = [new(300, 400)];
        var run = Cooperate(DeploymentPlan.Build(flow));
        GameStageStateSnapshot Observe() => new()
        {
            SourceFrameSequence = ++_sequence, IsInLevel = true,
            IsPlacingMonkey = ProbeActive(2) || _input.PressedHotkeys.Count > 0 && _input.Clicks.Count < 3,
            Round = _input.Clicks.Count switch { 0 => 6, 1 => 7, _ => null },
            IsWaitingForRoundStart = false
        };

        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var result = await _executor.ExecuteAsync(flow, Options(run, Observe, end: 1), stop.Token);

        Assert.True(result.Status == ScriptExecutionStatus.Completed, result.Exception?.ToString());
        Assert.Equal([200d, 301d, 301d, 301d], _input.Clicks.Select(c => c.Coordinate.X));
        Assert.Equal(301, Assert.Single(run.Snapshot().Objects).X);
        Assert.Equal(0, run.Snapshot().YieldedCount);
    }

    [Fact]
    public async Task DialogDuringAdjustmentMoveRearmsAtSamePointBeforeMouseDown()
    {
        var flow = Flow();
        var run = Cooperate(DeploymentPlan.Build(flow));
        var interrupted = false;
        var cached = new GameStageStateSnapshot
        {
            CapturedAt = DateTimeOffset.UtcNow.AddSeconds(-1), IsInLevel = true, IsPlacingMonkey = true
        };
        var readsAfterMove = 0;
        GameStageStateSnapshot Observe()
        {
            if (_input.MovedCoordinates.LastOrDefault().X == 201 && !interrupted)
            {
                if (++readsAfterMove == 1) return cached;
                interrupted = true;
                return Frame(false, battle: false);
            }
            return Frame(ProbeActive(3) || _input.PressedHotkeys.Count == (interrupted ? 2 : 1) && _input.Clicks.Count < 2);
        }

        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var result = await _executor.ExecuteAsync(flow, Options(run, Observe, end: 1), stop.Token);
        Assert.True(result.Status == ScriptExecutionStatus.Completed, result.Exception?.ToString());
        Assert.True(interrupted);
        Assert.Equal(3, _input.PressedHotkeys.Count);
        Assert.Equal([200d, 201d, 201d], _input.MovedCoordinates.Select(p => p.X));
        Assert.Equal([200d, 201d, 201d], _input.Clicks.Select(c => c.Coordinate.X));
        Assert.Equal(201, Assert.Single(run.Snapshot().Objects).X);
    }

    [Fact]
    public async Task TransientPlacementExitAndDuplicateFrameDoNotCommitOccupiedPoint()
    {
        var flow = Flow();
        var run = Cooperate(DeploymentPlan.Build(flow));
        GameStageStateSnapshot? exit = null;
        var reads = 0;
        GameStageStateSnapshot Observe()
        {
            if (_input.Clicks.Count == 1 && ++reads <= 2) return exit ??= Frame(false);
            return Frame(ProbeActive(2) || _input.PressedHotkeys.Count > 0 && _input.Clicks.Count < 2);
        }

        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var result = await _executor.ExecuteAsync(flow, Options(run, Observe, end: 1), stop.Token);
        Assert.True(result.Status == ScriptExecutionStatus.Completed, result.Exception?.ToString());
        Assert.Equal([200d, 201d, 201d], _input.Clicks.Select(c => c.Coordinate.X));
        Assert.Equal(201, Assert.Single(run.Snapshot().Objects).X);
        Assert.Equal(2, _input.PressedHotkeys.Count);
    }

    [Fact]
    public async Task AdjustmentAfterInterruptedPlacement_RearmsOnceAndRecordsActualPoint()
    {
        var flow = Flow();
        var run = Cooperate(DeploymentPlan.Build(flow));
        var adjustmentFrames = 0;
        GameStageStateSnapshot Observe()
        {
            if (run.PlacementPhase == "PlacementOutcome" && _input.Clicks.Count == 1)
                return Frame(false, battle: false);
            if (run.PlacementPhase == "PlacementAdjustment")
            {
                adjustmentFrames++;
                return Frame(_input.PressedHotkeys.Count == 2, battle: adjustmentFrames > 2);
            }
            return Frame(ProbeActive(3) || _input.PressedHotkeys.Count > 0 && _input.Clicks.Count < 2);
        }
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var result = await _executor.ExecuteAsync(flow, Options(run, Observe, end: 1), stop.Token);
        Assert.True(result.Status == ScriptExecutionStatus.Completed, result.Exception?.ToString());
        Assert.Equal(3, _input.PressedHotkeys.Count);
        Assert.Equal([200d, 201d, 201d], _input.Clicks.Select(c => c.Coordinate.X));
        Assert.Equal(201, Assert.Single(run.Snapshot().Objects).X);
        Assert.Equal(0, run.Snapshot().YieldedCount);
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

    [Fact]
    public async Task CancellationWhileWaitingForSelectionNeverYieldsOrClicks()
    {
        var flow = Flow();
        var run = Cooperate(DeploymentPlan.Build(flow));
        using var stop = new CancellationTokenSource(500);
        var result = await _executor.ExecuteAsync(flow, Options(run, () => Frame(false, 0), end: 1), stop.Token);
        Assert.NotEqual(ScriptExecutionStatus.Completed, result.Status);
        Assert.Empty(run.Snapshot().Objects);
        Assert.Empty(_input.Clicks);
        Assert.Throws<InvalidOperationException>(() => run.Restore(flow, 0));
    }

    [Fact]
    public async Task ResumeTicketRestoresWaitOnceWithoutReplayingYieldedPrefix()
    {
        var flow = Flow();
        var run = Cooperate(DeploymentPlan.Build(flow));
        run.Restore(flow, 0);
        run.Yield("A");
        for (var i = 0; i < 6; i++)
        {
            var skip = run.Begin();
            run.Complete(flow.Steps[i], skip);
        }
        Assert.False(run.Begin());
        var recovery = new RobotScriptRecovery();
        recovery.Save("robot-1", "script", 7, run, 6, "image");
        var entry = JsonSerializer.SerializeToElement(recovery.Describe("robot-1", false));
        Assert.Equal(JsonValueKind.Null, entry.GetProperty("screenshot").ValueKind);
        var ticket = Assert.IsType<string>(entry.GetProperty("ticket").GetString());
        var frame = new RobotGameStateSnapshot
        {
            UiState = GameUiStateId.InLevel, PageId = "battle", Round = 32, IsCoop = true,
            SourceFrameSequence = 49, ValidUntil = DateTimeOffset.UtcNow.AddMinutes(1)
        };
        Assert.False(recovery.TryResume(ticket, "script", "changed", 7, frame, "robot-2", out _));
        Assert.False(recovery.TryResume(ticket, "script", run.Plan.PlanRevision, 8, frame, "robot-2", out _));
        Assert.True(recovery.TryResume(ticket, "script", run.Plan.PlanRevision, 7, frame, null, out _));
        Assert.True(recovery.TryResume(ticket, "script", run.Plan.PlanRevision, 7, frame, "robot-2", out var saved));
        Assert.Same(run, saved);
        Assert.False(recovery.TryResume(ticket, "script", run.Plan.PlanRevision, 7, frame, "robot-3", out _));
        var result = await _executor.ExecuteAsync(flow, Options(run, () => Frame(false), run.Cursor, 7));
        Assert.Equal(ScriptExecutionStatus.Completed, result.Status);
        Assert.Equal(7, run.Cursor);
        Assert.Contains(run.Snapshot().Objects, o => o.BindingId == "A" && o.Status == "Yielded");
        Assert.Empty(_input.Clicks);
        Assert.Empty(_input.PressedHotkeys);
        Assert.Equal(7, RobotScriptAction.ToActionResult("script", result, run, 6).Data["executedStepCount"]);
    }

    [Fact]
    public void UpgradeResumeRequiresKnownBindingAndConsistentLevels()
    {
        var flow = Flow();
        var run = Cooperate(DeploymentPlan.Build(flow));
        run.Restore(flow, 0);
        var a = run.State.UpsertMonkeyState("A", "DartMonkey", "DartMonkey");
        a.LastKnownCoordinate = new System.Windows.Point(200, 400);
        run.Begin();
        run.Complete(flow.Steps[0], false);
        run.Begin();
        run.Complete(flow.Steps[1], false);
        run.Begin();
        Assert.Equal("VerifyUpgrade", run.RetryKind(2));
        a.ExpectedUpgradeLevels = new(2, 0, 0);
        Assert.Null(run.RetryKind(2));
        a.ExpectedUpgradeLevels = new(0, 0, 0);
        Assert.True(run.PrepareRetry(2));
        Assert.True(run.RecheckingUpgrade);
        Assert.True(run.MatchesRetryLevels(new(0, 0, 0)));
        Assert.True(run.MatchesRetryLevels(new(1, 0, 0)));
        Assert.True(run.MatchesRetryLevels(new(2, 0, 0)));
        Assert.False(run.MatchesRetryLevels(new(0, 1, 0)));
        Assert.False(run.MatchesRetryLevels(new(3, 0, 0)));
    }

    [Fact]
    public void UnknownPlacementAndChangedMatchCannotResume()
    {
        var run = Cooperate(DeploymentPlan.Build(Flow()));
        var recovery = new RobotScriptRecovery();
        recovery.Save("robot-1", "script", 7, run, 0, null);
        recovery.Observe(new RobotGameStateSnapshot { PageId = "defeat", SourceFrameSequence = 1,
            ValidUntil = DateTimeOffset.UtcNow.AddMinutes(1) });
        Assert.Equal(JsonValueKind.Null, JsonSerializer.SerializeToElement(recovery.Describe("robot-1", false))
            .GetProperty("ticket").ValueKind);
        run.Begin();
        Assert.False(run.PrepareRetry(0));
        Assert.Null(run.RetryKind(1));
        recovery.Save("robot-2", "script", 7, run, 0, null);
        Assert.Null(recovery.Describe("robot-1", true));
        Assert.Equal(JsonValueKind.Null, JsonSerializer.SerializeToElement(recovery.Describe("robot-2", true))
            .GetProperty("ticket").ValueKind);
    }

    [Fact]
    public void Contract_RequiresMatchingRevisionAndSupportedParameters()
    {
        var flow = Flow();
        var plan = DeploymentPlan.Build(flow);
        var args = new Dictionary<string, object?>();
        var request = new RobotActionRequest { Parameters = args };
        Assert.False(RobotScriptAction.Prepare(plan, request)?.Cooperative);
        args["executionMode"] = "coop";
        Assert.Null(RobotScriptAction.Prepare(plan, request));
        args["executionMode"] = "cooperative";
        Assert.Null(RobotScriptAction.Prepare(plan, request));
        args["planRevision"] = plan.PlanRevision;
        Assert.DoesNotContain(new RobotScriptAction().Metadata.Parameters, p => p.Key == "minimumGold");
        Assert.True(RobotScriptAction.Prepare(plan, request)?.Cooperative);
        args["resumeTicket"] = "bad";
        Assert.Null(RobotScriptAction.Prepare(plan, request));
        args["resumeTicket"] = Guid.NewGuid().ToString("N");
        Assert.True(RobotScriptAction.Prepare(plan, request)?.Cooperative);
        args.Remove("resumeTicket");
        args["minimumGold"] = JsonSerializer.SerializeToElement(new { A = 170, B = 170, C = 170 });
        Assert.Null(RobotScriptAction.Prepare(plan, request));
        args.Remove("minimumGold");
        flow.Document.Instructions[0].PositionX++;
        Assert.Null(RobotScriptAction.Prepare(DeploymentPlan.Build(flow), request));
        Assert.Contains(new RobotScriptAction().Metadata.Parameters,
            p => p.Key == "executionMode" && p.AllowedValues.Contains("cooperative"));
    }

    [Theory]
    [InlineData("MouseClick")]
    [InlineData("RemoveObstacle")]
    [InlineData("PlaceHeroInventory")]
    public void CooperativePlanChecksOnlyUsedCoordinates(string command)
    {
        var instruction = new ScriptInstructionDocument
        {
            CommandType = command, PositionX = 1920, RequiresAbilityCoordinate = true, SelectedInventoryItem = "Inventory1"
        };
        var flow = ScriptTaskFlowService.Instance.Build(new ScriptDocument { Instructions = [instruction] });
        var plan = DeploymentPlan.Build(flow);
        Assert.False(plan.CooperativeCompatible);
        Assert.Equal("OutsideCanvas", Assert.Single(plan.Warnings).Code);
        if (command == "PlaceHeroInventory")
        {
            instruction.RequiresAbilityCoordinate = false;
            plan = DeploymentPlan.Build(flow);
            Assert.True(plan.CooperativeCompatible);
            Assert.Null(plan.Steps[0].X);
        }
    }

    [Fact]
    public async Task CooperativeScriptRunsIndependentCommandsThroughStandardHandlers()
    {
        var flow = ScriptTaskFlowService.Instance.Build(new ScriptDocument
        {
            Instructions =
            [
                new() { CommandType = "MouseClick", PositionX = 427, PositionY = 1021, ClickCount = 2 },
                new() { CommandType = "RemoveObstacle", PositionX = 321, PositionY = 654, ObstaclePrice = 450 },
                new() { CommandType = "PlaceHeroInventory", SelectedInventoryItem = "Inventory1",
                    RequiresAbilityCoordinate = true, PositionX = 700, PositionY = 400 },
                new() { CommandType = "FreeplayBoundary" }
            ]
        });
        var plan = DeploymentPlan.Build(flow);
        var run = Assert.IsType<DeploymentRun>(RobotScriptAction.Prepare(plan, new RobotActionRequest
        {
            Parameters = new Dictionary<string, object?> { ["executionMode"] = "cooperative", ["planRevision"] = plan.PlanRevision }
        }));
        Assert.True(run.Cooperative);
        Assert.Empty(plan.Towers);
        var stage = new QueueGameStageStateService([Frame(false)],
            [null, new() { ConfirmCoordinate = new(900, 500), CanClick = true, SourceFrameSequence = 12 }, null],
            [],
            [
                new() { Stage = ScriptFreeplayUiStage.VictoryStats, ActionCoordinate = new(960, 910) },
                new() { Stage = ScriptFreeplayUiStage.VictoryRewards, ActionCoordinate = new(1220, 845) },
                new() { Stage = ScriptFreeplayUiStage.FreeplayIntro, ActionCoordinate = new(960, 760) },
                new() { Stage = ScriptFreeplayUiStage.InLevel }
            ]);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var result = await _executor.ExecuteAsync(flow, new ScriptExecutionOptions
        {
            Deployment = run, RequireCaptureService = false, RequireTargetWindow = false,
            OverrideInstructionIntervalMs = 0, HumanizationPolicy = ScriptHumanizationPolicy.Off,
            RuntimeServices = new() { Capture = new NullScriptCaptureService(), Input = _input, GameStageState = stage }
        }, stop.Token);
        Assert.Equal(ScriptExecutionStatus.Completed, result.Status);
        Assert.Equal(4, run.Snapshot().SuccessfulCount);
        Assert.Empty(run.Snapshot().SkippedIndices);
        Assert.Equal(2, _input.PressedHotkeys.Count);
        Assert.Equal(new System.Windows.Point[]
        {
            new(427, 1021), new(427, 1021), new(321, 654), new(900, 500),
            new(700, 400), new(960, 910), new(1220, 845), new(960, 760)
        }, _input.Clicks.Select(click => click.Coordinate));
    }
}
