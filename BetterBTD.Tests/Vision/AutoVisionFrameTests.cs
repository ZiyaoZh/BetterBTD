using BetterBTD.Models.AutoTasks;
using BetterBTD.Services.Tasks.AutoTasks;
using BetterBTD.Services.Tasks.CaptureAnalysis;
using BetterBTD.Services.Start.Capture;
using BetterBTD.Services.Diagnostics;
using OpenCvSharp;

namespace BetterBTD.Tests.Vision;

public sealed class AutoVisionFrameTests
{
    [Fact]
    public void CollectionSearchIdentifiesExpertBonusDespiteGiftOverlay()
    {
        using var frame = OpenFixture("collection-results.jpg");
        var snapshot = AutoVisionFrames.Read(frame);
        Assert.Equal(GameUiStateId.MapSearch, GameUiStateService.Observe(snapshot, 1, DateTimeOffset.UtcNow).State);
        Assert.Contains(snapshot.Controls, c => c.Id == "collectionFilter" && c.CanClick);
        var expert = Assert.Single(snapshot.Controls, c => c.Id == "map" && c.CanClick &&
            c.Value.GetProperty("tier").GetString() == "Expert" && c.Value.GetProperty("collectionBonus").GetBoolean());
        Assert.Equal("Infernal", expert.InstanceId);
    }

    [Theory]
    [InlineData("collect", GameUiStateId.CollectionEventClaimable, "collect")]
    [InlineData("ready", GameUiStateId.CollectionEvent, "back play")]
    [InlineData("sniper", GameUiStateId.TwoChests, "card1")]
    [InlineData("hover", GameUiStateId.ThreeChests, "card1")]
    [InlineData("continue", GameUiStateId.ChestOpened, "continue")]
    [InlineData("insta", GameUiStateId.Reward, "dismiss")]
    public void CollectionUsesVisibleActionsAndOriginalCardCount(string file, GameUiStateId state, string expected)
    {
        using var frame = OpenFixture($"collection-{file}.jpg");
        var snapshot = AutoVisionFrames.Read(frame);
        Assert.Equal(state, GameUiStateService.Observe(snapshot, 1, DateTimeOffset.UtcNow).State);
        Assert.Equal(expected, string.Join(" ", snapshot.Controls.Where(c => c.CanClick).Select(c => c.Id + c.InstanceId)));
    }

    [Fact]
    public void CoopRewardsExposeOnlyThreeBottomButtons()
    {
        using var frame = OpenFixture("coop-rewards-zh.jpg");
        var snapshot = AutoVisionFrames.Read(frame);
        Assert.Equal("victory", snapshot.PageId);
        Assert.Equal(new[] { "home", "review", "freeplay" }, snapshot.Controls.Select(c => c.Id));
        Assert.All(snapshot.Controls, c => Assert.True(c.CanClick));
    }

    [Theory]
    [InlineData(1280)]
    [InlineData(1920)]
    [InlineData(2560)]
    public void CoopVictoryUsesTightNextButton(int width)
    {
        using var source = OpenFixture("coop-victory-stats-zh.jpg");
        using var frame = source.Resize(new Size(width, width * 9 / 16));
        var snapshot = AutoVisionFrames.Read(frame);
        Assert.Equal("victory_stats", snapshot.PageId);
        var next = Assert.Single(snapshot.Controls, c => c.Id == "next");
        Assert.True(next.CanClick);
        Assert.Equal(new System.Drawing.Rectangle(844, 855, 228, 99), next.Bounds);
    }

