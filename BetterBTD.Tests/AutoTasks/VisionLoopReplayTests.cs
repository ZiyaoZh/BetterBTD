using BetterBTD.Core.AutoTasks.Strategies;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.GameElements;
using BetterBTD.Models.MyScripts;
using BetterBTD.Models.ScriptEditor;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Services.MyScripts;
using BetterBTD.Services.Tasks.AutoTasks;
using BetterBTD.Services.Tasks.CaptureAnalysis;
using Btd6.AutoVision;
using OpenCvSharp;

namespace BetterBTD.Tests.AutoTasks;

public sealed class VisionLoopReplayTests
{
    [Fact]
    public async Task TwoStageAttemptsStartOnceEachAcrossRecognizedBattleAndRewardFrames()
    {
        var script = Path.Combine(Path.GetTempPath(), $"loop-{Guid.NewGuid():N}.btd");
        try
        {
            ScriptDocumentService.Instance.Save(script, new ScriptDocument
            {
                Instructions = [new ScriptInstructionDocument { CommandType = ScriptCommandType.Comment.ToString() }]
            });
            var strategy = new LoopStageAutoTaskStrategy();
            var state = new AutoTaskRuntimeState(new AutoTaskRequest
            {
                Kind = AutoTaskKind.LoopStage,
                StageTarget = new StageEntryTarget
                {
                    Map = GameMapType.MonkeyMeadow,
                    Difficulty = StageDifficulty.Easy,
                    Mode = StageMode.Standard
                },
                PreferredScriptPath = script
            });
            long sequence = 0;
            GameUiSnapshot Next(VisionSnapshot vision) =>
                GameUiStateService.Observe(vision, ++sequence, DateTimeOffset.UnixEpoch.AddSeconds(sequence));
            var battle = ReadFixture("english-sandbox.png");

            foreach (var reward in new[] { "insta-reward-zh.jpg", "insta-reward-en.jpg" })
            {
                foreach (var page in new[] { "home", "maps", "difficulty", "easy" })
                {
                    var select = Next(new VisionSnapshot("recognized", page, null, []));
                    Assert.Equal(AutoTaskDecisionKind.Navigate, (await strategy.DecideNextAsync(state, select)).Kind);
                }

                var arrival = Next(battle);
                Assert.Equal(GameUiStateId.InLevel, arrival.State);
                var start = await strategy.DecideNextAsync(state, arrival);
                Assert.Equal(AutoTaskDecisionKind.StartScriptExecution, start.Kind);
                Assert.Equal(script, start.ScriptQuery?.PreferredFilePath);
                Assert.Equal(AutoTaskDecisionKind.Wait, (await strategy.DecideNextAsync(state, arrival)).Kind);

                state.RecordScriptExecutionResult(new ScriptExecutionResult
                {
                    Status = ScriptExecutionStatus.Completed,
                    ExecutedStepCount = 1,
                    LastCompletedStepIndex = 0
                });
                Assert.Equal(AutoTaskDecisionKind.Wait, (await strategy.DecideNextAsync(state, Next(battle))).Kind);
                Assert.Equal(AutoTaskDecisionKind.Wait, (await strategy.DecideNextAsync(state, Next(battle))).Kind);

                var settlement = Next(new VisionSnapshot("recognized", "victory_stats", null, []));
                Assert.Equal(AutoTaskDecisionKind.Navigate, (await strategy.DecideNextAsync(state, settlement)).Kind);
                var rewardScreen = Next(ReadFixture(reward));
                Assert.Equal(GameUiStateId.Reward, rewardScreen.State);
                Assert.Equal(AutoTaskDecisionKind.Navigate, (await strategy.DecideNextAsync(state, rewardScreen)).Kind);
            }
        }
        finally
        {
            File.Delete(script);
        }
    }

    private static VisionSnapshot ReadFixture(string name)
    {
        using var frame = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Vision", "Fixtures", name));
        return AutoVisionFrames.Read(frame);
    }
}
