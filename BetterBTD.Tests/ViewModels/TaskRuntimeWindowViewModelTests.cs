using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.GameElements;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.ViewModels;
using BetterBTD.Services.Tasks.AutoTasks;
using Btd6.AutoVision;
using System.Text.Json;

namespace BetterBTD.Tests.ViewModels;

public sealed class TaskRuntimeWindowViewModelTests
{
    [Fact]
    public void ScriptWindowDisplaysLatestObservedHudAndClearsItOnRestart()
    {
        var script = new ScriptExecutionWindowViewModel(LocalizationService.Instance, "Example", "example.btd", [],
            static (_, _) => Task.CompletedTask, static () => { });
        var initialFields = script.HudFields;
        script.MarkStarting(0);
        script.PostHudSnapshot(new GameUiSnapshot
        {
            State = GameUiStateId.InLevel,
            StageState = new GameStageStateSnapshot { Gold = 750, Round = 7 }
        });
        script.ApplyProgressSnapshot(new ScriptExecutionProgressSnapshot { RunState = ScriptExecutionRunState.Running });
        Assert.Equal("750", script.HudFields[2].Value);
        Assert.Equal("7", script.HudFields[3].Value);

        script.PostHudSnapshot(new GameUiSnapshot { State = GameUiStateId.Victory });
        script.ApplyResult(new ScriptExecutionResult
        {
            Status = ScriptExecutionStatus.Completed, ExecutedStepCount = 0, LastCompletedStepIndex = -1
        });
        Assert.Equal(LocalizationService.Instance.T("CaptureTest.GameUiState.Victory"), script.HudFields[0].Value);
        Assert.Equal("—", script.HudFields[2].Value);

        script.MarkStarting(0);
        Assert.Equal(initialFields.ToArray(), script.HudFields.ToArray());
    }

    [Fact]
    public void RaceStatsShowWinTargetAndKeepFinalResultUntilRestart()
    {
        using var viewModel = CreateViewModel(TimeProvider.System);
        Assert.False(viewModel.HasRaceStats);
        Start(viewModel);
        var snapshot = CreateProgressSnapshot(DateTimeOffset.UtcNow, 0);
        var stats = new RaceRunStats
        {
            Attempts = 3, Wins = 1, Losses = 2, LastTime = "02:18.83", BestTime = "02:18.16",
            EntryStatus = "passActive", RetryStatus = "paid"
        };
        snapshot.RaceStats = stats;
        viewModel.ApplyProgressSnapshot(snapshot);
        Assert.True(viewModel.HasRaceStats);
        Assert.Equal("1 / ∞", viewModel.CompletedStageCountText);
        Assert.Contains("02:18.83", viewModel.RaceStatsText);
        Assert.Contains("02:18.16", viewModel.RaceStatsText);
        Assert.Contains(LocalizationService.Instance.T("Tasks.Runtime.Race.passActive"), viewModel.RaceStatsText);
        Assert.Contains(LocalizationService.Instance.T("Tasks.Runtime.Race.paid"), viewModel.RaceStatsText);

        snapshot.RaceStats = stats with { TargetWins = 2, Wins = 2, Attempts = 4, LastTime = null, RetryStatus = null };
        viewModel.ApplyResult(CreateResult(snapshot));
        Assert.Equal("2 / 2", viewModel.CompletedStageCountText);
        Assert.Contains("—", viewModel.RaceStatsText);
        Assert.DoesNotContain("02:18.83", viewModel.RaceStatsText);
        Start(viewModel);
        Assert.False(viewModel.HasRaceStats);
    }

    [Fact]
    public void ApplyProgressSnapshot_MapsCompletedStageCountAndFormatsLongRuntimeDuration()
    {
        var timeProvider = new ManualTimeProvider(new DateTimeOffset(2026, 8, 10, 14, 32, 8, TimeSpan.Zero));
        using var viewModel = CreateViewModel(timeProvider);

        Start(viewModel);
        viewModel.ApplyProgressSnapshot(CreateProgressSnapshot(
            timeProvider.GetUtcNow() - new TimeSpan(25, 2, 3),
            completedStageCount: 128));

        Assert.Equal("128", viewModel.CompletedStageCountText);
        Assert.Equal("25:02:03", viewModel.RuntimeDurationText);
    }