    [Theory]
    [InlineData("coop_intro", "battle", "coop_intro", GameUiStateId.StageHint)]
    [InlineData("coop_exit_confirm", "pause", "coop_exit_confirm", GameUiStateId.ConfirmDialog)]
    [InlineData("connection-zh", null, "network_error", GameUiStateId.NetworkUnavailableDialog)]
    [InlineData("network_error", null, "network_error", GameUiStateId.NetworkUnavailableDialog)]
    public void CoOpFlowPopupsHideBackgroundControls(string file, string? page, string popup, GameUiStateId state)
    {
        using var source = OpenFixture(file + ".jpg");
        using var frame = source.Resize(new Size(1920, 1080));
        var snapshot = AutoVisionFrames.Read(frame);
        Assert.Equal(page, snapshot.PageId);
        Assert.Equal(popup, snapshot.PopupId);
        Assert.Equal(state, GameUiStateService.Observe(snapshot, 1, DateTimeOffset.UtcNow).State);
        string[] expected = popup == "coop_exit_confirm" ? ["cancel", "confirm"] : ["dismiss"];
        Assert.Equal(expected, snapshot.Controls.Where(c => c.CanClick).Select(c => c.Id));
    }

    [Fact]
    public void CoOpPauseHasThreeButtonsAndLoadingLobbyHasNone()
    {
        using var pause = OpenFixture("pause_coop.jpg");
        var snapshot = AutoVisionFrames.Read(pause);
        Assert.Equal("pause", snapshot.PageId);
        Assert.True(GameStageStateService.IsUnexpectedPause(snapshot));
        Assert.False(GameStageStateService.IsUnexpectedPause(snapshot with { PopupId = "coop_exit_confirm" }));
        Assert.False(GameStageStateService.IsUnexpectedPause(snapshot with { Status = "transitioning" }));
        Assert.Null(snapshot.PopupId);
        Assert.Contains(snapshot.Controls, c => c.Id == "home" && c.CanClick && c.Bounds.Contains(960, 828));
        Assert.Contains(snapshot.Controls, c => c.Id == "resume" && c.CanClick && c.Bounds.Contains(1185, 828));
        Assert.Contains(snapshot.Controls, c => c.Id == "store" && c.CanClick);
        Assert.DoesNotContain(snapshot.Controls, c => c.Id is "restart" or "retryRace");
        using var lobby = OpenFixture("coop_lobby_loading.jpg");
        var loading = AutoVisionFrames.Read(lobby);
        Assert.Equal("coop_lobby", loading.PageId);
        Assert.Empty(loading.Controls);
    }

    [Fact]
    public async Task CooperativeReadDismissesPauseOnceAndWaitsForBattle()
    {
        using var pause = OpenFixture("pause_coop.jpg");
        using var battle = OpenFixture("coop-hud-zh.jpg");
        var presses = 0;
        var reads = 0;
        bool Read(long? previous, out Mat? frame, out CaptureFrameInfo info)
        {
            var now = DateTimeOffset.UtcNow;
            info = new(1, ++reads, now, now, now.AddSeconds(1));
            frame = reads <= 2 ? pause.Clone() : battle.Clone();
            return true;
        }

        var stage = new GameStageStateService(() => presses++, new CaptureVisionSession(Read));
        var result = await stage.CaptureSnapshotAsync();
        Assert.True(result?.IsInLevel);
        Assert.Equal(1, presses);
        Assert.Equal(3, reads);
    }

    [Fact]
    public void FindsTeamButtonBelowRound()
    {
        using var frame = OpenFixture("coop-hud-zh.jpg");
        var snapshot = AutoVisionFrames.Read(frame);
        Assert.Equal("battle", snapshot.PageId);
        Assert.Contains(snapshot.Controls, c => c.Id == "coopPanel" && c.CanClick);
        Assert.DoesNotContain(snapshot.Controls, c => c.Id is "giveCash" or "removePlayer");
    }

