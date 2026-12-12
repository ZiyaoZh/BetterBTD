using System.Drawing;
using System.Text.Json;
using Btd6.AutoVision;
using BetterBTD.Core.AutoTasks.Strategies;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.ScriptEditor;
using BetterBTD.Services.MyScripts;
using BetterBTD.Models.GameElements;
using BetterBTD.Models.MyScripts;

namespace BetterBTD.Tests.AutoTasks;

public sealed class BlackBorderTaskCatalogTests
{
    [Fact]
    public void GetModesForDifficulty_Easy_UsesUnlockTopologyOrder()
    {
        Assert.Equal(
            [
                StageMode.Standard,
                StageMode.PrimaryOnly,
                StageMode.Deflation
            ],
            BlackBorderTaskCatalog.GetModesForDifficulty(StageDifficulty.Easy));
    }

    [Fact]
    public void GetModesForDifficulty_Medium_UsesUnlockTopologyOrder()
    {
        Assert.Equal(
            [
                StageMode.Standard,
                StageMode.MilitaryOnly,
                StageMode.Apopalypse,
                StageMode.Reverse
            ],
            BlackBorderTaskCatalog.GetModesForDifficulty(StageDifficulty.Medium));
    }

    [Fact]
    public void GetModesForDifficulty_Hard_UsesUnlockTopologyOrder()
    {
        Assert.Equal(
            [
                StageMode.Standard,
                StageMode.MagicOnly,
                StageMode.DoubleHpMoabs,
                StageMode.HalfCash,
                StageMode.AlternateBloonsRounds,
                StageMode.Impoppable,
                StageMode.CHIMPS
            ],
            BlackBorderTaskCatalog.GetModesForDifficulty(StageDifficulty.Hard));
    }

    private static readonly string[] BaseMedals =
    [
        "Easy", "Primary Only", "Deflation", "Medium", "Military Only", "Apopalypse", "Reverse",
        "Hard", "Magic Monkeys Only", "Double HP MOABs", "Half Cash", "Alternate Bloons Rounds", "Impoppable"
    ];

    private static VisionControl Card(GameMapType map, bool black = true, int x = 0) =>
        new("map", VisionGameElements.MapName(map), new Rectangle(x, 120, 362, 281), "available", true,
            JsonSerializer.SerializeToElement(new
            {
                medals = BaseMedals.Append(black ? "CHIMPS（无重试）" : "CHIMPS（重试通关）")
            }));

    private static AutoTaskRuntimeState State(string map = "__all__") => new(new AutoTaskRequest
    {
        Kind = AutoTaskKind.BlackBorder,
        VariantKey = $"category=Beginner;map={map}",
        StageTarget = new StageEntryTarget
        {
            Map = GameMapType.MonkeyMeadow, Difficulty = StageDifficulty.Easy, Mode = StageMode.Standard
        }
    });

    private static GameUiSnapshot Grid(long sequence, params VisionControl[] cards) => new()
    {
        SourceFrameSequence = sequence, State = GameUiStateId.MapGrid,
        Vision = new VisionSnapshot("recognized", "maps", null, cards)
    };

    private static BlackBorderScan Scan(AutoTaskRuntimeState state)
    {
        Assert.True(state.TryGetProperty<BlackBorderScan>(BlackBorderAutoTaskStateKeys.Scan, out var scan));
        return scan;
    }

    [Fact]
    public async Task CompletedPages_AdvanceOncePerStableGrid_ThenReturnHome()
    {
        var strategy = new BlackBorderAutoTaskStrategy();
        var state = State();
        long sequence = 0;
        var pages = BlackBorderTaskCatalog.GetMapsByCategory(BlackBorderMapCategory.Beginner).Chunk(6).ToArray();
        foreach (var page in pages)
        {
            var cards = page.Select(m => Card(m.Type)).ToArray();
            var frame = Grid(++sequence, cards);
            Assert.Equal(AutoTaskDecisionKind.Wait, (await strategy.DecideNextAsync(state, frame)).Kind);
            Assert.Equal(AutoTaskDecisionKind.Wait, (await strategy.DecideNextAsync(state, frame)).Kind);
            await strategy.DecideNextAsync(state, Grid(++sequence, cards));
            Assert.Equal(page == pages.Last() ? "back" : "nextPage", Scan(state).Action);
            Assert.Null(Scan(state).Bindings);
        }
        var end = await strategy.DecideNextAsync(state, new GameUiSnapshot { State = GameUiStateId.MainMenu });
        Assert.Equal(AutoTaskDecisionKind.Complete, end.Kind);
    }