    [Fact]
    public async Task StartExecutionAgain_ResetsRuntimeMetrics()
    {
        var timeProvider = new ManualTimeProvider(new DateTimeOffset(2026, 8, 10, 14, 32, 8, TimeSpan.Zero));
        var startCount = 0;
        using var viewModel = CreateViewModel(
            timeProvider,
            viewModel =>
            {
                startCount++;
                if (startCount == 1)
                {
                    viewModel.ApplyResult(CreateResult(CreateProgressSnapshot(timeProvider.GetUtcNow(), completedStageCount: 128)));
                }

                return Task.CompletedTask;
            });

        await viewModel.StartCommand.ExecuteAsync(null);
        viewModel.StartCommand.Execute(null);

        Assert.Equal(2, startCount);
        Assert.Equal(LocalizationService.Instance.T("Tasks.Runtime.Metrics.NotStarted"), viewModel.CompletedStageCountText);
        Assert.Equal("00:00:00", viewModel.RuntimeDurationText);

        viewModel.ApplyResult(CreateResult(CreateProgressSnapshot(timeProvider.GetUtcNow(), completedStageCount: 0)));
    }

    [Fact]
    public async Task StartExecution_PreflightRejected_DoesNotEnterRunningStateOrExecute()
    {
        var executionCount = 0;
        using var viewModel = CreateViewModel(
            new ManualTimeProvider(DateTimeOffset.UtcNow),
            _ =>
            {
                executionCount++;
                return Task.CompletedTask;
            },
            (_, _) => Task.FromResult(false));

        await viewModel.StartCommand.ExecuteAsync(null);

        Assert.False(viewModel.IsRunning);
        Assert.Equal(0, executionCount);
    }

    [Fact]
    public async Task CloseDuringPreflight_CancelsPreflightAndDoesNotExecute()
    {
        var preflightStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var executionCount = 0;
        using var viewModel = CreateViewModel(
            new ManualTimeProvider(DateTimeOffset.UtcNow),
            _ =>
            {
                executionCount++;
                return Task.CompletedTask;
            },
            async (_, cancellationToken) =>
            {
                preflightStarted.SetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                return true;
            });

        var startTask = viewModel.StartCommand.ExecuteAsync(null);
        await preflightStarted.Task;
        viewModel.HandleWindowClosing();
        await startTask;

        Assert.False(viewModel.IsRunning);
        Assert.Equal(0, executionCount);
    }

    [Fact]
    public void ApplyResult_FreezesRuntimeDuration()
    {
        var timeProvider = new ManualTimeProvider(new DateTimeOffset(2026, 8, 10, 14, 32, 8, TimeSpan.Zero));
        using var viewModel = CreateViewModel(timeProvider);

        Start(viewModel);
        viewModel.ApplyProgressSnapshot(CreateProgressSnapshot(timeProvider.GetUtcNow(), completedStageCount: 7));
        timeProvider.Advance(TimeSpan.FromMinutes(3));
        viewModel.ApplyResult(CreateResult(CreateProgressSnapshot(timeProvider.GetUtcNow() - TimeSpan.FromMinutes(3), completedStageCount: 8)));

        Assert.Equal("00:03:00", viewModel.RuntimeDurationText);

        timeProvider.Advance(TimeSpan.FromMinutes(2));
        viewModel.ApplyUnexpectedException(new InvalidOperationException("ignored after completion"));

        Assert.Equal("00:03:00", viewModel.RuntimeDurationText);
    }

