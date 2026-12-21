# BetterBTD Tests

xUnit behavior, compatibility, protocol, and test-double coverage.

[Back to BetterBTD Source Index](../source-index.md)

## Related Indexes

- [BetterBTD Core and Helpers](./betterbtd-core.md)
- [BetterBTD Models](./betterbtd-models.md)
- [BetterBTD Services](./betterbtd-services.md)

## Directory Summary

| Directory | Files |
| --- | ---: |
| `BetterBTD.Tests` | 4 |
| `BetterBTD.Tests/AutoTasks` | 21 |
| `BetterBTD.Tests/Core/Simulator` | 1 |
| `BetterBTD.Tests/GameControl` | 2 |
| `BetterBTD.Tests/RobotControl` | 7 |
| `BetterBTD.Tests/ScriptExecution` | 11 |
| `BetterBTD.Tests/ScriptExecution/Handlers` | 9 |
| `BetterBTD.Tests/Services` | 27 |
| `BetterBTD.Tests/Settings` | 1 |
| `BetterBTD.Tests/TestApi` | 4 |
| `BetterBTD.Tests/TestDoubles` | 4 |
| `BetterBTD.Tests/ViewModels` | 8 |
| `BetterBTD.Tests/Vision` | 2 |

## File Inventory

Paths are relative to the repository root. Open the linked file and verify current behavior before editing.

### `BetterBTD.Tests`

| File | Description |
| --- | --- |
| [BetterBTD.Tests.csproj](../../../../../BetterBTD.Tests/BetterBTD.Tests.csproj) | xUnit behavior, regression, protocol, or test-double code |
| [GlobalUsings.cs](../../../../../BetterBTD.Tests/GlobalUsings.cs) | xUnit behavior, regression, protocol, or test-double code |
| [GlobalUsings.Services.cs](../../../../../BetterBTD.Tests/GlobalUsings.Services.cs) | xUnit behavior, regression, protocol, or test-double code |
| [XunitAssembly.cs](../../../../../BetterBTD.Tests/XunitAssembly.cs) | xUnit behavior, regression, protocol, or test-double code |

### `BetterBTD.Tests/AutoTasks`

