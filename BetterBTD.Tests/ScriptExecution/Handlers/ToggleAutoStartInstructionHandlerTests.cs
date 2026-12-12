using BetterBTD.Core.Config;
using BetterBTD.Core.ScriptExecution;
using BetterBTD.Core.ScriptExecution.Handlers;
using BetterBTD.Core.ScriptExecution.Runtime;
using BetterBTD.Models.ScriptEditor;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Tests.TestDoubles;
using WpfPoint = System.Windows.Point;

namespace BetterBTD.Tests.ScriptExecution.Handlers;

public sealed class ToggleAutoStartInstructionHandlerTests
{
    [Fact]
    public async Task HandleAsync_OpensPauseClicksSwitchWhenStateDiffersAndClosesPause()
    {
        var input = new RecordingScriptInputService();
        var gameStageState = new StatefulPauseGameStageStateService(initialAutoStartEnabled: false, input);
        var context = CreateContext(AutoStartStateType.Enabled, input, gameStageState);

        var handler = new ToggleAutoStartInstructionHandler();
        await handler.HandleAsync(context, CancellationToken.None);

        Assert.Equal([KeyId.Escape, KeyId.Escape], input.PressedKeys);
        var click = Assert.Single(input.Clicks);
        Assert.Equal(new WpfPoint(1320, 296), click.Coordinate);
        Assert.True(gameStageState.AutoStartEnabled);
        Assert.False(gameStageState.IsPauseOpen);
    }

    [Fact]
    public async Task HandleAsync_SkipsSwitchClickWhenAlreadyInTargetState()
    {
        var input = new RecordingScriptInputService();
        var gameStageState = new StatefulPauseGameStageStateService(initialAutoStartEnabled: true, input);
        var context = CreateContext(AutoStartStateType.Enabled, input, gameStageState);

        var handler = new ToggleAutoStartInstructionHandler();
        await handler.HandleAsync(context, CancellationToken.None);

        Assert.Equal([KeyId.Escape, KeyId.Escape], input.PressedKeys);
        Assert.Empty(input.Clicks);
        Assert.True(gameStageState.AutoStartEnabled);
        Assert.False(gameStageState.IsPauseOpen);
    }

    [Fact]
    public async Task HandleAsync_ThrowsOnUnsupportedAutoStartState()
    {
        var input = new RecordingScriptInputService();
        var gameStageState = new StatefulPauseGameStageStateService(initialAutoStartEnabled: true, input);
        var context = CreateContextRaw("InvalidState", input, gameStageState);

        var handler = new ToggleAutoStartInstructionHandler();
        var exception = await Assert.ThrowsAsync<ScriptExecutionException>(
            () => handler.HandleAsync(context, CancellationToken.None));

        Assert.Equal("Editor.Runtime.Error.UnsupportedAutoStartState", exception.MessageKey);
        Assert.Empty(input.PressedKeys);
        Assert.Empty(input.Clicks);
    }

    private static ScriptInstructionExecutionContext CreateContext(
        AutoStartStateType targetState,
        RecordingScriptInputService input,
        IGameStageStateService gameStageState)
    {
        return CreateContextRaw(targetState.ToString(), input, gameStageState);
    }

    private static ScriptInstructionExecutionContext CreateContextRaw(
        string rawState,
        RecordingScriptInputService input,
        IGameStageStateService gameStageState)
    {
        var instruction = new ScriptInstructionDocument
        {
            CommandType = ScriptCommandType.ToggleAutoStart.ToString(),
            AutoStartState = rawState
        };

        return new ScriptInstructionExecutionContext
        {
            TaskFlow = new ScriptTaskFlow
            {
                SourceFilePath = "toggle-auto-start.json",
                Document = new ScriptDocument { Instructions = [instruction] },
                Steps =
                [
                    new ScriptTaskFlowStep
                    {
                        Index = 0,
                        CommandType = ScriptCommandType.ToggleAutoStart,
                        Instruction = instruction
                    }
                ],
                MonkeyObjectsByBindingId = new Dictionary<string, ScriptMonkeyObjectDocument>()
            },
            Step = new ScriptTaskFlowStep
            {
                Index = 0,
                CommandType = ScriptCommandType.ToggleAutoStart,
                Instruction = instruction
            },
            State = new ScriptExecutionState(),
            Options = new ScriptExecutionOptions
            {
                RequireCaptureService = false,
                RequireTargetWindow = false
            },
            RuntimeServices = new ScriptExecutionRuntimeServices
            {
                Capture = new NullScriptCaptureService(),
                Input = input,
                GameStageState = gameStageState
            },
            ExecutionSession = new ScriptExecutionSession("toggle-auto-start.json", enableFileLogging: false)
        };
    }