    [Theory]
    [InlineData("coop-panel-zh.jpg", false, 1280)]
    [InlineData("coop-panel-zh.jpg", false, 1920)]
    [InlineData("coop-panel-zh.jpg", false, 2560)]
    [InlineData("coop-disconnected-zh.jpg", true, 1280)]
    [InlineData("coop-disconnected-zh.jpg", true, 1920)]
    [InlineData("coop-disconnected-zh.jpg", true, 2560)]
    public void DistinguishesDonationFromRemovalByPlayer(string fixture, bool disconnected, int width)
    {
        using var source = OpenFixture(fixture);
        using var frame = source.Resize(new Size(width, width * 9 / 16));
        var snapshot = AutoVisionFrames.Read(frame);
        Assert.Equal("battle", snapshot.PageId);
        Assert.Contains(snapshot.Controls, c => c.Id == "closeCoopPanel" && c.CanClick);
        Assert.DoesNotContain(snapshot.Controls, c => c.Id == "coopPanel");
        Assert.Equal(disconnected ? 1 : 0, snapshot.Controls.Count(c => c.Id == "playerDisconnected"));
        if (disconnected)
            Assert.Contains(snapshot.Controls, c => c is { Id: "playerDisconnected", InstanceId: "P3", CanClick: false });
        var rows = snapshot.Controls.Where(c => c.Id is "giveCash" or "removePlayer").ToArray();
        Assert.Equal(2, rows.Length);
        Assert.Equal(("P1", "giveCash", true), (rows[0].InstanceId, rows[0].Id, rows[0].CanClick));
        Assert.Equal(("P3", disconnected ? "removePlayer" : "giveCash", !disconnected),
            (rows[1].InstanceId, rows[1].Id, rows[1].CanClick));
    }

    [Theory]
    [InlineData("two", "P1", 1280)]
    [InlineData("two", "P1", 2560)]
    [InlineData("four", "P2,P3,P4", 1280)]
    [InlineData("four", "P2,P3,P4", 2560)]
    public void CashPanelOnlyTargetsVisibleTeammates(string size, string expected, int width)
    {
        using var source = OpenFixture($"coop-panel-{size}-zh.jpg");
        using var frame = source.Resize(new Size(width, width * 9 / 16));
        var snapshot = AutoVisionFrames.Read(frame);
        Assert.Equal("battle", snapshot.PageId);
        var gifts = snapshot.Controls.Where(c => c.Id == "giveCash").ToArray();
        Assert.Equal(expected.Split(','), gifts.Select(c => c.InstanceId));
        Assert.All(gifts, c => Assert.True(c.CanClick));
        Assert.DoesNotContain(snapshot.Controls, c => c.Id is "removePlayer" or "playerDisconnected");
    }

    [Fact]
    public void CenteredDisconnectHasNoPlayerAction()
    {
        using var frame = OpenFixture("coop-offline-zh.jpg");
        var snapshot = AutoVisionFrames.Read(frame);
        Assert.Contains(snapshot.Controls, c => c is { Id: "giveCash", InstanceId: "P1", CanClick: true });
        var offline = Assert.Single(snapshot.Controls, c => c.InstanceId == "P3");
        Assert.Equal("playerDisconnected", offline.Id);
        Assert.False(offline.CanClick);
    }

    [Theory]
    [InlineData(924, 129, 37, 34, true)]  // Balance coins
    [InlineData(870, 140, 32, 35, false)] // Player badge
    [InlineData(1045, 185, 12, 12, false)] // Green button background
    public void DonationRequiresBadgeAndGreenButtonButNotBalanceCoins(int x, int y, int width, int height, bool expected)
    {
        using var frame = OpenFixture("coop-panel-two-zh.jpg");
        Cv2.Rectangle(frame, new Rect(x, y, width, height), Scalar.Black, -1);
        var snapshot = AutoVisionFrames.Read(frame);
        Assert.Contains(snapshot.Controls, c => c.Id == "closeCoopPanel");
        var gifts = snapshot.Controls.Where(c => c.Id == "giveCash");
        if (expected)
            Assert.Equal("P1", Assert.Single(gifts).InstanceId);
        else
            Assert.Empty(gifts);
    }

    [Fact]
    public void GreenButtonWithoutAmountCannotDonate()
    {
        using var frame = OpenFixture("coop-panel-zh.jpg");
        Cv2.Rectangle(frame, new Rect(965, 180, 65, 25), new Scalar(5, 229, 104), -1);
        var snapshot = AutoVisionFrames.Read(frame);
        var donation = Assert.Single(snapshot.Controls, c => c.Id == "giveCash");
        Assert.Equal("P3", donation.InstanceId);
        Assert.DoesNotContain(snapshot.Controls, c => c.Id == "removePlayer");
    }