    [Fact]
    public void ApplyProgressSnapshot_ReplacesStageActionStatusWithoutAccumulatingHistory()
    {
        var timeProvider = new ManualTimeProvider(DateTimeOffset.UtcNow);
        using var viewModel = CreateViewModel(timeProvider);
        Start(viewModel);

        for (var index = 0; index < 200; index++)
        {
            var snapshot = CreateProgressSnapshot(timeProvider.GetUtcNow(), completedStageCount: 0);
            snapshot.Phase = index == 199
                ? AutoTaskPhase.SettlingResult
                : AutoTaskPhase.NavigatingToStage;
            snapshot.CurrentActivity = index == 199
                ? AutoTaskActivityKind.HandlingResult
                : AutoTaskActivityKind.Navigating;
            viewModel.ApplyProgressSnapshot(snapshot);
        }

        Assert.Equal(
            LocalizationService.Instance.T("Tasks.Runtime.Phase.SettlingResult"),
            viewModel.CurrentPhaseText);
        Assert.Equal(
            LocalizationService.Instance.T("Tasks.Runtime.Activity.HandlingResult"),
            viewModel.CurrentActivityText);
        Assert.Equal(
            LocalizationService.Instance.T("Tasks.Runtime.ActivityStatus.Running"),
            viewModel.ActivityStatusText);
    }

    [Fact]
    public void ApplyNavigationObservation_DisplaysOnlyRelevantInLevelInformation()
    {
        using var viewModel = CreateViewModel(new ManualTimeProvider(DateTimeOffset.UtcNow));
        var capturedAt = DateTimeOffset.UtcNow;
        var snapshot = new GameUiSnapshot
        {
            CapturedAt = capturedAt,
            State = GameUiStateId.InLevel,
            Summary = "Internal recognition summary",
            StageState = new GameStageStateSnapshot
            {
                IsInLevel = true,
                Gold = 1234,
                Round = 45,
                LeftUpgradePanel = new GameStageUpgradePanelState
                {
                    IsVisible = false,
                    TopPathLevel = 9
                },
                RightUpgradePanel = new GameStageUpgradePanelState
                {
                    IsVisible = true,
                    TopPathLevel = 2,
                    MiddlePathLevel = 1,
                    BottomPathLevel = 0
                }
            }
        };

        viewModel.ApplyNavigationObservation(new NavigationObservation(1, capturedAt, snapshot));

        Assert.Equal(new[] { LocalizationService.Instance.T("CaptureTest.GameUiState.InLevel"), "—", "1234", "45",
            LocalizationService.Instance.T("Tasks.Runtime.Right"), "2 / 1 / 0" }, viewModel.HudFields.Select(field => field.Value));
    }

    [Fact]
    public void ApplyNavigationObservation_MapSearchDisplaysOnlyConfirmedMap()
    {
        using var viewModel = CreateViewModel(new ManualTimeProvider(DateTimeOffset.UtcNow));
        var capturedAt = DateTimeOffset.UtcNow;
        var snapshot = new GameUiSnapshot
        {
            CapturedAt = capturedAt,
            State = GameUiStateId.MapSearch,
            Summary = "debug candidate score 99%",
            Vision = new Btd6.AutoVision.VisionSnapshot("recognized", "maps", null,
                [new Btd6.AutoVision.VisionControl("map", "Monkey Meadow", default, "available", true, default)])
        };

        viewModel.ApplyNavigationObservation(new NavigationObservation(1, capturedAt, snapshot));

        Assert.Contains(viewModel.NavigationNodes, node => node.Label == GameElementCatalog.GetMapDisplayName(GameMapType.MonkeyMeadow));
    }

    [Fact]
    public void ApplyProgressSnapshot_DoesNotReplaceNavigationInformation()
    {
        using var viewModel = CreateViewModel(new ManualTimeProvider(DateTimeOffset.UtcNow));
        var capturedAt = DateTimeOffset.UtcNow;
        var navigationSnapshot = new GameUiSnapshot
        {
            CapturedAt = capturedAt,
            State = GameUiStateId.InLevel,
            StageState = new GameStageStateSnapshot
            {
                IsInLevel = true,
                Gold = 4321,
                Round = 67
            }
        };
        viewModel.ApplyNavigationObservation(
            new NavigationObservation(1, capturedAt, navigationSnapshot));
        var expectedFields = viewModel.HudFields;

        var scriptProgress = CreateProgressSnapshot(DateTimeOffset.UtcNow, completedStageCount: 0);
        scriptProgress.LastUiSnapshot = new GameUiSnapshot
        {
            State = GameUiStateId.InLevel,
            StageState = new GameStageStateSnapshot
            {
                IsInLevel = true,
                Gold = 100,
                Round = 1
            }
        };

        viewModel.ApplyProgressSnapshot(scriptProgress);

        Assert.Same(expectedFields, viewModel.HudFields);
        Assert.Contains(expectedFields, field => field.Value == "4321");
        Assert.Contains(expectedFields, field => field.Value == "67");
    }