| File | Description |
| --- | --- |
| [AutoTaskDependencyPreflightServiceTests.cs](../../../../../BetterBTD.Tests/AutoTasks/AutoTaskDependencyPreflightServiceTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: AutoTaskDependencyPreflightServiceTests |
| [AutoTaskFailureArtifactServiceTests.cs](../../../../../BetterBTD.Tests/AutoTasks/AutoTaskFailureArtifactServiceTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: AutoTaskFailureArtifactServiceTests, RecordingErrorLogUploadService, FixedTimeProvider |
| [AutoTaskNavigationControllerTests.cs](../../../../../BetterBTD.Tests/AutoTasks/AutoTaskNavigationControllerTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: AutoTaskNavigationControllerTests, TestObservationService, ControllableEngine |
| [AutoTaskPreScriptSettingsCheckTests.cs](../../../../../BetterBTD.Tests/AutoTasks/AutoTaskPreScriptSettingsCheckTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: AutoTaskPreScriptSettingsCheckTests, FakePauseSettingsRuntime, RecordingPreScriptChecker, TwoScriptCustomStrategy, SingleStrategyRegistry |
| [AutoTaskSkeletonTests.cs](../../../../../BetterBTD.Tests/AutoTasks/AutoTaskSkeletonTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: AutoTaskSkeletonTests, QueueGameUiStateService, RecordingGameUiActionExecutor, RecordingAutoTaskScriptResolver, RecordingAutoTaskScriptExecutor |
| [AutoTaskStuckRecoveryTests.cs](../../../../../BetterBTD.Tests/AutoTasks/AutoTaskStuckRecoveryTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: AutoTaskStuckRecoveryTests, WaitingActionExecutor, RecordingFailureArtifactWriter, QueueUiStateService, RecoveryTestStrategy |
| [BlackBorderTaskCatalogTests.cs](../../../../../BetterBTD.Tests/AutoTasks/BlackBorderTaskCatalogTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: BlackBorderTaskCatalogTests |
| [HeroSelectionFlowTests.cs](../../../../../BetterBTD.Tests/AutoTasks/HeroSelectionFlowTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: HeroSelectionFlowTests |
| [LoopStageAutoTaskStrategyTests.cs](../../../../../BetterBTD.Tests/AutoTasks/LoopStageAutoTaskStrategyTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: LoopStageAutoTaskStrategyTests |
| [ManagedAutoTaskScriptResolverTests.cs](../../../../../BetterBTD.Tests/AutoTasks/ManagedAutoTaskScriptResolverTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: ManagedAutoTaskScriptResolverTests |
| [MapSearchFlowTests.cs](../../../../../BetterBTD.Tests/AutoTasks/MapSearchFlowTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: MapSearchFlowTests |
| [MonkeyXpAutoTaskStrategyTests.cs](../../../../../BetterBTD.Tests/AutoTasks/MonkeyXpAutoTaskStrategyTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: MonkeyXpAutoTaskStrategyTests |
| [MonkeyXpCatalogTests.cs](../../../../../BetterBTD.Tests/AutoTasks/MonkeyXpCatalogTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: MonkeyXpCatalogTests |
| [MonkeyXpWarehouseTests.cs](../../../../../BetterBTD.Tests/AutoTasks/MonkeyXpWarehouseTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: MonkeyXpWarehouseTests |
| [NavigationCoordinationContractTests.cs](../../../../../BetterBTD.Tests/AutoTasks/NavigationCoordinationContractTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: NavigationCoordinationContractTests |
| [NavigationObservationServiceTests.cs](../../../../../BetterBTD.Tests/AutoTasks/NavigationObservationServiceTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: NavigationObservationServiceTests, IncrementingGameUiStateService, ThrowOnceGameUiStateService, StaticGameUiStateService |
| [RaceAutoTaskRunnerTests.cs](../../../../../BetterBTD.Tests/AutoTasks/RaceAutoTaskRunnerTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: AutoTaskSkeletonTests, RaceReplay |
| [RaceAutoTaskStrategyTests.cs](../../../../../BetterBTD.Tests/AutoTasks/RaceAutoTaskStrategyTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: RaceAutoTaskStrategyTests |
| [RaceNavigationTests.cs](../../../../../BetterBTD.Tests/AutoTasks/RaceNavigationTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: RaceNavigationTests |
| [StageBattleOwnershipFlowTests.cs](../../../../../BetterBTD.Tests/AutoTasks/StageBattleOwnershipFlowTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: StageBattleOwnershipFlowTests, TrackingGameUiActionExecutor, ScriptedNavigationObservationService, RecordingScriptExecutor, ScriptExecutionEngineAdapter |
| [VisionLoopReplayTests.cs](../../../../../BetterBTD.Tests/AutoTasks/VisionLoopReplayTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: VisionLoopReplayTests |

### `BetterBTD.Tests/Core/Simulator`

| File | Description |
| --- | --- |
| [KeyboardInputUtilitiesTests.cs](../../../../../BetterBTD.Tests/Core/Simulator/KeyboardInputUtilitiesTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: KeyboardInputUtilitiesTests, RecordingKeyboardSimulator, RecordingMouseSimulator, KeyboardCall |

### `BetterBTD.Tests/GameControl`

| File | Description |
| --- | --- |
| [GameControlLeaseCoordinatorTests.cs](../../../../../BetterBTD.Tests/GameControl/GameControlLeaseCoordinatorTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: GameControlLeaseCoordinatorTests |
| [GameInputArbiterTests.cs](../../../../../BetterBTD.Tests/GameControl/GameInputArbiterTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: GameInputArbiterTests |

### `BetterBTD.Tests/RobotControl`

| File | Description |
| --- | --- |
| [DoubleCashQueueTests.cs](../../../../../BetterBTD.Tests/RobotControl/DoubleCashQueueTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: DoubleCashQueueTests |
| [RobotAutoTaskActionTests.cs](../../../../../BetterBTD.Tests/RobotControl/RobotAutoTaskActionTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: RobotAutoTaskActionTests |
| [RobotClickControlTests.cs](../../../../../BetterBTD.Tests/RobotControl/RobotClickControlTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: RobotClickControlTests, Frames |
| [RobotInputTextTests.cs](../../../../../BetterBTD.Tests/RobotControl/RobotInputTextTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: RobotInputTextTests, Frames |
| [RobotScriptActionTests.cs](../../../../../BetterBTD.Tests/RobotControl/RobotScriptActionTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: RobotScriptActionTests, TemporaryLibrary |
| [RobotTaskCoordinatorTests.cs](../../../../../BetterBTD.Tests/RobotControl/RobotTaskCoordinatorTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: RobotTaskCoordinatorTests, StaticGameUiStateService, TestRobotAction, BlockingRobotAction, MatchingUiAutomationRule |
| [RobotTaskRuntimeTests.cs](../../../../../BetterBTD.Tests/RobotControl/RobotTaskRuntimeTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: RobotTaskRuntimeTests, PreparedTaskProbe, StaticGameUiStateService, DelayedCancellationRobotAction |

### `BetterBTD.Tests/ScriptExecution`

| File | Description |
| --- | --- |
| [AutoVisionScriptObservationTests.cs](../../../../../BetterBTD.Tests/ScriptExecution/AutoVisionScriptObservationTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: AutoVisionScriptObservationTests |
| [DeploymentTests.cs](../../../../../BetterBTD.Tests/ScriptExecution/DeploymentTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: DeploymentTests |
| [ScriptExecutionIntervalStrategyTests.cs](../../../../../BetterBTD.Tests/ScriptExecution/ScriptExecutionIntervalStrategyTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: ScriptExecutionIntervalStrategyTests |
| [ScriptExperienceTests.cs](../../../../../BetterBTD.Tests/ScriptExecution/ScriptExperienceTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: ScriptExperienceTests |
| [ScriptFailureLocalizationTests.cs](../../../../../BetterBTD.Tests/ScriptExecution/ScriptFailureLocalizationTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: ScriptFailureLocalizationTests |
| [ScriptHumanizationTests.cs](../../../../../BetterBTD.Tests/ScriptExecution/ScriptHumanizationTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: ScriptHumanizationTests |
| [ScriptKeyBindingPreflightValidatorTests.cs](../../../../../BetterBTD.Tests/ScriptExecution/ScriptKeyBindingPreflightValidatorTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: ScriptKeyBindingPreflightValidatorTests |
| [ScriptObservationServiceTests.cs](../../../../../BetterBTD.Tests/ScriptExecution/ScriptObservationServiceTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: ScriptObservationServiceTests, FlakyStageStateService |
| [ScriptTaskFlowExecutorGameControlTests.cs](../../../../../BetterBTD.Tests/ScriptExecution/ScriptTaskFlowExecutorGameControlTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: ScriptTaskFlowExecutorGameControlTests, RecordingUploadService, FailingCaptureService |
| [ScriptTaskFlowWorkerTests.cs](../../../../../BetterBTD.Tests/ScriptExecution/ScriptTaskFlowWorkerTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: ScriptTaskFlowWorkerTests, ControllableExecutionEngine |
| [ScriptWorkerContractTests.cs](../../../../../BetterBTD.Tests/ScriptExecution/ScriptWorkerContractTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: ScriptWorkerContractTests |

### `BetterBTD.Tests/ScriptExecution/Handlers`

| File | Description |
| --- | --- |
| [FreeplayBoundaryInstructionHandlerTests.cs](../../../../../BetterBTD.Tests/ScriptExecution/Handlers/FreeplayBoundaryInstructionHandlerTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: FreeplayBoundaryInstructionHandlerTests |
| [MonkeyPanelInteractionHandlerTests.cs](../../../../../BetterBTD.Tests/ScriptExecution/Handlers/MonkeyPanelInteractionHandlerTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: MonkeyPanelInteractionHandlerTests |
| [NextRoundInstructionHandlerTests.cs](../../../../../BetterBTD.Tests/ScriptExecution/Handlers/NextRoundInstructionHandlerTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: NextRoundInstructionHandlerTests |
| [PlaceMonkeyInstructionHandlerTests.cs](../../../../../BetterBTD.Tests/ScriptExecution/Handlers/PlaceMonkeyInstructionHandlerTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: PlaceMonkeyInstructionHandlerTests |
| [RemoveObstacleInstructionHandlerTests.cs](../../../../../BetterBTD.Tests/ScriptExecution/Handlers/RemoveObstacleInstructionHandlerTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: RemoveObstacleInstructionHandlerTests |
| [ScriptInstructionHandlerSupportTests.cs](../../../../../BetterBTD.Tests/ScriptExecution/Handlers/ScriptInstructionHandlerSupportTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: ScriptInstructionHandlerSupportTests, ClickAwareGameStageStateService |
| [ToggleAutoStartInstructionHandlerTests.cs](../../../../../BetterBTD.Tests/ScriptExecution/Handlers/ToggleAutoStartInstructionHandlerTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: ToggleAutoStartInstructionHandlerTests, StatefulPauseGameStageStateService |
| [UpgradeMonkeyInstructionHandlerTests.cs](../../../../../BetterBTD.Tests/ScriptExecution/Handlers/UpgradeMonkeyInstructionHandlerTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: UpgradeMonkeyInstructionHandlerTests |
| [WaitInstructionHandlerTests.cs](../../../../../BetterBTD.Tests/ScriptExecution/Handlers/WaitInstructionHandlerTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: WaitInstructionHandlerTests, RecordingCoordinateColorGameStageStateService |

### `BetterBTD.Tests/Services`

| File | Description |
| --- | --- |
| [ApplicationUpdateServiceTests.cs](../../../../../BetterBTD.Tests/Services/ApplicationUpdateServiceTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: ApplicationUpdateServiceTests |
| [Btd6SaveViewerServiceTests.cs](../../../../../BetterBTD.Tests/Services/Btd6SaveViewerServiceTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: Btd6SaveViewerServiceTests |
| [ChildSessionEnhancementsTests.cs](../../../../../BetterBTD.Tests/Services/ChildSessionEnhancementsTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: ChildSessionEnhancementsTests |
| [ChildSessionRuntimeStateTests.cs](../../../../../BetterBTD.Tests/Services/ChildSessionRuntimeStateTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: ChildSessionRuntimeStateTests |
| [GameCaptureDiagnosticsServiceTests.cs](../../../../../BetterBTD.Tests/Services/GameCaptureDiagnosticsServiceTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: GameCaptureDiagnosticsServiceTests |
| [GameElementCascadingItemsTests.cs](../../../../../BetterBTD.Tests/Services/GameElementCascadingItemsTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: GameElementCascadingItemsTests |
| [GameLaunchServiceTests.cs](../../../../../BetterBTD.Tests/Services/GameLaunchServiceTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: GameLaunchServiceTests |
| [HardwareInputSimulationServiceTests.cs](../../../../../BetterBTD.Tests/Services/HardwareInputSimulationServiceTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: HardwareInputSimulationServiceTests |
| [LegacyScriptConversionServiceTests.cs](../../../../../BetterBTD.Tests/Services/LegacyScriptConversionServiceTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: LegacyScriptConversionServiceTests |
| [ManagedScriptLibraryServiceTests.cs](../../../../../BetterBTD.Tests/Services/ManagedScriptLibraryServiceTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: ManagedScriptLibraryServiceTests |
| [MarkdownFlowDocumentBuilderTests.cs](../../../../../BetterBTD.Tests/Services/MarkdownFlowDocumentBuilderTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: MarkdownFlowDocumentBuilderTests |
| [MitchellScriptConversionServiceTests.cs](../../../../../BetterBTD.Tests/Services/MitchellScriptConversionServiceTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: MitchellScriptConversionServiceTests |
| [ParagonStatsToolServiceTests.cs](../../../../../BetterBTD.Tests/Services/ParagonStatsToolServiceTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: ParagonStatsToolServiceTests |
| [ParagonToolServiceTests.cs](../../../../../BetterBTD.Tests/Services/ParagonToolServiceTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: ParagonToolServiceTests |
| [RoundCatalogServiceTests.cs](../../../../../BetterBTD.Tests/Services/RoundCatalogServiceTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: RoundCatalogServiceTests |
| [RuntimeLogManagementServiceTests.cs](../../../../../BetterBTD.Tests/Services/RuntimeLogManagementServiceTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: RuntimeLogManagementServiceTests |
| [ScriptDocumentServiceCompatibilityTests.cs](../../../../../BetterBTD.Tests/Services/ScriptDocumentServiceCompatibilityTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: ScriptDocumentServiceCompatibilityTests |
| [ScriptEditorInstructionServiceTests.cs](../../../../../BetterBTD.Tests/Services/ScriptEditorInstructionServiceTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: ScriptEditorInstructionServiceTests |
| [ScriptEditorSequenceServiceTests.cs](../../../../../BetterBTD.Tests/Services/ScriptEditorSequenceServiceTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: ScriptEditorSequenceServiceTests |
| [ScriptExperiencePackageTests.cs](../../../../../BetterBTD.Tests/Services/ScriptExperiencePackageTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: ScriptExperiencePackageTests |
| [ScriptInputSimulationServiceTests.cs](../../../../../BetterBTD.Tests/Services/ScriptInputSimulationServiceTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: ScriptInputSimulationServiceTests |
| [ScriptInstructionOptimizationServiceTests.cs](../../../../../BetterBTD.Tests/Services/ScriptInstructionOptimizationServiceTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: ScriptInstructionOptimizationServiceTests |
| [ScriptTagCatalogTests.cs](../../../../../BetterBTD.Tests/Services/ScriptTagCatalogTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: ScriptTagCatalogTests |
| [TencentClsErrorLogUploadServiceTests.cs](../../../../../BetterBTD.Tests/Services/TencentClsErrorLogUploadServiceTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: TencentClsErrorLogUploadServiceTests, CapturedHttpRequest, RecordingHttpMessageHandler, AdvanceableTimeProvider, DelegateUploadService |
| [ThemeServiceTests.cs](../../../../../BetterBTD.Tests/Services/ThemeServiceTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: ThemeServiceTests, ThemeTestPage |
| [UserDataPathHelperTests.cs](../../../../../BetterBTD.Tests/Services/UserDataPathHelperTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: UserDataPathHelperTests |
| [UserFacingErrorServiceTests.cs](../../../../../BetterBTD.Tests/Services/UserFacingErrorServiceTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: UserFacingErrorServiceTests |

### `BetterBTD.Tests/Settings`

| File | Description |
| --- | --- |
| [RuntimeLoggingConfigurationTests.cs](../../../../../BetterBTD.Tests/Settings/RuntimeLoggingConfigurationTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: RuntimeLoggingConfigurationTests |

### `BetterBTD.Tests/TestApi`

| File | Description |
| --- | --- |
| [TestApiCoordinatorTests.cs](../../../../../BetterBTD.Tests/TestApi/TestApiCoordinatorTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: TestApiCoordinatorTests, FakeTestApiRuntimeEnvironment |
| [TestApiHttpServerTests.cs](../../../../../BetterBTD.Tests/TestApi/TestApiHttpServerTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: TestApiHttpServerTests, HealthOnlyRuntimeEnvironment, ExecuteOnlyController |
| [TestApiLaunchOptionsTests.cs](../../../../../BetterBTD.Tests/TestApi/TestApiLaunchOptionsTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: TestApiLaunchOptionsTests, TestApiTokenAuthenticatorTests |
| [TestApiRouteResolverTests.cs](../../../../../BetterBTD.Tests/TestApi/TestApiRouteResolverTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: TestApiRouteResolverTests |

### `BetterBTD.Tests/TestDoubles`

| File | Description |
| --- | --- |
| [FakeScriptRuntime.cs](../../../../../BetterBTD.Tests/TestDoubles/FakeScriptRuntime.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: NullScriptCaptureService, RecordingScriptInputService, RecordedClick, QueueGameStageStateService |
| [InputSimulationTestDoubles.cs](../../../../../BetterBTD.Tests/TestDoubles/InputSimulationTestDoubles.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: RecordingInputSimulationCommandDispatcher, FakeScriptInputSimulationEnvironment |
| [KeyBindingOverrideScope.cs](../../../../../BetterBTD.Tests/TestDoubles/KeyBindingOverrideScope.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: KeyBindingOverrideScope |
| [TestScriptExecutionContextFactory.cs](../../../../../BetterBTD.Tests/TestDoubles/TestScriptExecutionContextFactory.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: TestScriptExecutionContextFactory |

### `BetterBTD.Tests/ViewModels`

| File | Description |
| --- | --- |
| [BlackBorderScriptBindingWindowViewModelTests.cs](../../../../../BetterBTD.Tests/ViewModels/BlackBorderScriptBindingWindowViewModelTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: BlackBorderScriptBindingWindowViewModelTests |
| [CollectionScriptBindingWindowViewModelTests.cs](../../../../../BetterBTD.Tests/ViewModels/CollectionScriptBindingWindowViewModelTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: CollectionScriptBindingWindowViewModelTests |
| [GoldBalloonScriptBindingWindowViewModelTests.cs](../../../../../BetterBTD.Tests/ViewModels/GoldBalloonScriptBindingWindowViewModelTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: GoldBalloonScriptBindingWindowViewModelTests |
| [KeyBindingsSettingsPageViewModelTests.cs](../../../../../BetterBTD.Tests/ViewModels/KeyBindingsSettingsPageViewModelTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: KeyBindingsSettingsPageViewModelTests |
| [MyScriptsPageViewModelTests.cs](../../../../../BetterBTD.Tests/ViewModels/MyScriptsPageViewModelTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: MyScriptsPageViewModelTests |
| [ScriptEditorPageViewModelTests.cs](../../../../../BetterBTD.Tests/ViewModels/ScriptEditorPageViewModelTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: ScriptEditorPageViewModelTests |
| [SettingsPageViewModelRuntimeLogsTests.cs](../../../../../BetterBTD.Tests/ViewModels/SettingsPageViewModelRuntimeLogsTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: SettingsPageViewModelRuntimeLogsTests |
| [TaskRuntimeWindowViewModelTests.cs](../../../../../BetterBTD.Tests/ViewModels/TaskRuntimeWindowViewModelTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: TaskRuntimeWindowViewModelTests, ManualTimeProvider |

### `BetterBTD.Tests/Vision`

| File | Description |
| --- | --- |
| [AutoVisionFrameTests.cs](../../../../../BetterBTD.Tests/Vision/AutoVisionFrameTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: AutoVisionFrameTests |
| [GameElementIdentityTests.cs](../../../../../BetterBTD.Tests/Vision/GameElementIdentityTests.cs) | xUnit behavior, regression, protocol, or test-double code; primary symbols: GameElementIdentityTests |