    [Fact]
    public void ReadsCandyFallsOnThirdCoopPage()
    {
        using var bgr = OpenFixture("coop-maps3-zh.jpg");
        var snapshot = AutoVisionFrames.Read(bgr);
        Assert.Equal("coop_maps", snapshot.PageId);
        var cards = snapshot.Controls.Where(c => c.Id == "map").ToArray();
        Assert.Equal(6, cards.Length);
        var candy = Assert.Single(cards, c => c.InstanceId == "Candy Falls");
        Assert.True(candy.CanClick);
        Assert.False(candy.Value.GetProperty("collectionBonus").GetBoolean());
        Assert.True(candy.Bounds.Contains(536, 573));
    }

    [Fact]
    public void CoopMapReportsCollectionGiftOnlyOnMarkedCard()
    {
        using var source = OpenFixture("collection-results.jpg");
        using var gifts = source.Resize(new Size(1920, 1080));
        var expert = Assert.Single(AutoVisionFrames.Read(gifts).Controls, c => c.Id == "map" &&
            c.Value.GetProperty("tier").GetString() == "Expert" && c.Value.GetProperty("collectionBonus").GetBoolean());
        using var lobby = OpenFixture("coop-maps3-zh.jpg");
        using var grid = lobby.Resize(new Size(1920, 1080));
        var candy = Assert.Single(AutoVisionFrames.Read(grid).Controls, c => c.InstanceId == "Candy Falls");
        // The fixtures cover different events. Transfer only the gift region, retaining the co-op overlay.
        using var gift = gifts.SubMat(new Rect(expert.Bounds.X + 310, expert.Bounds.Y + 116, 68, 60));
        using var destination = grid.SubMat(new Rect(candy.Bounds.X + 310, candy.Bounds.Y + 116, 68, 60));
        gift.CopyTo(destination);
        var snapshot = AutoVisionFrames.Read(grid);
        Assert.Equal("coop_maps", snapshot.PageId);
        var marked = Assert.Single(snapshot.Controls, c => c.Id == "map" && c.Value.GetProperty("collectionBonus").GetBoolean());
        Assert.Equal("Candy Falls", marked.InstanceId);
    }

    [Fact]
    public void ReadsUnrestrictedCoopLobbyWithTwoSlots()
    {
        using var bgr = OpenFixture("coop-lobby-zh.jpg");
        var snapshot = AutoVisionFrames.Read(bgr);
        Assert.Equal("coop_lobby", snapshot.PageId);
        Assert.Equal("none", Assert.Single(snapshot.Controls, c => c.Id == "partition").Value.GetString());
        Assert.Equal("closed", Assert.Single(snapshot.Controls, c => c.Id == "slot4").Value.GetString());
        Assert.Contains(snapshot.Controls, c => c.Id == "enableSlot3" && c.CanClick);
        Assert.DoesNotContain(snapshot.Controls, c => c.Id == "enableSlot4");
        Assert.False(Assert.Single(snapshot.Controls, c => c.Id == "ready").CanClick);
    }

    [Theory]
    [InlineData(1, 9, 9, 9)]
    [InlineData(3, 201, 37, 9)]
    [InlineData(4, 201, 37, 9)]
    public void ScriptPixelReadsScaledCoordinateAcrossCaptureFormats(int channels, int red, int green, int blue)
    {
        using var frame = new Mat(2, 4, MatType.CV_8UC(channels), Scalar.All(0));
        using var point = new Mat(frame, new Rect(2, 0, 1, 1));
        point.SetTo(new Scalar(9, 37, 201, 0));
        var sample = AutoVisionFrames.ReadPixel(frame, new System.Windows.Point(720, 270));
        Assert.Equal(new System.Drawing.Point(2, 0), sample.Position);
        Assert.Equal((red, green, blue), ((int)sample.Color.R, (int)sample.Color.G, (int)sample.Color.B));
    }

