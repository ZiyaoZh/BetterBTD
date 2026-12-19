using System.Drawing;
using System.Text.Json;
using BetterBTD.Core.AutoTasks.Runtime;
using BetterBTD.Core.Config;
using BetterBTD.Core.RobotControl;
using BetterBTD.Core.Simulator;
using BetterBTD.Helpers;
using BetterBTD.Models;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.RobotControl;
using BetterBTD.Services.Tasks.Input;
using BetterBTD.Tests.TestDoubles;
using Btd6.AutoVision;

namespace BetterBTD.Tests.RobotControl;

public sealed class RobotInputTextTests
{
    private static RobotActionRequest Request(object? text, string page = "coop_join", string id = "code") =>
        new()
        {
            Parameters = new Dictionary<string, object?>
            {
                ["pageId"] = page, ["controlId"] = id, ["text"] = JsonSerializer.SerializeToElement(text)
            }
        };

    private static GameUiSnapshot Screen(long sequence, string page = "coop_join", string id = "code",
        string value = "空", string? popup = null) => new()
    {
        SourceFrameSequence = sequence,
        CapturedAt = DateTimeOffset.UtcNow,
        Vision = new("recognized", page, popup, [new VisionControl(id, null, new Rectangle(10, 20, 100, 40),
            "available", true, JsonSerializer.SerializeToElement(value))])
    };

    [Fact]
    public void OnlyRecognizedTextFieldsAcceptSingleLineStrings()
    {
        foreach (var text in new object?[] { null, 123, true, "", " ", "AB\nCD", "AB-CD", new string('A', 65) })
            Assert.False(RobotInputTextAction.Validate(Screen(1), Request(text), out _).CanExecute);
        Assert.False(RobotInputTextAction.Validate(Screen(1, id: "start"),
            Request("ABC", id: "start"), out _).CanExecute);
        Assert.False(RobotInputTextAction.Validate(Screen(1, popup: "confirm"), Request("ABC"), out _).CanExecute);
        foreach (var page in new[] { "maps", "coop_maps" })
        {
            Assert.True(RobotInputTextAction.Validate(Screen(1, page, "searchQuery"),
                Request("猴子 草地", page, "searchQuery"), out var query).CanExecute);
            Assert.Equal("猴子 草地", query);
        }
    }

    [Theory]
    [InlineData("success", true, true)]
    [InlineData("empty", true, false)]
    [InlineData("pageChanged", false, false)]
    [InlineData("focusLost", false, false)]
    public async Task RechecksTargetAndConfirmsInput(string scenario, bool sent, bool completed)
    {
        var bounds = new NativeWindowBounds(0, 0, 1920, 1080);
        var environment = new FakeScriptInputSimulationEnvironment(new GameWindowInfo(123, "test", bounds, bounds, 1d));
        var dispatcher = new RecordingInputSimulationCommandDispatcher();
        var context = new RobotActionContext
        {
            OperationId = "test", CurrentSnapshot = Screen(1),
            GameCapture = GameCaptureService.Instance, CoordinateTransform = CoordinateTransformService.Instance,
            InputSimulation = new ScriptInputSimulationService(environment, dispatcher),
            GameUiState = new Frames(sequence =>
            {
                if (sequence == 4 && scenario == "focusLost")
                    environment.IsForeground = false;
                return sequence == 3 && scenario == "pageChanged" ? Screen(sequence, "home")
                    : Screen(sequence, value: sequence >= 6 && scenario == "success" ? "已输入" : "空");
            })
        };
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var result = await new RobotInputTextAction().ExecuteAsync(context, Request("abc123"),
            new Progress<RobotActionProgress>(), timeout.Token);
        Assert.Equal(completed, result.Status == RobotActionExecutionStatus.Completed);
        var entries = dispatcher.Commands.Where(c => c.Type == InputSimulationCommandType.TextEntry);
        if (sent)
        {
            Assert.Equal("ABC123", Assert.Single(entries).Text);
            Assert.Contains(dispatcher.Commands, c => c.Key == KeyId.A);
        }
        else
            Assert.Empty(entries);
        Assert.DoesNotContain(dispatcher.Commands, c => c.Key == KeyId.Enter);
    }

    private sealed class Frames(Func<long, GameUiSnapshot> next) : IGameUiStateService
    {
        private long _sequence = 1;
        public Task<GameUiSnapshot> CaptureSnapshotAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(next(++_sequence));
        public void ResetStabilizationState() => _sequence = 1;
    }
}
