using System.Collections.Specialized;
using System.IO;
using BetterBTD.Services.Start.Capture;
using System.Text.Json;
using BetterBTD.Core.AutoTasks.Runtime;
using BetterBTD.Core.ScriptExecution;
using BetterBTD.Core.ScriptExecution.Handlers;
using BetterBTD.Core.ScriptExecution.Runtime;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.GameElements;
using BetterBTD.Models.MyScripts;
using BetterBTD.Models.RobotControl;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Services.MyScripts;
using BetterBTD.Services.Shell.Localization;

namespace BetterBTD.Core.RobotControl;

internal sealed class RobotScriptAction(ManagedScriptLibraryService? library = null,
    ScriptExecutionRuntimeServices? runtimeServices = null) : IRobotGameAction
{
    internal static RobotControlSnapshot? BattleNotice(GameUiSnapshot snapshot)
    {
        if (snapshot.ValidUntil is not { } until || until <= DateTimeOffset.UtcNow ||
            snapshot.Vision is not { Status: "recognized", PageId: "battle" } vision)
            return null;
        var button = vision.PopupId switch
        {
            "monkey_teams_intro" or "golden_bloon_intro" or "battle_tutorial" or "hero_unlock" => "dismiss",
            "player_level_up" => "advance",
            "monkey_unlock" => "unlock",
            _ => null
        };
        if (button == null) return null;
        var clickable = vision.Controls.Select(RobotControlSnapshot.From).Where(c => c.CanClick).Take(2).ToArray();
        return clickable.Length == 1 && clickable[0].Id == button ? clickable[0] : null;
    }

    // Run inline under the script's input lease, never in the HTTP observation loop.
    internal static async Task HandleBattleNoticesAsync(IGameUiStateService service,
        Action<RobotControlSnapshot> click, CancellationToken token)
    {
        var current = await service.CaptureSnapshotAsync(token).ConfigureAwait(false);
        if (BattleNotice(current) == null) return;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(8));
        var sent = new HashSet<string>();
        var clearFrames = 0;
        try
        {
            while (true)
            {
                var next = await RobotClickControlAction.ObserveAfterClickAsync(service, current.SourceFrameSequence,
                    DateTimeOffset.UtcNow, limit.Token).ConfigureAwait(false);
                if (next.Vision is { Status: "recognized", PageId: "battle", PopupId: null } &&
                    next.ValidUntil > DateTimeOffset.UtcNow)
                {
                    if (++clearFrames >= 2) return;
                }
                else clearFrames = 0;
                if (BattleNotice(next) is { } button && next.Vision?.PopupId is { } popup &&
                    current.Vision?.PopupId == popup && BattleNotice(current)?.Bounds == button.Bounds &&
                    sent.Add(popup))
                {
                    limit.Token.ThrowIfCancellationRequested();
                    click(button);
                }
                current = next;
            }
        }
        catch (OperationCanceledException ex) when (!token.IsCancellationRequested && limit.IsCancellationRequested)
        {
            throw new TimeoutException("Battle notice did not clear safely.", ex);
        }
    }

    private ManagedScriptLibraryService Library => library ?? ManagedScriptLibraryService.Instance;

    internal sealed record ScriptInfo(string ScriptId, string Name, string Map, string Difficulty, string Mode, string Hero, string[] TaskKeys, bool Available = true);

    public string Key => Metadata.Key;

    public RobotActionMetadata Metadata { get; } = new()
    {
        Key = "run_script",
        DisplayName = "Run managed script",
        Parameters =
        [
            new() { Key = "scriptId", DisplayName = "Script ID" },
            new() { Key = "resumeTicket", DisplayName = "Single-use recovery ticket", IsRequired = false },
            new() { Key = "executionMode", Type = RobotActionParameterType.Enum, IsRequired = false,
                DisplayName = "Execution mode", AllowedValues = ["normal", "cooperative"] },
            new() { Key = "planRevision", DisplayName = "Deployment revision", IsRequired = false },
            new() { Key = "overlay", DisplayName = "Deployment overlay", Type = RobotActionParameterType.Boolean, IsRequired = false },
        ],
        AllowedUiStates = [GameUiStateId.InLevel],
        TimeoutMs = 6 * 60 * 60 * 1000
    };

    internal static bool Available(ManagedScriptAssetEntry script) =>
        !script.HasMissingFile && !script.HasMetadataIssue && IsSafeId(script.ScriptId);

    internal static bool IsXpScript(ManagedScriptAssetEntry script) =>
        script.Difficulty == StageDifficulty.Easy && script.Mode == StageMode.Standard &&
        script.Hero == HeroType.Quincy && script.Map is GameMapType.MonkeyMeadow or GameMapType.SpaPits;

    private static ScriptInfo Describe(ManagedScriptAssetEntry script)
    {
        // A race tag helps discovery, but cannot verify the current event.
        List<string> keys = ["loopstage"];
        if (script.Tags.Contains("race", StringComparer.OrdinalIgnoreCase)) keys.Add("race");
        if (IsXpScript(script)) keys.Add("monkeyxp");
        if (GameElementCatalog.Maps.Any(m => m.Type == script.Map && m.Tier == MapDifficultyTier.Beginner))
            keys.Add("goldballoon");
        if (BlackBorderTaskCatalog.GetModesForDifficulty(script.Difficulty).Contains(script.Mode))
            keys.Add("blackborder");
        return new ScriptInfo(script.ScriptId, script.DisplayName, script.Map.ToString(),
            script.Difficulty.ToString(), script.Mode.ToString(), script.Hero.ToString(), keys.ToArray());
    }

    internal static ScriptInfo[] GetScripts(ManagedScriptLibraryService library) =>
        library.GetScriptIndex().Where(Available).Select(Describe).ToArray();

    internal static DeploymentPlan? Plan(ManagedScriptLibraryService library, string id) =>
        IsSafeId(id) && library.TryGetManagedScriptFilePath(id, out var path)
            ? DeploymentPlan.Build(ScriptTaskFlowService.Instance.BuildPreview(ScriptDocumentService.Instance.Load(path))) : null;

    internal static bool? OverlayOverride(RobotActionRequest request) =>
        request.Parameters.GetValueOrDefault("overlay") switch
        {
            bool enabled => enabled,
            JsonElement { ValueKind: JsonValueKind.True or JsonValueKind.False } json => json.GetBoolean(),
            _ => null
        };

    internal static DeploymentRun? Prepare(DeploymentPlan plan, RobotActionRequest request)
    {
        var parameters = request.Parameters;
        if (parameters.Keys.Any(k => k is not ("scriptId" or "executionMode" or "planRevision" or "overlay" or "resumeTicket")))
            return null;
        string? Read(string key, string? fallback) => !parameters.TryGetValue(key, out var value) ? fallback :
            value switch
            {
                string text => text,
                JsonElement { ValueKind: JsonValueKind.String } json => json.GetString(),
                _ => null
            };
        if (parameters.TryGetValue("overlay", out var overlay) &&
            overlay is not (bool or JsonElement { ValueKind: JsonValueKind.True or JsonValueKind.False })) return null;
        var mode = Read("executionMode", "normal");
        if (Read("planRevision", mode == "normal" ? plan.PlanRevision : null) != plan.PlanRevision)
            return null;
        if (parameters.ContainsKey("resumeTicket") && (mode != "cooperative" ||
            !RobotActionParameterReader.TryGetString(parameters, "resumeTicket", out var ticket) ||
            !Guid.TryParseExact(ticket, "N", out _))) return null;
        if (mode == "normal") return new(plan, cooperative: false);
        return mode == "cooperative" && plan.CooperativeCompatible ? new(plan, cooperative: true) : null;
    }

    internal static object? Detail(ManagedScriptLibraryService library, string id)
    {
        var asset = library.GetScriptIndex().FirstOrDefault(s =>
            Available(s) && s.ScriptId.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (asset is null) return null;
        var document = ScriptDocumentService.Instance.LoadCompatible(asset.StoredFilePath).Document;
        var script = Describe(asset);
        return new
        {
            script.ScriptId, script.Name, script.Map, script.Difficulty, script.Mode, script.Hero,
            script.TaskKeys, script.Available, asset.Description, asset.Tags, document.Metadata.ScriptVersion,
            document.FormatVersion, stepCount = ScriptTaskFlowService.Instance.Build(document).Steps.Count
        };
    }

    internal static object Filters(ScriptInfo[] scripts)
    {
        var zh = LocalizationService.Instance.GetResourceMap("zh-CN");
        var en = LocalizationService.Instance.GetResourceMap("en-US");
        object Labels(IEnumerable<string> values, Func<string, string> key) =>
            values.Distinct().Order(StringComparer.Ordinal).Select(value => new
            {
                value, zh = zh.GetValueOrDefault(key(value), value), en = en.GetValueOrDefault(key(value), value)
            });
        return new
        {
            maps = Labels(scripts.Select(s => s.Map), v =>
                GameElementCatalog.Maps.FirstOrDefault(m => m.Type.ToString() == v)?.NameKey ?? v),
            heroes = Labels(scripts.Select(s => s.Hero), v =>
                GameElementCatalog.Heroes.FirstOrDefault(h => h.Type.ToString() == v)?.NameKey ?? v),
            difficulties = Labels(scripts.Select(s => s.Difficulty), v => $"GameElements.StageDifficulty.{v}"),
            modes = Labels(scripts.Select(s => s.Mode), v => $"GameElements.StageMode.{v}")
        };
    }

    internal static object Search(ScriptInfo[] items, NameValueCollection query)
    {
        if (query.Count == 0) return new { scripts = items };
        foreach (var key in query.AllKeys)
            if (key is not ("q" or "map" or "difficulty" or "mode" or "hero" or "taskKey" or "page" or "pageSize")
                || query.GetValues(key)?.Length != 1) throw new JsonException("Unknown or duplicate query field.");
        int Number(string key, int fallback, int max) => query[key] is not { } input ? fallback :
            int.TryParse(input, out var n) && n >= 1 && n <= max ? n : throw new JsonException($"Invalid {key}.");
        var page = Number("page", 1, int.MaxValue);
        var pageSize = Number("pageSize", 50, 200);
        var q = query["q"]?.Trim() ?? "";
        bool Match(string key, string value) => query[key] is not { } filter ||
            value.Equals(filter, StringComparison.OrdinalIgnoreCase);
        var results = items.Where(s => (s.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            s.ScriptId.Contains(q, StringComparison.OrdinalIgnoreCase)) && Match("map", s.Map) &&
            Match("difficulty", s.Difficulty) && Match("mode", s.Mode) && Match("hero", s.Hero) &&
            s.TaskKeys.Any(k => Match("taskKey", k))).ToArray();
        var offset = (long)(page - 1) * pageSize;
        return new
        {
            total = results.Length, page, pageSize,
            scripts = results.Skip((int)Math.Min(offset, results.Length)).Take(pageSize)
        };
    }

    private static bool IsSafeId(string id) =>
        !string.IsNullOrWhiteSpace(id) && id is not "." and not ".." &&
        id.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    internal static RobotActionPrecheckResult Resolve(
        GameUiSnapshot snapshot, RobotActionRequest request, ManagedScriptLibraryService library,
        out string id, out string filePath)
    {
        id = filePath = string.Empty;
        if (snapshot.State != GameUiStateId.InLevel || !string.IsNullOrEmpty(snapshot.Vision?.PopupId))
        {
            return RobotActionPrecheckResult.Reject(RobotActionErrorCodes.InvalidGameState,
                "An active battle without a popup is required.");
        }

        if (!request.Parameters.TryGetValue("scriptId", out var raw) ||
            raw is not (string or JsonElement { ValueKind: JsonValueKind.String }) ||
            !RobotActionParameterReader.TryGetString(request.Parameters, "scriptId", out id) ||
            !IsSafeId(id) || !library.TryGetManagedScriptFilePath(id, out filePath))
        {
            return RobotActionPrecheckResult.Reject(RobotActionErrorCodes.InvalidParameter,
                "Specify an available managed scriptId.");
        }

        return RobotActionPrecheckResult.Success();
    }

    public Task<RobotActionPrecheckResult> CheckAsync(
        RobotActionContext context, RobotActionRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var check = Resolve(context.CurrentSnapshot, request, Library, out var id, out var path);
        if (check.CanExecute && request.Parameters.Count > 1)
        {
            check = PrepareFlow(path, request, out _, out var run);
            if (run != null && RobotActionParameterReader.TryGetString(request.Parameters, "resumeTicket", out var ticket)
                && !context.Recovery.TryResume(ticket, id, run.Plan.PlanRevision, context.GameCapture.SessionId,
                    RobotGameStateSnapshot.From(context.CurrentSnapshot), null, out _))
                check = RobotActionPrecheckResult.Reject(RobotActionErrorCodes.InvalidGameState, "Recovery unavailable.");
        }
        return Task.FromResult(check);
    }

    private static RobotActionPrecheckResult PrepareFlow(string path, RobotActionRequest request,
        out ScriptTaskFlow? flow, out DeploymentRun? run)
    {
        flow = null;
        run = null;
        try
        {
            flow = ScriptTaskFlowService.Instance.LoadFromFile(path);
            run = Prepare(DeploymentPlan.Build(flow), request);
            return run != null ? RobotActionPrecheckResult.Success() :
                RobotActionPrecheckResult.Reject(RobotActionErrorCodes.InvalidParameter,
                    "Check executionMode, planRevision and deployment warnings.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
            or JsonException or ArgumentException or KeyNotFoundException or InvalidOperationException)
        {
            return RobotActionPrecheckResult.Reject(RobotActionErrorCodes.InvalidParameter, "Cannot load the managed script.");
        }
    }

    public async Task<RobotActionResult> ExecuteAsync(
        RobotActionContext context, RobotActionRequest request, IProgress<RobotActionProgress> progress,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var check = Resolve(context.CurrentSnapshot, request, Library, out var id, out var path);
        if (!check.CanExecute)
        {
            return RobotActionResult.Failed(check.Code, check.Message);
        }

        check = PrepareFlow(path, request, out var flow, out var run);
        if (flow == null || run == null) return RobotActionResult.Failed(check.Code, check.Message);
        try
        {
            foreach (var step in flow.Steps)
            {
                cancellationToken.ThrowIfCancellationRequested();
                _ = ScriptInstructionHandlerRegistry.Instance.GetRequiredHandler(step.CommandType);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
            or JsonException or ArgumentException or KeyNotFoundException or InvalidOperationException)
        {
            return RobotActionResult.Failed(RobotActionErrorCodes.InvalidParameter, "Cannot load or validate the managed script.");
        }

        var session = context.GameCapture.SessionId;
        var start = 0;
        DeploymentOverlay.ClearPreview();
        void ReportProgress(object? sender, ScriptExecutionProgressSnapshot state)
        {
            var snapshot = run.Snapshot();
            progress.Report(new RobotActionProgress
            {
                OperationId = context.OperationId,
                Action = Key,
                Data = new Dictionary<string, object?>
                {
                    ["scriptId"] = id,
                    ["deployment"] = snapshot,
                    ["stepIndex"] = state.CurrentStepIndex,
                    ["placementPhase"] = run.PlacementPhase,
                    ["runState"] = state.RunState,
                    ["completedStepCount"] = start + state.CompletedStepCount,
                    ["totalSteps"] = flow.Steps.Count,
                    ["command"] = state.CurrentCommandType,
                    ["checkpoint"] = state.CurrentCheckpoint
                },
                ProgressPercent = flow.Steps.Count == 0 ? null : 100d * (start + state.CompletedStepCount) / flow.Steps.Count,
                Message = $"{id} {state.RunState} {start + state.CompletedStepCount}/{flow.Steps.Count} {state.CurrentCommandType} {state.CurrentCheckpoint}".TrimEnd()
            });
        }

        var current = await context.GameUiState.CaptureSnapshotAsync(cancellationToken).ConfigureAwait(false);
        if (current.State != GameUiStateId.InLevel || !string.IsNullOrEmpty(current.Vision?.PopupId))
        {
            context.ObservedSnapshot = current;
            return RobotActionResult.Failed(RobotActionErrorCodes.InvalidGameState, "Battle state changed before script execution.");
        }

        if (request.Parameters.ContainsKey("resumeTicket"))
        {
            if (!RobotActionParameterReader.TryGetString(request.Parameters, "resumeTicket", out var ticket) ||
                session != context.GameCapture.SessionId ||
                !context.Recovery.TryResume(ticket, id, run.Plan.PlanRevision, session,
                    RobotGameStateSnapshot.From(current), context.OperationId, out var saved, request.RequestId) || saved == null)
                return RobotActionResult.Failed(RobotActionErrorCodes.InvalidGameState, "Recovery expired.");
            run = saved;
            start = run.Cursor;
        }
        else context.Recovery.Clear();
        var executor = ScriptTaskFlowExecutor.Instance;
        executor.ProgressChanged += ReportProgress;
        try
        {
            long nextCheck = 0;
            async Task CheckBattleNotice(CancellationToken token)
            {
                if (Environment.TickCount64 < nextCheck) return;
                nextCheck = Environment.TickCount64 + 300;
                await HandleBattleNoticesAsync(context.GameUiState, button =>
                {
                    if (context.GameCapture.SessionId != session)
                        throw new InvalidOperationException("Capture session changed.");
                    var b = button.Bounds;
                    context.InputSimulation.ClickMouseAtScriptCoordinate(b.X + b.Width / 2d, b.Y + b.Height / 2d);
                }, token).ConfigureAwait(false);
            }
            var options = new ScriptExecutionOptions
            {
                CheckBattleNotice = run.Cooperative ? CheckBattleNotice : null,
                Deployment = run, StartStepIndex = start, Overlay = OverlayOverride(request), RuntimeServices = runtimeServices,
                OnFailure = run.Cooperative ? failure => context.Recovery.Capture(context.GameCapture, session,
                    context.OperationId, id, run, failure) : null
            };
            var result = await executor.ExecuteAsync(flow, options, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            context.ObservedSnapshot = await context.GameUiState.CaptureSnapshotAsync(cancellationToken).ConfigureAwait(false);
            return ToActionResult(id, result, run, start);
        }
        finally
        {
            executor.ProgressChanged -= ReportProgress;
        }
    }

    internal static RobotActionResult ToActionResult(string id, ScriptExecutionResult result, DeploymentRun? run = null, int start = 0)
    {
        var data = new Dictionary<string, object?>
        {
            ["scriptId"] = id,
            ["executedStepCount"] = start + result.ExecutedStepCount,
            ["startStepIndex"] = start,
            ["lastCompletedStepIndex"] = Math.Max(start - 1, result.LastCompletedStepIndex),
            ["failedStepIndex"] = result.Failure?.StepIndex,
            ["commandType"] = result.Failure?.CommandType,
            ["checkpoint"] = result.Failure?.Checkpoint
        };
        if (run != null) data["deployment"] = run.Snapshot();
        if (run?.Cooperative == true && result.Status == ScriptExecutionStatus.Completed)
            data["supportsGuardedGiveCash"] = true;
        return result.Status switch
        {
            ScriptExecutionStatus.Completed => RobotActionResult.Completed("Script completed.", data),
            ScriptExecutionStatus.Cancelled => new RobotActionResult
            {
                Status = RobotActionExecutionStatus.Cancelled,
                Code = RobotActionErrorCodes.Cancelled,
                Message = "Script cancelled.",
                Data = data
            },
            _ => RobotActionResult.Failed(RobotActionErrorCodes.Failed, "Script execution failed.", data)
        };
    }
}