    [Fact]
    public void FrameCopyIsSkippedOnlyForAnAlreadyObservedSequence()
    {
        using var source = new Mat(1, 1, MatType.CV_8UC1, Scalar.All(42));
        var publishedAt = DateTimeOffset.UtcNow;
        using var first = GameCaptureService.CopyForObservation(source, 1, publishedAt, null);
        Assert.NotNull(first);
        Assert.NotEqual(source.Data, first.Data);
        for (var i = 0; i < 9; i++)
            Assert.Null(GameCaptureService.CopyForObservation(source, 1, publishedAt, 1));

        using var next = GameCaptureService.CopyForObservation(source, 2, publishedAt, 1);
        Assert.NotNull(next);
        Assert.Equal((byte)42, next.At<byte>(0, 0));
    }

    [Fact]
    public void CachedObservationSuppliesEvidenceToANewDiagnosticScope()
    {
        using var source = new Mat(1, 1, MatType.CV_8UC1, Scalar.All(42));
        using var scope = ExecutionObservationScope.Begin(true, isolated: true);
        Assert.NotNull(scope);
        var publishedAt = DateTimeOffset.UtcNow;
        Assert.Null(GameCaptureService.CopyForObservation(source, 7, publishedAt, 7));
        var evidence = scope.GetEvidence();
        Assert.NotNull(evidence);
        Assert.Equal(7, evidence.Sequence);
        Assert.Equal(publishedAt, evidence.CapturedAt);
        Assert.Equal(new byte[] { 42 }, evidence.Pixels);
    }

    [Theory]
    [InlineData("insta-reward-zh.jpg", "skip_all")]
    [InlineData("insta-reward-en.jpg", "dismiss")]
    [InlineData("reward-knowledge-zh.png", "dismiss")]
    [InlineData("reward-claimed-wide-zh.png", "ok")]
    public void ReadsAvailableRewardAction(string fixture, string expectedAction)
    {
        using var bgr = OpenFixture(fixture);
        var snapshot = AutoVisionFrames.Read(bgr);
        Assert.Equal("reward", snapshot.PageId);
        Assert.Null(snapshot.PopupId);
        Assert.Contains(snapshot.Controls, control => control.Id == expectedAction && control.CanClick);
    }

    [Fact]
    public void ReadsStarterHeroGridWithOnlyQuincyUnlocked()
    {
        using var bgr = OpenFixture("heroes-starter-zh.jpg");
        var snapshot = AutoVisionFrames.Read(bgr);
        Assert.Equal("heroes", snapshot.PageId);
        Assert.Null(snapshot.PopupId);
        Assert.Contains(snapshot.Controls, control => control.Id == "back" && control.CanClick);
        Assert.Equal("quincy", Assert.Single(snapshot.Controls, c => c.Id == "previewHero").Value.GetString());
        Assert.Equal("selected", Assert.Single(snapshot.Controls, c => c.Id == "selectHero").Value.GetString());
        var cards = snapshot.Controls.Where(c => c.Id == "heroCard").ToList();
        Assert.Equal(15, cards.Count);
        Assert.Equal("quincy", Assert.Single(cards, c => c.Value.GetProperty("previewed").GetBoolean()).InstanceId);
        Assert.All(cards.Where(c => c.InstanceId != "quincy"), card =>
            Assert.True(card.Value.GetProperty("locked").GetBoolean()));
    }

    [Fact]
    public void ReadsTwoActionVictoryControls()
    {
        using var bgr = OpenFixture("victory-two-actions-zh.png");
        var snapshot = AutoVisionFrames.Read(bgr);
        Assert.Equal("recognized", snapshot.Status);
        Assert.Equal("victory", snapshot.PageId);
        Assert.Null(snapshot.PopupId);
        var clickable = snapshot.Controls.Where(control => control.CanClick).Select(control => control.Id).ToHashSet();
        Assert.True(clickable.SetEquals(["home", "freeplay"]));
    }

