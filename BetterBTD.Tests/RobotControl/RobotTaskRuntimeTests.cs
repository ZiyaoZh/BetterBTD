using System.Net;
using System.IO;
using System.Net.Http.Json;
using BetterBTD.Models;
using BetterBTD.Tests.TestDoubles;
using BetterBTD.Models.GameElements;
using BetterBTD.Models.ScriptEditor;
using BetterBTD.Services.MyScripts;
using System.Net.NetworkInformation;
using System.Text.Json;
using System.Net.Sockets;
using System.Text;
using BetterBTD.Core.AutoTasks.Runtime;
using BetterBTD.Core.GameControl;
using BetterBTD.Core.RobotControl;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.RobotControl;
using BetterBTD.Services.Tasks.AutoTasks;
using BetterBTD.Services.Tasks.Input;
using BetterBTD.Services.Tasks.RobotControl;

namespace BetterBTD.Tests.RobotControl;

public sealed class RobotTaskRuntimeTests
{
    [Fact]
    public async Task ManagedPlanAndRunningOperationShareRevisionAndTargets()
    {
        using var root = new RobotScriptActionTests.TemporaryLibrary();
        var path = Path.Combine(root.Path, "demo.btd");
        ScriptDocumentService.Instance.Save(path, new ScriptDocument
        {
            Instructions =
            [
                new() { CommandType = "Wait", WaitMode = "Time", WaitTimeMilliseconds = 900 },
                new() { CommandType = "PlaceMonkey", MonkeyBindingId = "A", SelectedMonkeyTower = "DartMonkey",
                    PositionX = 600, PositionY = 300 }
            ]
        });
        var script = root.Library.ImportScript(path);
        var input = new RecordingScriptInputService { HasTarget = true };
        long sequence = 0;
        var action = new RobotScriptAction(root.Library, new()
        {
            Input = input, Capture = new NullScriptCaptureService(),
            GameStageState = new QueueGameStageStateService([])
            {
                SnapshotFactory = () => new()
                {
                    SourceFrameSequence = ++sequence, IsInLevel = true, Gold = 600,
                    IsPlacingMonkey = input.PressedHotkeys.Count switch
                    {
                        1 => input.Clicks.Count == 0,
                        2 => input.PressedKeys.Count == 0,
                        _ => false
                    }
                }
            }
        });
        var coordinator = new RobotTaskCoordinator(new RobotActionRegistry([action]), [],
            new StaticGameUiStateService(), GameCaptureService.Instance,
            ScriptInputSimulationService.Instance, CoordinateTransformService.Instance);
        var runtime = new RobotTaskRuntime(coordinator, new RobotTaskHttpServer(coordinator, root.Library),
            new GameControlLeaseCoordinator(), () => { });
        var token = RobotTaskConstants.GenerateDefaultAccessToken();
        var url = $"http://127.0.0.1:{ReservePort()}/";
        await runtime.StartAsync(new RobotTaskRuntimeOptions { ListenUrl = url, AccessToken = token });
        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(url + "api/robot-task/") };
            client.DefaultRequestHeaders.Authorization = new("Bearer", token);
            var plan = await client.GetFromJsonAsync<JsonElement>($"scripts/{script.ScriptId}/deployment-plan");
            var revision = plan.GetProperty("planRevision").GetString();
            Assert.Empty(input.Clicks);
            Assert.Empty(input.PressedHotkeys);
            var response = await client.PostAsJsonAsync("actions/run_script/start", new
            {
                parameters = new { scriptId = script.ScriptId, executionMode = "cooperative",
                    planRevision = revision }
            });
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("operationId").GetString();
            var sawWait = false;
            using var timeout = new CancellationTokenSource(10000);
            while (true)
            {
                await Task.Delay(50, timeout.Token);
                var op = await client.GetFromJsonAsync<JsonElement>("operations/" + id, timeout.Token);
                if (!op.GetProperty("data").TryGetProperty("deployment", out var live)) continue;
                Assert.Equal(revision, live.GetProperty("planRevision").GetString());
                if (op.GetProperty("status").GetString() == "Running")
                {
                    if (live.GetProperty("next").ValueKind == JsonValueKind.Object)
                    {
                        Assert.Equal("A", live.GetProperty("next").GetProperty("bindingId").GetString());
                        sawWait = true;
                    }
                    continue;
                }
                Assert.Equal("Completed", op.GetProperty("status").GetString());
                Assert.True(sawWait);
                var tower = live.GetProperty("objects")[0];
                Assert.Equal("Placed", tower.GetProperty("status").GetString());
                Assert.Equal(plan.GetProperty("towers")[0].GetProperty("x").GetDouble(), tower.GetProperty("x").GetDouble());
                Assert.Equal(2, input.Clicks.Count);
                Assert.Equal(input.Clicks[0].Coordinate, input.Clicks[1].Coordinate);
                Assert.Equal(BetterBTD.Core.Config.KeyId.Escape, Assert.Single(input.PressedKeys));
                break;
            }
        }
        finally
        {
            await runtime.StopAsync();
        }
    }

    [Theory]
    [InlineData(RobotActionExecutionStatus.Failed)]
    [InlineData(RobotActionExecutionStatus.TimedOut)]
    public void AlertsAreEdgeTriggered(RobotActionExecutionStatus failure)
    {
        var filter = new RobotTaskHttpServer.AlertFilter();
        var alerts = new List<string>();
        var snapshot = new RobotTaskStatusSnapshot
        {
            LastResult = new() { OperationId = "op", Status = failure },
            GameState = new() { ValidUntil = DateTimeOffset.UtcNow.AddMinutes(1), PopupId = "coop_reconnecting" }
        };
        filter.Update(snapshot, alerts.Add);
        filter.Update(snapshot, alerts.Add);
        filter.Update(new(), alerts.Add);
        filter.Update(snapshot, alerts.Add);
        Assert.Equal(new[] { failure.ToString(), "reconnect", "capture", "reconnect" }, alerts);
    }

    private const string TestAccessToken = "BTBTD-TEST01";

    private static Btd6.AutoVision.VisionControl Control(string id, object? value = null, bool clickable = false) =>
        new(id, null, new(10, 10, 20, 20), clickable ? "available" : "disabled", clickable,
            JsonSerializer.SerializeToElement(value));

    private static RobotGameStateSnapshot Observe(string page, params Btd6.AutoVision.VisionControl[] controls)
    {
        var now = DateTimeOffset.UtcNow;
        return RobotGameStateSnapshot.From(GameUiStateService.Observe(
            new("recognized", page, null, controls), 42, now, validUntil: now.AddSeconds(5)));
    }

    [Fact]
    public void LobbyRequiresCompleteSlotEvidence()
    {
        var loading = Assert.IsType<RobotLobbySnapshot>(Observe("coop_lobby").Lobby);
        Assert.True(loading.Loading);
        Assert.Null(loading.Joined);
        Assert.Null(loading.Capacity);
        Assert.Null(loading.ReadyAvailable);
        Assert.Empty(loading.HostEvidence);

        var partial = Assert.IsType<RobotLobbySnapshot>(Observe("coop_lobby", Control("slot1", "occupied")).Lobby);
        Assert.Null(partial.Loading);
        Assert.Null(partial.Joined);
        Assert.Null(partial.Capacity);

        var game = Observe("coop_lobby", Control("slot1", "occupied"), Control("slot2", "occupied"),
            Control("slot3", "waiting"), Control("slot4", "closed"), Control("ready"),
            Control("changeMap", clickable: true), Control("currentMap", "Hedge"), Control("partition", "none"),
            Control("difficulty", "hard"), Control("mode", "standard"));
        Assert.True(game.IsCoop);
        var lobby = Assert.IsType<RobotLobbySnapshot>(game.Lobby);
        Assert.False(lobby.Loading);
        Assert.Equal(2, lobby.Joined);
        Assert.Equal(3, lobby.Capacity);
        Assert.False(lobby.ReadyAvailable);
        Assert.Equal("changeMap", Assert.Single(lobby.HostEvidence));
        Assert.Equal(("Hedge", "hard", "standard", "none"), (lobby.Map, lobby.Difficulty, lobby.Mode, lobby.Partition));
        Assert.Equal(10, game.Controls.Count);
    }

    [Fact]
    public void BattleUsesOnlyMatchingStageAndCurrentEvidence()
    {
        var battle = Observe("battle", Control("cash", 0), Control("round", new { current = 3, total = 80 }),
            Control("cancelPlacement"), Control("coopPanel"));
        Assert.True(battle.IsFresh);
        Assert.Equal(0, battle.Gold);
        Assert.Equal(3, battle.Round);
        Assert.True(battle.IsPlacingMonkey);
        Assert.True(battle.IsCoop);
        Assert.False(battle.IsPaused);
        Assert.True(Observe("pause").IsPaused);
        Assert.Null(Observe("battle").IsCoop);
        var now = DateTimeOffset.UtcNow;
        var stale = RobotGameStateSnapshot.From(GameUiStateService.Observe(new("recognized", "battle", null, []),
            43, now, new() { CapturedAt = now.AddSeconds(-1), Gold = 900, Round = 80 }, now.AddSeconds(-1)));
        Assert.False(stale.IsFresh);
        Assert.Null(stale.Gold);
        Assert.Null(stale.Round);
    }

    [Theory]
    [InlineData("coop_rejoin_confirm")]
    [InlineData("coop_abandon_confirm")]
    public void RejoinPromptOnlyExposesExplicitChoices(string popup)
    {
        var now = DateTimeOffset.UtcNow;
        var game = RobotGameStateSnapshot.From(GameUiStateService.Observe(
            new("recognized", "battle", popup,
                [Control("message"), Control("cancel", clickable: true), Control("confirm", clickable: true)]),
            52, now, new() { CapturedAt = now, Gold = 800, Round = 4 }, now.AddSeconds(2)));
        Assert.True(game.IsCoop);
        Assert.Null(game.Gold);
        Assert.Null(game.Round);
        Assert.Equal(["cancel", "confirm"], game.Controls.Where(c => c.CanClick).Select(c => c.Id));
    }

    [Fact]
    public void ReconnectingHidesBattleValuesAndOffersNoExit()
    {
        var now = DateTimeOffset.UtcNow;
        var game = RobotGameStateSnapshot.From(GameUiStateService.Observe(
            new("recognized", "battle", "coop_reconnecting", [Control("message")]), 51, now,
            new() { CapturedAt = now, Gold = 800, Round = 69 }, now.AddSeconds(2)));
        Assert.True(game.IsCoop);
        Assert.Null(game.Gold);
        Assert.Null(game.Round);
        Assert.Null(game.IsPaused);
        Assert.False(Assert.Single(game.Controls).CanClick);
    }
    [Fact]
    public void ScreenshotEncodesOpaquePixelsAndMatchingFrameMetadata()
    {
        using var frame = new OpenCvSharp.Mat(720, 1280, OpenCvSharp.MatType.CV_8UC4, new OpenCvSharp.Scalar(12, 34, 56, 0));
        var now = DateTimeOffset.UtcNow;
        var shot = JsonSerializer.SerializeToElement(RobotTaskHttpServer.EncodeScreenshot(frame,
            new(1, 21, now, now, now.AddSeconds(5))), JsonSerializerOptions.Web);
        Assert.Equal(21, shot.GetProperty("sourceFrameSequence").GetInt64());
        Assert.Equal(21, shot.GetProperty("game").GetProperty("sourceFrameSequence").GetInt64());
        Assert.Equal(now, shot.GetProperty("game").GetProperty("capturedAt").GetDateTimeOffset());
        Assert.Equal(1920, shot.GetProperty("referenceWidth").GetInt32());
        Assert.Equal(1080, shot.GetProperty("referenceHeight").GetInt32());
        using var image = OpenCvSharp.Cv2.ImDecode(shot.GetProperty("imageBase64").GetBytesFromBase64(),
            OpenCvSharp.ImreadModes.Unchanged);
        Assert.Equal(3, image.Channels());
        Assert.Equal(shot.GetProperty("gameArea").GetProperty("width").GetInt32(), image.Width);
        Assert.Equal(720, image.Height);
        Assert.Equal(new OpenCvSharp.Vec3b(12, 34, 56), image.At<OpenCvSharp.Vec3b>(0, 0));
    }
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("1234567")]
    [InlineData("BTBTD 123")]
    [InlineData("中文口令1234")]
    public void InvalidAccessToken_IsRejected(string? token)
    {
        Assert.Throws<InvalidOperationException>(() =>
            RobotTaskHttpServer.GetAuthorization(token));
    }

    [Fact]
    public void ListenUrlPresetsAndWildcardMapping_WorkAsExpected()
    {
        Assert.Equal("http://127.0.0.1:18766/", RobotTaskConstants.BuildListenUrl("127.0.0.1"));
        Assert.Equal("http://0.0.0.0:18766/", RobotTaskConstants.BuildListenUrl("0.0.0.0", "invalid-url"));
        Assert.Equal("http://0.0.0.0:19000/", RobotTaskConstants.BuildListenUrl("0.0.0.0", "http://127.0.0.1:19000/"));
        Assert.Equal("http://127.0.0.1:19000/", RobotTaskConstants.BuildListenUrl("127.0.0.1", "http://0.0.0.0:19000/"));

        var normalizedAny = RobotTaskHttpServer.NormalizeListenUrl("http://0.0.0.0:18766");
        Assert.Equal("http://0.0.0.0:18766/", normalizedAny);
        Assert.Equal("http://+:18766/", RobotTaskHttpServer.ToListenerPrefix(normalizedAny));
        Assert.Equal("http://127.0.0.1:18766/", RobotTaskHttpServer.ToListenerPrefix("http://127.0.0.1:18766/"));
        Assert.Equal("http://192.168.1.23:18766/", RobotTaskHttpServer.ToListenerPrefix("http://192.168.1.23:18766/"));
    }

    [Fact]
    public void TrySelectPreferredLanIPv4Address_PrefersPhysicalLanOverVirtualAndTunnelAdapters()
    {
        NetworkAddressCandidate[] candidates =
        [
            new(IPAddress.Parse("127.0.0.1"), NetworkInterfaceType.Loopback, "Loopback", "Software Loopback Interface 1", false),
            new(IPAddress.Parse("169.254.10.20"), NetworkInterfaceType.Ethernet, "Ethernet", "Realtek PCIe GbE", false),
            new(IPAddress.Parse("198.18.0.1"), (NetworkInterfaceType)53, "FlClash", "Meta Tunnel", true),
            new(IPAddress.Parse("100.66.133.93"), (NetworkInterfaceType)53, "Tailscale", "Tailscale Tunnel", false),
            new(IPAddress.Parse("172.28.64.1"), NetworkInterfaceType.Ethernet, "vEthernet (WSL)", "Hyper-V Virtual Ethernet Adapter", false),
            new(IPAddress.Parse("192.168.5.3"), NetworkInterfaceType.Wireless80211, "WLAN", "Realtek WiFi 6 Adapter", true)
        ];

        Assert.True(RobotTaskConstants.TrySelectPreferredLanIPv4Address(candidates, out var selectedIp));
        Assert.Equal("192.168.5.3", selectedIp);
    }

    [Fact]
    public void TrySelectPreferredLanIPv4Address_ReturnsFalseWhenOnlyLoopbackLinkLocalOrFakeIpExist()
    {
        NetworkAddressCandidate[] candidates =
        [
            new(IPAddress.Parse("127.0.0.1"), NetworkInterfaceType.Loopback, "Loopback", "Loopback", false),
            new(IPAddress.Parse("169.254.1.2"), NetworkInterfaceType.Ethernet, "Ethernet", "Realtek", false),
            new(IPAddress.Parse("198.18.0.1"), (NetworkInterfaceType)53, "FlClash", "Meta Tunnel", true),
            new(IPAddress.Parse("0.0.0.0"), NetworkInterfaceType.Ethernet, "Zero", "Zero", false)
        ];

        Assert.False(RobotTaskConstants.TrySelectPreferredLanIPv4Address(candidates, out var selectedIp));
        Assert.Equal(string.Empty, selectedIp);
    }

    [Fact]
    public void GeneratedAndEightCharAccessTokens_AreAcceptedAndDistinct()
    {
        var eightCharHeader = RobotTaskHttpServer.GetAuthorization("BTBTD-12");
        Assert.Equal("Bearer BTBTD-12", Encoding.UTF8.GetString(eightCharHeader));

        var tokens = Enumerable.Range(0, 8)
            .Select(_ => RobotTaskConstants.GenerateDefaultAccessToken())
            .ToArray();

        Assert.All(tokens, token =>
        {
            Assert.StartsWith("BTBTD-", token, StringComparison.Ordinal);
            Assert.True(token.Length >= RobotTaskConstants.MinAccessTokenLength);
            Assert.Equal($"Bearer {token}", Encoding.UTF8.GetString(RobotTaskHttpServer.GetAuthorization(token)));
        });
        Assert.True(tokens.Distinct(StringComparer.Ordinal).Count() > 1);
    }

    [Fact]
    public async Task TaskEndpoints_SearchPreflightSaveAndRejectBeforeAcceptance()
    {
        using var root = new RobotScriptActionTests.TemporaryLibrary();
        var file = Path.Combine(root.Path, "farm.btd");
        ScriptDocumentService.Instance.Save(file, new ScriptDocument());
        var script = root.Library.ImportScript(file);
        var card = new AutoTaskConfig { Key = "loopstage" };
        AutoTaskRequest? prepared = null;
        var configuration = new RobotTaskConfiguration(root.Library,
            (key, _) => Task.FromResult(key == "loopstage" ? card : new AutoTaskConfig { Key = key }),
            (value, _) => { card = value; return Task.CompletedTask; },
            value => new AutoTaskRequest
            {
                Kind = AutoTaskKind.LoopStage,
                VariantKey = value.ScriptId,
                LoopStageRunMode = Enum.TryParse<LoopStageRunMode>(value.SelectedLoopStageModeOption?.Code, out var mode)
                    ? mode : LoopStageRunMode.Standard,
                StageTarget = new() { Map = GameMapType.MonkeyMeadow, Difficulty = StageDifficulty.Medium, Mode = StageMode.Standard },
                RequiredScriptSlotIds = ["goldballoon/MonkeyMeadow"]
            },
            (request, _) => { prepared = request; return Task.CompletedTask; });
        var coordinator = new RobotTaskCoordinator(new RobotActionRegistry([new PreparedTaskProbe(), new RobotScriptAction(root.Library)]), [],
            new StaticGameUiStateService(), GameCaptureService.Instance,
            ScriptInputSimulationService.Instance, CoordinateTransformService.Instance);
        var runtime = new RobotTaskRuntime(coordinator, new RobotTaskHttpServer(coordinator, root.Library),
            new GameControlLeaseCoordinator(), () => { });
        var token = RobotTaskConstants.GenerateDefaultAccessToken();
        var url = $"http://127.0.0.1:{ReservePort()}/";
        await runtime.StartAsync(new RobotTaskRuntimeOptions { ListenUrl = url, AccessToken = token, Configuration = configuration });
        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(url + "api/robot-task/") };
            const string config = "tasks/loopstage/config";
            const string validate = "tasks/loopstage/validate";
            const string bindings = "tasks/goldballoon/bindings";
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PutAsJsonAsync(config, new { })).StatusCode);
            client.DefaultRequestHeaders.Authorization = new("Bearer", token);
            Assert.Contains("maxRuns", await client.GetStringAsync("tasks/loopstage"));
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("tasks/robot")).StatusCode);
            Assert.Contains(script.ScriptId, await client.GetStringAsync("scripts"));
            var found = await client.GetFromJsonAsync<JsonElement>(
                "scripts?q=FARM&map=monkeymeadow&hero=Quincy&mode=Standard&difficulty=Medium&taskKey=loopstage&pageSize=1");
            Assert.Equal(1, found.GetProperty("total").GetInt32());
            Assert.Equal(script.ScriptId, found.GetProperty("scripts")[0].GetProperty("scriptId").GetString());
            Assert.DoesNotContain(script.ScriptId, await client.GetStringAsync("scripts?page=2&pageSize=1"));
            Assert.Contains("MonkeyMeadow", await client.GetStringAsync("scripts/filters"));
            Assert.Contains("stepCount", await client.GetStringAsync("scripts/" + script.ScriptId));
            Assert.Contains("cooperative", await client.GetStringAsync("actions"));
            foreach (var mode in new[] { "unsupported", "cooperative" })
            {
                var invalid = await client.PostAsJsonAsync("actions/run_script/start", new
                {
                    parameters = new { scriptId = script.ScriptId, executionMode = mode, planRevision = "stale" }
                });
                Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
                Assert.Contains("InvalidParameter", await invalid.Content.ReadAsStringAsync());
            }
            var planPath = $"scripts/{script.ScriptId}/deployment-plan";
            var plan = await client.GetFromJsonAsync<JsonElement>(planPath);
            Assert.Equal(1, plan.GetProperty("schemaVersion").GetInt32());
            Assert.Equal(1920, plan.GetProperty("referenceWidth").GetInt32());
            Assert.Equal(64, plan.GetProperty("planRevision").GetString()?.Length);
            Assert.Equal(0, plan.GetProperty("steps").GetArrayLength());
            Assert.DoesNotContain(root.Path, plan.ToString());
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("scripts/unknown/deployment-plan")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("scripts/unknown/deployment-preview", null)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync("deployment-preview")).StatusCode);
            Assert.Null(runtime.CurrentStatus.CurrentOperation);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("scripts/unknown")).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("scripts?pageSize=0")).StatusCode);
            var rejected = await client.PostAsJsonAsync("actions/run_auto_task/start", new { parameters = new { taskKey = "loopstage" } });
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            Assert.Contains("scriptId", await rejected.Content.ReadAsStringAsync());
            Assert.Null(runtime.CurrentStatus.CurrentOperation);
            var options = new { script.ScriptId, maxRuns = 3 };
            (await client.PostAsJsonAsync(validate, options)).EnsureSuccessStatusCode();
            Assert.Equal(3, prepared?.MaxRuns);
            Assert.Equal(script.ScriptId, prepared?.VariantKey);
            Assert.Empty(card.ScriptId);
            var start = await client.PostAsJsonAsync("actions/run_auto_task/start",
                new { parameters = new { taskKey = "loopstage", options } });
            Assert.Equal(HttpStatusCode.Accepted, start.StatusCode);
            var id = (await start.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("operationId").GetString();
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (runtime.CurrentStatus.CurrentOperation is not null)
                await Task.Delay(10, deadline.Token);
            var terminal = await client.GetFromJsonAsync<JsonElement>("operations/" + id);
            Assert.Equal("Completed", terminal.GetProperty("status").GetString());
            Assert.Equal(3, terminal.GetProperty("data").GetProperty("maxRuns").GetInt32());
            Assert.Empty(card.ScriptId);
            (await client.PostAsJsonAsync("tasks/race/validate", new { script.ScriptId, allowPaidRetry = true }))
                .EnsureSuccessStatusCode();
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(validate,
                new { script.ScriptId, runMode = "FreeplayUntilRound" })).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(config, options)).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(validate, new { scriptId = file })).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("tasks/race/validate", new { script.ScriptId })).StatusCode);
            (await client.PutAsJsonAsync(config, new { script.ScriptId })).EnsureSuccessStatusCode();
            Assert.Contains(script.ScriptId, await client.GetStringAsync(config));
            (await client.PostAsJsonAsync(validate, new { })).EnsureSuccessStatusCode();
            Assert.Equal(0, prepared?.MaxRuns);
            var patch = new Dictionary<string, string?> { ["goldballoon/MonkeyMeadow"] = script.ScriptId };
            (await client.PostAsJsonAsync("tasks/goldballoon/validate", new { bindings = patch })).EnsureSuccessStatusCode();
            Assert.Equal(script.StoredFilePath, prepared?.BoundScriptPaths?["goldballoon/MonkeyMeadow"]);
            Assert.DoesNotContain(script.ScriptId, await client.GetStringAsync(bindings));
            (await client.PutAsJsonAsync(bindings, patch)).EnsureSuccessStatusCode();
            Assert.Contains(script.ScriptId, await client.GetStringAsync(bindings));
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("tasks/monkeyxp/bindings", patch)).StatusCode);
            patch["goldballoon/MonkeyMeadow"] = null;
            (await client.PutAsJsonAsync(bindings, patch)).EnsureSuccessStatusCode();
            Assert.DoesNotContain(script.ScriptId, await client.GetStringAsync(bindings));
        }
        finally
        {
            await runtime.StopAsync();
        }
    }

    [Fact]
    public async Task AuthenticatedStartAndCancel_TracksUntilCleanupWithoutStoppingListener()
    {
        var action = new DelayedCancellationRobotAction();
        var coordinator = new RobotTaskCoordinator(new RobotActionRegistry([action]), [],
            new StaticGameUiStateService(), GameCaptureService.Instance,
            ScriptInputSimulationService.Instance, CoordinateTransformService.Instance);
        var token = RobotTaskConstants.GenerateDefaultAccessToken();
        var runtime = new RobotTaskRuntime(coordinator, new RobotTaskHttpServer(coordinator),
            new GameControlLeaseCoordinator(), () => { });
        var url = $"http://127.0.0.1:{ReservePort()}/";
        await runtime.StartAsync(new RobotTaskRuntimeOptions
        {
            ListenUrl = url,
            AccessToken = token
        });
        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(url + "api/robot-task/"), Timeout = TimeSpan.FromSeconds(5) };
            const string start = "actions/blocking-runtime/start";
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("events")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("status")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("screenshot")).StatusCode);
            client.DefaultRequestHeaders.Authorization = new("Bearer", "BTBTD-WRONG1");
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync(start, null)).StatusCode);
            client.DefaultRequestHeaders.Authorization = new("Bearer", token);
            using var game = JsonDocument.Parse(await client.GetStringAsync("game"));
            using var stream = await client.GetStreamAsync("events");
            using var reader = new StreamReader(stream);
            Assert.Equal(": ready", await reader.ReadLineAsync());
            Assert.Equal("", await reader.ReadLineAsync());
            Assert.StartsWith("data: {\"kind\":\"capture\"", await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(3)));
            Assert.Equal("InLevel", game.RootElement.GetProperty("uiState").GetString());
            Assert.Equal(JsonValueKind.Array, game.RootElement.GetProperty("controls").ValueKind);
            Assert.False(game.RootElement.GetProperty("isFresh").GetBoolean());
            using var missing = await client.GetAsync("screenshot");
            Assert.Equal(HttpStatusCode.ServiceUnavailable, missing.StatusCode);
            Assert.True(missing.Headers.CacheControl?.NoStore);
            Assert.Contains("NoFreshFrame", await missing.Content.ReadAsStringAsync());
            Assert.Contains("loopstage", await client.GetStringAsync("tasks"));
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync(start, new StringContent("{"))).StatusCode);
            using var response = await client.PostAsync(start, null);
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var path = "operations/" + json.RootElement.GetProperty("operationId").GetString();
            await action.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Contains("Running", await client.GetStringAsync(path));
            Assert.True(action.HasRobotOwner);
            Assert.Contains("Running", await client.GetStringAsync("operations/current"));
            Assert.Null(await coordinator.WithIdleRobotAsync(() => Task.FromResult<object>("unexpected"), default));
            Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync("operations/stale/cancel", null)).StatusCode);
            Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsync(path + "/cancel", null)).StatusCode);
            await action.CancellationObserved.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.True(runtime.CurrentStatus.CurrentOperation?.CancellationRequested);
            Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync(start, null)).StatusCode);
            action.AllowExit();
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            while (runtime.CurrentStatus.CurrentOperation is not null)
                await Task.Delay(10, deadline.Token);
            Assert.Contains("Cancelled", await client.GetStringAsync(path));
            Assert.Equal(RobotTaskRunState.Listening, runtime.CurrentStatus.RunState);
        }
        finally
        {
            action.AllowExit();
            await runtime.StopAsync();
        }
    }

    [Fact]
    public async Task RestartWithDifferentAccessToken_UsesUpdatedToken()
    {
        var coordinator = new RobotTaskCoordinator(
            new RobotActionRegistry([]),
            [],
            new StaticGameUiStateService(),
            GameCaptureService.Instance,
            ScriptInputSimulationService.Instance,
            CoordinateTransformService.Instance);
        var runtime = new RobotTaskRuntime(
            coordinator,
            new RobotTaskHttpServer(coordinator),
            new GameControlLeaseCoordinator(),
            () => { });
        var listenUrl = $"http://127.0.0.1:{ReservePort()}/";

        await runtime.StartAsync(new RobotTaskRuntimeOptions
        {
            ListenUrl = listenUrl,
            AccessToken = "BTBTD-FIRST1",
            UiAutomationPollIntervalMs = 5000
        });
        await runtime.StopAsync();

        await runtime.StartAsync(new RobotTaskRuntimeOptions
        {
            ListenUrl = listenUrl,
            AccessToken = "BTBTD-SECOND",
            UiAutomationPollIntervalMs = 5000
        });
        try
        {
            using var client = new HttpClient
            {
                BaseAddress = new Uri(listenUrl),
                Timeout = TimeSpan.FromSeconds(2)
            };
            client.DefaultRequestHeaders.Authorization = new("Bearer", "BTBTD-FIRST1");
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("api/robot-task/status")).StatusCode);

            client.DefaultRequestHeaders.Authorization = new("Bearer", "BTBTD-SECOND");
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("api/robot-task/status")).StatusCode);
        }
        finally
        {
            await runtime.StopAsync();
        }
    }

    [Fact]
    public async Task CallerCancellationAfterStart_DoesNotHalfStopRuntime()
    {
        var coordinator = new RobotTaskCoordinator(
            new RobotActionRegistry([]),
            [],
            new StaticGameUiStateService(),
            GameCaptureService.Instance,
            ScriptInputSimulationService.Instance,
            CoordinateTransformService.Instance);
        var leaseCoordinator = new GameControlLeaseCoordinator();
        var listenUrl = $"http://127.0.0.1:{ReservePort()}/";
        var runtime = new RobotTaskRuntime(
            coordinator,
            new RobotTaskHttpServer(coordinator),
            leaseCoordinator,
            () => { });
        using var cancellationSource = new CancellationTokenSource();

        await runtime.StartAsync(new RobotTaskRuntimeOptions
        {
            ListenUrl = listenUrl,
            AccessToken = TestAccessToken,
            UiAutomationPollIntervalMs = 5000
        }, cancellationSource.Token);
        cancellationSource.Cancel();

        try
        {
            using var client = new HttpClient
            {
                BaseAddress = new Uri(listenUrl),
                Timeout = TimeSpan.FromSeconds(2)
            };
            client.DefaultRequestHeaders.Authorization = new("Bearer", TestAccessToken);
            using var firstResponse = await client.GetAsync("api/robot-task/status");
            using var secondResponse = await client.GetAsync("api/robot-task/status");

            Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);
            Assert.Equal(HttpStatusCode.OK, secondResponse.StatusCode);
            Assert.True(runtime.IsRunning);
            Assert.True(leaseCoordinator.HasActiveLease);
        }
        finally
        {
            await runtime.StopAsync();
        }

        Assert.False(leaseCoordinator.HasActiveLease);
    }

    [Fact]
    public async Task PreCancelledCallerToken_DoesNotStartRuntimeOrAcquireLease()
    {
        var coordinator = new RobotTaskCoordinator(
            new RobotActionRegistry([]),
            [],
            new StaticGameUiStateService(),
            GameCaptureService.Instance,
            ScriptInputSimulationService.Instance,
            CoordinateTransformService.Instance);
        var leaseCoordinator = new GameControlLeaseCoordinator();
        var runtime = new RobotTaskRuntime(
            coordinator,
            new RobotTaskHttpServer(coordinator),
            leaseCoordinator,
            () => { });
        using var cancellationSource = new CancellationTokenSource();
        cancellationSource.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runtime.StartAsync(
            new RobotTaskRuntimeOptions
            {
                ListenUrl = $"http://127.0.0.1:{ReservePort()}/",
                AccessToken = TestAccessToken
            },
            cancellationSource.Token));

        Assert.False(runtime.IsRunning);
        Assert.False(leaseCoordinator.HasActiveLease);
    }


    [Fact]
    public async Task StopAsync_InputReleaseFailurePoisonsLeaseWithoutLeavingItHeld()
    {
        var action = new DelayedCancellationRobotAction();
        var coordinator = new RobotTaskCoordinator(
            new RobotActionRegistry([action]),
            [],
            new StaticGameUiStateService(),
            GameCaptureService.Instance,
            ScriptInputSimulationService.Instance,
            CoordinateTransformService.Instance);
        var leaseCoordinator = new GameControlLeaseCoordinator();
        var runtime = new RobotTaskRuntime(
            coordinator,
            new RobotTaskHttpServer(coordinator),
            leaseCoordinator,
            () => throw new InvalidOperationException("release failed"));

        await runtime.StartAsync(new RobotTaskRuntimeOptions
        {
            ListenUrl = $"http://127.0.0.1:{ReservePort()}/",
            AccessToken = TestAccessToken,
            UiAutomationPollIntervalMs = 5000
        });

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => runtime.StopAsync());

        Assert.Equal("release failed", exception.Message);
        Assert.True(leaseCoordinator.IsPoisoned);
        Assert.False(leaseCoordinator.HasActiveLease);
    }

    [Fact]
    public async Task StopAsync_WaitsForHttpActionBeforeReleasingInputLease()
    {
        var action = new DelayedCancellationRobotAction();
        var coordinator = new RobotTaskCoordinator(
            new RobotActionRegistry([action]),
            [],
            new StaticGameUiStateService(),
            GameCaptureService.Instance,
            ScriptInputSimulationService.Instance,
            CoordinateTransformService.Instance);
        var leaseCoordinator = new GameControlLeaseCoordinator();
        var releaseAllKeysCallCount = 0;
        var runtime = new RobotTaskRuntime(
            coordinator,
            new RobotTaskHttpServer(coordinator),
            leaseCoordinator,
            () => Interlocked.Increment(ref releaseAllKeysCallCount));
        var listenUrl = $"http://127.0.0.1:{ReservePort()}/";
        Task? stopTask = null;

        await runtime.StartAsync(new RobotTaskRuntimeOptions
        {
            ListenUrl = listenUrl,
            AccessToken = TestAccessToken,
            UiAutomationPollIntervalMs = 5000
        });

        using var client = new HttpClient { BaseAddress = new Uri(listenUrl) };
        client.DefaultRequestHeaders.Authorization = new("Bearer", TestAccessToken);
        var requestTask = client.PostAsync(
            $"api/robot-task/actions/{action.Key}/execute",
            new StringContent("{}", Encoding.UTF8, "application/json"));

        try
        {
            await action.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
            stopTask = runtime.StopAsync();
            await action.CancellationObserved.Task.WaitAsync(TimeSpan.FromSeconds(2));

            Assert.False(stopTask.IsCompleted);
            Assert.True(leaseCoordinator.HasActiveLease);
            Assert.Equal(0, Volatile.Read(ref releaseAllKeysCallCount));

            action.AllowExit();
            await stopTask.WaitAsync(TimeSpan.FromSeconds(2));

            Assert.False(leaseCoordinator.HasActiveLease);
            Assert.Equal(1, Volatile.Read(ref releaseAllKeysCallCount));
            await ObserveRequestCompletionAsync(requestTask);
        }
        finally
        {
            action.AllowExit();
            if (stopTask is not null)
            {
                await stopTask;
            }
            else
            {
                await runtime.StopAsync();
            }
        }
    }

    private static async Task ObserveRequestCompletionAsync(Task<HttpResponseMessage> requestTask)
    {
        try
        {
            using var response = await requestTask.WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
        }
    }

    private static int ReservePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        finally
        {
            listener.Stop();
        }
    }

    // Exercise the real action precheck and HTTP lifecycle without taking control of a game.
    private sealed class PreparedTaskProbe : IRobotGameAction
    {
        private readonly RobotAutoTaskAction _action = new();
        public string Key => _action.Key;
        public RobotActionMetadata Metadata => _action.Metadata;

        public Task<RobotActionPrecheckResult> CheckAsync(RobotActionContext context, RobotActionRequest request,
            CancellationToken cancellationToken = default) => _action.CheckAsync(context, request, cancellationToken);

        public Task<RobotActionResult> ExecuteAsync(RobotActionContext context, RobotActionRequest request,
            IProgress<RobotActionProgress> progress, CancellationToken cancellationToken = default)
        {
            var task = Assert.IsType<AutoTaskRequest>(context.PreparedTask);
            return Task.FromResult(RobotActionResult.Completed("Prepared",
                new Dictionary<string, object?> { ["maxRuns"] = task.MaxRuns }));
        }
    }

    private sealed class StaticGameUiStateService : IGameUiStateService
    {
        public Task<GameUiSnapshot> CaptureSnapshotAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new GameUiSnapshot
            {
                State = GameUiStateId.InLevel,
            });
        }

        public void ResetStabilizationState()
        {
        }
    }

    private sealed class DelayedCancellationRobotAction : IRobotGameAction
    {
        private readonly TaskCompletionSource _allowExit = new(
            TaskCreationOptions.RunContinuationsAsynchronously);

        public string Key => "blocking-runtime";

        public RobotActionMetadata Metadata { get; } = new()
        {
            Key = "blocking-runtime",
            DisplayName = "Blocking runtime action",
            TimeoutMs = 10000
        };

        public bool HasRobotOwner { get; private set; }

        public TaskCompletionSource Started { get; } = new(
            TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource CancellationObserved { get; } = new(
            TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<RobotActionPrecheckResult> CheckAsync(
            RobotActionContext context,
            RobotActionRequest request,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(RobotActionPrecheckResult.Success("Ready."));
        }

        public async Task<RobotActionResult> ExecuteAsync(
            RobotActionContext context,
            RobotActionRequest request,
            IProgress<RobotActionProgress> progress,
            CancellationToken cancellationToken = default)
        {
            HasRobotOwner = GameControlLeaseContext.CurrentOwnerId is not null;
            Started.TrySetResult();
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                throw new InvalidOperationException("The Robot action unexpectedly completed.");
            }
            catch (OperationCanceledException)
            {
                CancellationObserved.TrySetResult();
                await _allowExit.Task;
                throw;
            }
        }

        public void AllowExit()
        {
            _allowExit.TrySetResult();
        }
    }
}