    [Fact]
    public void NavigationTree_KeepsTheSelectedMapVisibleAndDoesNotApplyOldTargetToAPopup()
    {
        var now = DateTimeOffset.UtcNow;
        using var viewModel = CreateViewModel(new ManualTimeProvider(now));
        var cards = Enumerable.Range(1, 6).Select(i => new VisionControl("map", $"Map {i}",
            new System.Drawing.Rectangle(i * 48, 10, 40, 40), "available", true, default)).ToArray();
        var maps = new VisionSnapshot("recognized", "maps", null, cards);
        var source = GameUiStateService.Observe(maps, 1, now);
        var progress = CreateProgressSnapshot(now, 0);
        progress.LastUiSnapshot = source;
        progress.NavigationTarget = cards[^1];

        viewModel.ApplyProgressSnapshot(progress);

        Assert.Equal(4, viewModel.NavigationNodes.Count);
        Assert.Contains("Map 6", Assert.Single(viewModel.NavigationNodes, node => node.IsTarget).Label);

        var popup = GameUiStateService.Observe(maps with { PopupId = "map_locked_notice" }, 2, now.AddSeconds(1));
        viewModel.ApplyNavigationObservation(new NavigationObservation(2, popup.CapturedAt, popup));
        viewModel.ApplyProgressSnapshot(progress);

        Assert.Contains(LocalizationService.Instance.T("Tasks.Runtime.Page.map_locked_notice"), viewModel.NavigationRootText);
        Assert.DoesNotContain(viewModel.NavigationNodes, node => node.IsTarget);
    }

    [Fact]
    public void BattleHud_ReadsRoundLimitLivesAndClearsHiddenOrUnobservedDetails()
    {
        var now = DateTimeOffset.UtcNow;
        using var viewModel = CreateViewModel(new ManualTimeProvider(now));
        VisionControl Counter(string id, object? value) => new(id, null, default, "available", false,
            JsonSerializer.SerializeToElement(value));
        var battle = new VisionSnapshot("recognized", "battle", null,
            [Counter("pause", null), Counter("lives", 0), Counter("round", new { current = 38, total = 80 })]);
        var snapshot = GameUiStateService.Observe(battle, 1, now);
        viewModel.ApplyNavigationObservation(new NavigationObservation(1, now, snapshot));
        Assert.Equal(new[] { LocalizationService.Instance.T("Tasks.Runtime.Page.battle"), "0", "—", "38 / 80",
            LocalizationService.Instance.T("Tasks.Runtime.Closed"), "—" }, viewModel.HudFields.Select(field => field.Value));

        var switching = GameUiStateService.Observe(battle with { Status = "transitioning" }, 2, now.AddSeconds(1));
        viewModel.ApplyNavigationObservation(new NavigationObservation(2, switching.CapturedAt, switching));
        Assert.Empty(viewModel.NavigationNodes);
        Assert.All(viewModel.HudFields.Skip(1), field => Assert.Equal("—", field.Value));
    }