    [Fact]
    public void ReadsEnglishHudFromFourChannelCapture()
    {
        using var bgr = OpenFixture("english-sandbox.png");
        using var bgra = new Mat();
        Cv2.CvtColor(bgr, bgra, ColorConversionCodes.BGR2BGRA);
        var snapshot = AutoVisionFrames.Read(bgra);
        Assert.Equal("battle", snapshot.PageId);
        var values = snapshot.Controls.ToDictionary(control => control.Id, control => control.Value);
        Assert.Equal(890L, values["lives"].GetInt64());
        Assert.Equal(1234567L, values["cash"].GetInt64());
        Assert.Equal(1, values["round"].GetProperty("current").GetInt32());
    }

    [Theory]
    [InlineData("race-event.jpg", "free")]
    [InlineData("race-pass.jpg", "passActive")]
    public void ReadsRaceEntryStatusEvenWhenBothAccountsShowPassButton(string fixture, string status)
    {
        using var bgr = OpenFixture(fixture);
        var snapshot = AutoVisionFrames.Read(bgr);
        Assert.Equal("event_race", snapshot.PageId);
        Assert.Contains(snapshot.Controls, c => c.Id == "racePass" && c.CanClick);
        var entry = Assert.Single(snapshot.Controls, c => c.Id == "entryStatus");
        Assert.False(entry.CanClick);
        Assert.Equal(status, entry.Value.GetString());
    }

    [Theory]
    [InlineData("race-pause-pass.jpg", "pause", "free")]
    [InlineData("race-defeat-pass.jpg", "defeat", "free")]
    [InlineData("race-victory.jpg", "victory", "free")]
    [InlineData("race-victory-paid.jpg", "victory", "paid")]
    public void ReadsRaceRetryStatus(string fixture, string page, string status)
    {
        using var bgr = OpenFixture(fixture);
        var snapshot = AutoVisionFrames.Read(bgr);
        Assert.Equal(page, snapshot.PageId);
        Assert.DoesNotContain(snapshot.Controls, c => c.Id == "restart");
        var retry = Assert.Single(snapshot.Controls, c => c.Id == "retryRace");
        Assert.True(retry.CanClick);
        Assert.Equal(status, retry.Value.GetString());
    }

    [Theory]
    [InlineData(1280)]
    [InlineData(1920)]
    [InlineData(2560)]
    public void ImpoppableIntroSurvivesDimmedCoopBackdropButRequiresBadge(int width)
    {
        using var source = OpenFixture("impoppable-intro-zh.png");
        Assert.Equal("impoppable_intro", AutoVisionFrames.Read(source).PopupId);
        using var mask = new Mat(source.Size(), MatType.CV_8UC1, Scalar.Black);
        Cv2.Rectangle(mask, new Rect(0, 0, source.Width, 213), Scalar.White, -1);
        Cv2.Circle(mask, new Point(640, 165), 67, Scalar.Black, -1);
        source.SetTo(Scalar.All(20), mask);
        using var frame = source.Resize(new Size(width, width * 9 / 16));
        var snapshot = AutoVisionFrames.Read(frame);
        Assert.Equal("battle", snapshot.PageId);
        Assert.Equal("impoppable_intro", snapshot.PopupId);
        Assert.Equal("dismiss", Assert.Single(snapshot.Controls, c => c.CanClick).Id);

        Cv2.Circle(frame, new Point(width / 2, width * 165 / 1280), width * 68 / 1280, Scalar.Black, -1);
        Assert.NotEqual("impoppable_intro", AutoVisionFrames.Read(frame).PopupId);
    }

    [Theory]
    [InlineData("hero-unlock-zh.jpg", "hero_unlock")]
    [InlineData("hero-unlock-obyn-zh.jpg", "hero_unlock")]
    [InlineData("race-intro.png", "race_intro")]
    [InlineData("upgrade-intro-zh.jpg", "battle_tutorial")]
    [InlineData("auto-start-intro-zh.jpg", "battle_tutorial")]
    [InlineData("black-bloon-intro-zh.jpg", "battle_tutorial")]
    [InlineData("camo-intro-zh.jpg", "battle_tutorial")]
    public void IntroExposesOnlyDismissBeforeBattle(string fixture, string popupId)
    {
        using var bgr = OpenFixture(fixture);
        var reader = new Btd6.AutoVision.VisionReader();
        AutoVisionFrames.WithBitmap(bgr, bitmap => reader.Observe(bitmap, 0));
        var snapshot = AutoVisionFrames.WithBitmap(bgr, bitmap => reader.Observe(bitmap, 120));
        Assert.Equal("recognized", snapshot.Status);
        Assert.Equal("battle", snapshot.PageId);
        Assert.Equal(popupId, snapshot.PopupId);
        Assert.Contains(snapshot.Controls, control => control.Id == "message" && !control.CanClick);
        Assert.Equal("dismiss", Assert.Single(snapshot.Controls, control => control.CanClick).Id);
        var navigator = Btd6.AutoVision.VisionNavigator.ToPage("battle");
        Assert.Equal("dismiss", navigator.Next(snapshot, 120).Target?.Id);
    }