    private sealed class StatefulPauseGameStageStateService : IGameStageStateService
    {
        private readonly RecordingScriptInputService _input;
        private int _processedKeyCount;
        private int _processedClickCount;

        public StatefulPauseGameStageStateService(bool initialAutoStartEnabled, RecordingScriptInputService input)
        {
            AutoStartEnabled = initialAutoStartEnabled;
            _input = input;
        }

        public bool IsAvailable => true;

        public bool IsPauseOpen { get; private set; }

        public bool AutoStartEnabled { get; private set; }

        public Task<bool?> GetIsInLevelAsync(CancellationToken cancellationToken = default)
        {
            SyncFromInput();
            return Task.FromResult<bool?>(!IsPauseOpen);
        }

        public Task<ScriptPauseAutoStartSnapshot?> GetPauseAutoStartAsync(CancellationToken cancellationToken = default)
        {
            SyncFromInput();
            if (!IsPauseOpen)
            {
                return Task.FromResult<ScriptPauseAutoStartSnapshot?>(null);
            }

            return Task.FromResult<ScriptPauseAutoStartSnapshot?>(new ScriptPauseAutoStartSnapshot
            {
                AutoStartEnabled = AutoStartEnabled,
                AutoStartCoordinate = new WpfPoint(1320, 296),
                ResumeCoordinate = new WpfPoint(960, 720)
            });
        }

        private void SyncFromInput()
        {
            while (_processedKeyCount < _input.PressedKeys.Count)
            {
                if (_input.PressedKeys[_processedKeyCount] == KeyId.Escape)
                {
                    IsPauseOpen = !IsPauseOpen;
                }

                _processedKeyCount++;
            }

            while (_processedClickCount < _input.Clicks.Count)
            {
                var click = _input.Clicks[_processedClickCount];
                if (IsPauseOpen && click.Coordinate == new WpfPoint(1320, 296))
                {
                    AutoStartEnabled = !AutoStartEnabled;
                }
                else if (IsPauseOpen && click.Coordinate == new WpfPoint(960, 720))
                {
                    IsPauseOpen = false;
                }

                _processedClickCount++;
            }
        }

        public Task<int?> GetGoldAsync(CancellationToken cancellationToken = default) => Task.FromResult<int?>(null);
        public Task<int?> GetRoundAsync(CancellationToken cancellationToken = default) => Task.FromResult<int?>(null);
        public Task<bool?> GetRightUpgradeVisibleAsync(CancellationToken cancellationToken = default) => Task.FromResult<bool?>(null);
        public Task<int?> GetRightTopUpgradeLevelAsync(CancellationToken cancellationToken = default) => Task.FromResult<int?>(null);
        public Task<int?> GetRightMiddleUpgradeLevelAsync(CancellationToken cancellationToken = default) => Task.FromResult<int?>(null);
        public Task<int?> GetRightBottomUpgradeLevelAsync(CancellationToken cancellationToken = default) => Task.FromResult<int?>(null);
        public Task<bool?> GetLeftUpgradeVisibleAsync(CancellationToken cancellationToken = default) => Task.FromResult<bool?>(null);
        public Task<int?> GetLeftTopUpgradeLevelAsync(CancellationToken cancellationToken = default) => Task.FromResult<int?>(null);
        public Task<int?> GetLeftMiddleUpgradeLevelAsync(CancellationToken cancellationToken = default) => Task.FromResult<int?>(null);
        public Task<int?> GetLeftBottomUpgradeLevelAsync(CancellationToken cancellationToken = default) => Task.FromResult<int?>(null);
        public Task<bool?> GetIsPlacingMonkeyAsync(CancellationToken cancellationToken = default) => Task.FromResult<bool?>(null);
        public Task<bool> IsCoordinateColorMatchAsync(WpfPoint scriptCoordinate, int expectedR, int expectedG, int expectedB, int tolerance, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<GameStageStateSnapshot?> CaptureSnapshotAsync(CancellationToken cancellationToken = default) => Task.FromResult<GameStageStateSnapshot?>(new GameStageStateSnapshot { IsInLevel = !IsPauseOpen });
        public Task<ScriptObstacleConfirmationSnapshot?> GetObstacleConfirmationAsync(CancellationToken cancellationToken = default) => Task.FromResult<ScriptObstacleConfirmationSnapshot?>(null);
    }
}