    [Fact]
    public async Task LockedNotice_SkipsOnlyTheSelectedMap()
    {
        var strategy = new BlackBorderAutoTaskStrategy();
        var state = State("MonkeyMeadow");
        state.SetProperty(BlackBorderAutoTaskStateKeys.ResolvedScriptContext, new BlackBorderAutoTaskScriptContext
        {
            Category = BlackBorderMapCategory.Beginner, Target = state.Request.StageTarget,
            Hero = HeroType.Quincy, FilePath = "unused.btd"
        });
        await strategy.DecideNextAsync(state, new GameUiSnapshot
        {
            State = GameUiStateId.ConfirmDialog,
            Vision = new VisionSnapshot("recognized", "maps", "map_locked_notice", [])
        });
        await strategy.DecideNextAsync(state, Grid(1, Card(GameMapType.MonkeyMeadow, false)));
        await strategy.DecideNextAsync(state, Grid(2, Card(GameMapType.MonkeyMeadow, false)));
        Assert.Contains(GameMapType.MonkeyMeadow, Scan(state).LockedMaps);
        Assert.Null(Scan(state).Bindings);
        Assert.Equal("back", Scan(state).Action);
    }

    [Fact]
    public async Task MissingTarget_AfterWrapDoesNotReportSuccess()
    {
        var strategy = new BlackBorderAutoTaskStrategy();
        var state = State("MonkeyMeadow");
        long sequence = 0;
        foreach (var map in new[] { GameMapType.InTheLoop, GameMapType.TownCenter, GameMapType.InTheLoop })
        {
            await strategy.DecideNextAsync(state, Grid(++sequence, Card(map)));
            var result = await strategy.DecideNextAsync(state, Grid(++sequence, Card(map)));
            Assert.Equal(sequence == 6 ? AutoTaskDecisionKind.Fail : AutoTaskDecisionKind.Navigate, result.Kind);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GoldMap_VerifiesBlackChimpsAndRetriesOnlyOnce(bool earned)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var library = new ManagedScriptLibraryService(Path.Combine(root.FullName, "library"),
                ScriptDocumentService.Instance, ManagedScriptSlotCatalogService.Instance);
            var path = Path.Combine(root.FullName, "test.btd");
            var map = GameMapType.MonkeyMeadow;
            ScriptDocumentService.Instance.Save(path, new ScriptDocument
            {
                Metadata = new ScriptMetadataDocument
                {
                    Map = map.ToString(), Difficulty = "Hard", Mode = "CHIMPS", Hero = "Quincy", Tags = ["black-border"]
                }
            });
            var script = library.ImportScript(path);
            library.SetBinding(ManagedScriptSlotIdFactory.CreateBlackBorderSlotId(map, StageDifficulty.Hard, StageMode.CHIMPS),
                script.ScriptId);
            var strategy = new BlackBorderAutoTaskStrategy(library);
            var state = State(map.ToString());
            long sequence = 0;
            for (int attempt = 0; attempt < (earned ? 1 : 2); attempt++)
            {
                await strategy.DecideNextAsync(state, Grid(++sequence, Card(map, false)));
                await strategy.DecideNextAsync(state, Grid(++sequence, Card(map, false)));
                var start = await strategy.DecideNextAsync(state, new GameUiSnapshot { State = GameUiStateId.InLevel });
                Assert.Equal(StageMode.CHIMPS, start.ScriptQuery?.StageTarget?.Mode);
                await strategy.DecideNextAsync(state, new GameUiSnapshot { State = GameUiStateId.MainMenu });
            }
            await strategy.DecideNextAsync(state, Grid(++sequence, Card(map, earned)));
            await strategy.DecideNextAsync(state, Grid(++sequence, Card(map, earned)));
            Assert.Equal("back", Scan(state).Action);
            Assert.Equal(earned ? 1 : 0, Scan(state).Confirmed);
            Assert.Equal(earned ? 0 : 1, Scan(state).Unconfirmed.Count);
        }
        finally
        {
            root.Delete(true);
        }
    }
}