    [Theory]
    [InlineData("race-running.jpg")]
    [InlineData("race-cooldown.jpg")]
    public void RecognizesRaceBattleWhenNextRoundButtonIsGreyedOut(string fixture)
    {
        using var bgr = OpenFixture(fixture);
        var panelButton = new Rect(
            1654 * bgr.Width / 1920,
            960 * bgr.Height / 1080,
            110 * bgr.Width / 1920,
            110 * bgr.Height / 1080);
        using (var region = new Mat(bgr, panelButton))
            region.SetTo(new Scalar(128, 128, 128));

        var snapshot = AutoVisionFrames.Read(bgr);
        Assert.Equal("recognized", snapshot.Status);
        Assert.Equal("battle", snapshot.PageId);
        Assert.Null(snapshot.PopupId);
        Assert.Contains(snapshot.Controls, control => control.Id == "pause" && control.CanClick);
        Assert.Contains(snapshot.Controls, control => control.Id == "upgrade" && control.CanClick);
        Assert.DoesNotContain(snapshot.Controls, control => control.Id is "nextRound" or "powers" or "balloonPanel");
        var stage = GameStageStateService.FromVision(snapshot, DateTimeOffset.UtcNow);
        Assert.True(stage.IsInLevel);
    }

    [Fact]
    public void ObservationsRequireDistinctFramesFromOneCaptureSession()
    {
        using var source = OpenFixture("english-sandbox.png");
        var now = DateTimeOffset.UtcNow;
        var info = new CaptureFrameInfo(1, 1, now, now.AddMilliseconds(50));
        bool available = true;
        var session = new CaptureVisionSession(ReadFrame);

        var raw = session.ReadLatest(out _);
        Assert.Equal("battle", raw?.PageId);
        Assert.Same(raw, session.ReadLatest(out _));
        var first = session.ObserveLatest(out _);
        Assert.Equal("transitioning", first?.Status);
        Assert.Same(first, session.ObserveLatest(out _));

        info = info with { Sequence = 2 };
        Assert.Equal("recognized", session.ObserveLatest(out _)?.Status);

        info = info with { Session = 2, Sequence = 3 };
        Assert.Equal("transitioning", session.ObserveLatest(out _)?.Status);
        info = info with { Sequence = 4 };
        Assert.Equal("recognized", session.ObserveLatest(out _)?.Status);

        available = false;
        Assert.Null(session.ReadLatestPixel(default));
        available = true;
        info = info with { Sequence = 5 };
        Assert.Equal("transitioning", session.ObserveLatest(out _)?.Status);

        using var scope = ExecutionObservationScope.Begin(true, isolated: true);
        Assert.NotNull(scope);
        session.ObserveLatest(out _);
        var evidence = scope.GetEvidence();
        Assert.NotNull(evidence);
        Assert.Equal(info.Sequence, evidence.Sequence);
        Assert.Equal(info.CapturedAt, evidence.CapturedAt);

        bool ReadFrame(long? cached, out Mat? frame, out CaptureFrameInfo metadata)
        {
            metadata = info;
            frame = available ? GameCaptureService.CopyForObservation(source, info.Sequence, info.CapturedAt, cached) : null;
            return available;
        }
    }

    private static Mat OpenFixture(string name) =>
        Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Vision", "Fixtures", name), ImreadModes.Color);
}