    [Fact]
    public void ApplyProgressSnapshot_DisplaysNavigationRetryUntilRecovery()
    {
        using var viewModel = CreateViewModel(new ManualTimeProvider(DateTimeOffset.UtcNow));
        var failedSnapshot = CreateProgressSnapshot(DateTimeOffset.UtcNow, completedStageCount: 0);
        failedSnapshot.CurrentActivity = AutoTaskActivityKind.Navigating;
        failedSnapshot.ConsecutiveNavigationFailures = 1;
        failedSnapshot.Message = "Map button was not found.";
        viewModel.ApplyProgressSnapshot(failedSnapshot);

        var captureSnapshot = CreateProgressSnapshot(DateTimeOffset.UtcNow, completedStageCount: 0);
        captureSnapshot.CurrentActivity = AutoTaskActivityKind.CapturingUi;
        captureSnapshot.ConsecutiveNavigationFailures = 1;
        captureSnapshot.Message = "Capturing current UI.";
        viewModel.ApplyProgressSnapshot(captureSnapshot);

        Assert.Equal(
            string.Format(
                LocalizationService.Instance.T("Tasks.Runtime.ActivityStatus.NavigationRetry"),
                1),
            viewModel.ActivityStatusText);

        captureSnapshot.ConsecutiveNavigationFailures = 0;
        viewModel.ApplyProgressSnapshot(captureSnapshot);

        Assert.Equal(
            LocalizationService.Instance.T("Tasks.Runtime.ActivityStatus.Running"),
            viewModel.ActivityStatusText);
    }

    [Theory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    public void RuntimeEnumDisplayResources_CoverEverySupportedValue(string languageCode)
    {
        var localization = LocalizationService.Instance;
        var previousLanguage = localization.LanguageCode;

        try
        {
            localization.SetLanguage(languageCode);

            foreach (var key in new[] { "Wins", "Stats", "free", "paid", "passActive" })
                AssertLocalized(localization, $"Tasks.Runtime.Race.{key}");

            foreach (var key in new[] { "InsufficientFunds", "EventUnavailable", "ScriptFailures", "UnknownDialog" })
            {
                AssertLocalized(localization, $"Error.AutoTask.Race.{key}.Message");
                AssertLocalized(localization, $"Error.AutoTask.Race.{key}.Guidance");
            }

            foreach (var phase in Enum.GetValues<AutoTaskPhase>())
            {
                AssertLocalized(localization, $"Tasks.Runtime.Phase.{phase}");
            }

            foreach (var activity in Enum.GetValues<AutoTaskActivityKind>())
            {
                AssertLocalized(localization, $"Tasks.Runtime.Activity.{activity}");
            }

            foreach (var uiState in Enum.GetValues<GameUiStateId>())
            {
                AssertLocalized(localization, $"CaptureTest.GameUiState.{uiState}");
            }
        }
        finally
        {
            localization.SetLanguage(previousLanguage);
        }
    }

    private static void AssertLocalized(LocalizationService localization, string key)
    {
        Assert.NotEqual(key, localization.T(key));
    }

    private static TaskRuntimeWindowViewModel CreateViewModel(
        TimeProvider timeProvider,
        Func<TaskRuntimeWindowViewModel, Task>? startExecutionAsync = null,
        Func<TaskRuntimeWindowViewModel, CancellationToken, Task<bool>>? preflightAsync = null)
    {
        return new TaskRuntimeWindowViewModel(
            LocalizationService.Instance,
            "Test Task",
            "Test task summary",
            operationIntervalMs: 200,
            preflightAsync: preflightAsync,
            startExecutionAsync: startExecutionAsync ?? (_ => Task.CompletedTask),
            requestStop: () => { },
            timeProvider: timeProvider);
    }

    private static void Start(TaskRuntimeWindowViewModel viewModel)
    {
        viewModel.StartCommand.Execute(null);
        Assert.True(viewModel.IsRunning);
    }

    private static AutoTaskProgressSnapshot CreateProgressSnapshot(DateTimeOffset startedAt, int completedStageCount)
    {
        return new AutoTaskProgressSnapshot
        {
            RunState = AutoTaskRunState.Running,
            StartedAt = startedAt,
            LoopIteration = 10000,
            CompletedStageCount = completedStageCount,
            Message = "Running"
        };
    }

    private static AutoTaskExecutionResult CreateResult(AutoTaskProgressSnapshot finalProgress)
    {
        return new AutoTaskExecutionResult
        {
            Status = AutoTaskExecutionStatus.Completed,
            FinalProgress = finalProgress
        };
    }

    private sealed class ManualTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = utcNow;

        public override DateTimeOffset GetUtcNow()
        {
            return _utcNow;
        }

        public void Advance(TimeSpan elapsed)
        {
            _utcNow += elapsed;
        }
    }
}
