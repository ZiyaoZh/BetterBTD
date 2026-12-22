using System.Security.Cryptography;
using System.Text.Json;
using BetterBTD.Models.GameElements;
using BetterBTD.Models.ScriptEditor;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Services;
using static BetterBTD.Models.ScriptEditor.ScriptCommandType;

namespace BetterBTD.Core.ScriptExecution;

internal sealed record DeploymentStep(int Index, string Command, string? BindingId,
    double? X, double? Y, string? Path, ScriptUpgradeLevelState? Before, ScriptUpgradeLevelState? After,
    string? WaitMode, int? WaitTarget, string? Ability);

internal sealed record DeploymentTower(string BindingId, int Order, string IconKey, int PlaceIndex,
    double X, double Y, int? SellIndex = null, ScriptUpgradeLevelState? FinalLevels = null);

internal sealed record DeploymentWarning(int Index, string Code, bool Blocking);

internal sealed record DeploymentPlan(string ScriptId, string PlanRevision, DeploymentTower[] Towers,
    DeploymentStep[] Steps, DeploymentWarning[] Warnings)
{
    public int SchemaVersion => 1;
    public int ReferenceWidth => 1920;
    public int ReferenceHeight => 1080;
    public bool CooperativeCompatible => !Warnings.Any(w => w.Blocking);

    internal static string Revision(ScriptTaskFlow flow) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(flow.Document)));

    internal static DeploymentPlan Build(ScriptTaskFlow flow)
    {
        var towers = new Dictionary<string, DeploymentTower>(StringComparer.OrdinalIgnoreCase);
        var steps = new List<DeploymentStep>();
        var warnings = new List<DeploymentWarning>();
        foreach (var step in flow.Steps)
        {
            var i = step.Instruction;
            var command = step.CommandType;
            void Warn(string code, bool blocking = true) => warnings.Add(new(step.Index, code, blocking));
            var coordinate = command is PlaceMonkey or ModifyMonkeyCoordinate or MouseClick or RemoveObstacle ||
                command == PlaceHeroInventory && i.RequiresAbilityCoordinate;
            if (coordinate && (i.PositionX is < 0 or >= 1920 || i.PositionY is < 0 or >= 1080))
                Warn("OutsideCanvas");

            string? id = null, path = null, wait = null, ability = null;
            int? target = null;
            ScriptUpgradeLevelState? before = null, after = null;
            switch (command)
            {
                case PlaceMonkey:
                    id = i.MonkeyBindingId;
                    var icon = ScriptEditorInstructionService.NormalizePlaceSelectionCode(i.SelectedMonkeyTower);
                    var hero = ScriptEditorInstructionService.IsHeroSelectionCode(icon);
                    if (hero) Warn("HeroRequired", false);
                    else if (string.IsNullOrWhiteSpace(i.SelectedMonkeyTower) ||
                        !Enum.TryParse<MonkeyTowerType>(icon[6..], true, out var type) || !Enum.IsDefined(type))
                        Warn("UnknownTower");
                    if (i.PlacementDetectionEnabled == false) Warn("DetectionForced", false);
                    if (string.IsNullOrWhiteSpace(id) || !towers.TryAdd(id, new(id, towers.Count + 1,
                        icon, step.Index, i.PositionX, i.PositionY, FinalLevels: hero ? null : ScriptUpgradeLevelState.Empty)))
                        Warn("InvalidPlacementBinding");
                    break;
                case UpgradeMonkey or SellMonkey or ModifyMonkeyCoordinate or SwitchMonkeyTarget or SetMonkeyAbility:
                    id = i.TargetMonkeyBindingId;
                    if (string.IsNullOrWhiteSpace(id) || !towers.TryGetValue(id, out var tower) || tower.SellIndex != null)
                    {
                        Warn("UnresolvedTarget");
                        break;
                    }
                    id = tower.BindingId;
                    if (command == UpgradeMonkey && i.UpgradeDetectionEnabled == false ||
                        command == SellMonkey && i.SellDetectionEnabled == false) Warn("DetectionForced", false);
                    if (command == SellMonkey)
                    {
                        Warn("SaleIncomeUncertain", false);
                        towers[id] = tower with { SellIndex = step.Index };
                    }
                    if (command == UpgradeMonkey && tower.FinalLevels is { } levels)
                    {
                        before = levels;
                        if (Enum.TryParse<UpgradePathType>(i.UpgradePath, true, out var route) &&
                            Enum.IsDefined(route) && i.UpgradeCount <= 5 && levels.GetLevel(route) + Math.Max(1, i.UpgradeCount) <= 5)
                        {
                            path = route.ToString();
                            after = levels.ApplyUpgrade(route, i.UpgradeCount);
                        }
                        else Warn("UnknownUpgrade");
                        towers[id] = tower with { FinalLevels = after };
                    }
                    break;
                case Wait:
                    wait = i.WaitMode;
                    target = wait switch
                    {
                        nameof(WaitModeType.Gold) => i.WaitGoldAmount,
                        nameof(WaitModeType.Round) => i.WaitRoundCount,
                        nameof(WaitModeType.Time) => i.WaitTimeMilliseconds,
                        _ => null
                    };
                    Warn("IndependentWait", !Enum.TryParse<WaitModeType>(wait, out var kind) || !Enum.IsDefined(kind));
                    break;
                case ActivateAbility:
                    ability = i.SelectedActivatedAbility;
                    Warn("GlobalAbility", !Enum.TryParse<ActivatedAbilityType>(ability, true, out var skill) || !Enum.IsDefined(skill));
                    break;
                // Independent steps use the regular handlers even after a tower binding was yielded.
                case MouseClick or RemoveObstacle or PlaceHeroInventory or FreeplayBoundary:
                case Comment or NextRound or ToggleAutoStart: break;
                default: Warn(Enum.IsDefined(command) ? "UnsafeCommand" : "UnknownCommand"); break;
            }
            steps.Add(new(step.Index, Enum.IsDefined(command) ? command.ToString() : i.CommandType, id, coordinate ? i.PositionX : null,
                coordinate ? i.PositionY : null, path, before, after, wait, target, ability));
        }
        return new(flow.Document.Metadata.ScriptId, Revision(flow), towers.Values.ToArray(),
            steps.ToArray(), warnings.ToArray());
    }
}

internal sealed record DeploymentObject(string BindingId, string Status, double? X, double? Y,
    ScriptUpgradeLevelState? ExpectedLevels, string? Reason = null, ScriptUpgradeLevelState? ObservedLevels = null);

internal sealed record DeploymentSnapshot(int SchemaVersion, string PlanRevision, string ExecutionMode,
    DeploymentStep? Current, DeploymentStep? Next, DeploymentObject[] Objects, int[] SkippedIndices)
{
    public int SuccessfulCount { get; init; }
    public int SkippedCount => SkippedIndices.Length;
    public string? SkipReason => SkippedCount > 0 ? "BindingYielded" : null;
    public int YieldedCount => Objects.Count(o => o.Status == "Yielded");
}

// One writer (the executor). Pause requests and progress callbacks may read from other threads.
internal sealed class DeploymentRun(DeploymentPlan plan, bool cooperative)
{
    private readonly Dictionary<string, DeploymentObject> _objects = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<int> _skipped = [];
    private int _cursor;
    private int _successful;
    private bool _inFlight;
    private volatile DeploymentSnapshot _published = new(plan.SchemaVersion, plan.PlanRevision,
        cooperative ? "cooperative" : "normal", plan.Steps.FirstOrDefault(),
        plan.Steps.ElementAtOrDefault(1), [], []);
    public string? PlacementPhase { get; set; }
    public DeploymentPlan Plan => plan;
    public bool Cooperative => cooperative;
    // Evidence applies only while the same tower panel is reused, never to a saved binding.
    public bool CurrentPanelUpgradeConfirmed { get; set; }
    public ScriptExecutionState State { get; private init; } = new();

    // The executor already replayed the prefix for manual starts. It is not live evidence.
    public static DeploymentRun ForOverlay(ScriptTaskFlow flow, ScriptExecutionState state, int start)
    {
        var run = new DeploymentRun(DeploymentPlan.Build(flow), cooperative: false) { State = state, _cursor = start };
        foreach (var tower in run.Plan.Towers.Where(t => t.PlaceIndex < start))
        {
            if (state.TryGetMonkeyState(tower.BindingId, out var monkey) && monkey.LastKnownCoordinate is { } p)
                run._objects[tower.BindingId] = new(tower.BindingId, "Assumed", p.X, p.Y, monkey.ExpectedUpgradeLevels);
        }
        run.Publish();
        return run;
    }

    public void Restore(ScriptTaskFlow flow, int start)
    {
        if (_inFlight || start != _cursor || plan.PlanRevision != DeploymentPlan.Revision(flow) ||
            (Cooperative && !plan.CooperativeCompatible))
            throw new InvalidOperationException("Invalid deployment checkpoint.");
        CurrentPanelUpgradeConfirmed = false;
        if (start == 0) State.SeedMonkeyStates(flow.Document.MonkeyObjects);
    }

    internal int Cursor => _cursor;
    internal bool RecheckingUpgrade { get; private set; }

    internal string? RetryKind(int failedIndex)
    {
        if (!Cooperative || failedIndex != _cursor || _cursor >= plan.Steps.Length) return null;
        var step = plan.Steps[_cursor];
        if (!_inFlight) return "BeforeInstruction";
        if (step.Command == nameof(Wait)) return "Wait";
        if (step is { Command: nameof(UpgradeMonkey), BindingId: { } id, Before: { } before, After: not null }
            && _objects.GetValueOrDefault(id)?.Status == "Placed"
            && State.TryGetMonkeyState(id, out var tower) && tower.ExpectedUpgradeLevels == before
            && tower.LastKnownCoordinate != null)
            return "VerifyUpgrade";
        return null;
    }

    internal bool PrepareRetry(int failedIndex)
    {
        var kind = RetryKind(failedIndex);
        if (kind == null) return false;
        RecheckingUpgrade = kind == "VerifyUpgrade";
        _inFlight = false;
        CurrentPanelUpgradeConfirmed = false;
        return true;
    }

    internal bool MatchesRetryLevels(ScriptUpgradeLevelState levels)
    {
        var step = plan.Steps[_cursor];
        return step.Before is { } a && step.After is { } b &&
            levels.Top >= a.Top && levels.Top <= b.Top &&
            levels.Middle >= a.Middle && levels.Middle <= b.Middle &&
            levels.Bottom >= a.Bottom && levels.Bottom <= b.Bottom;
    }

    public bool Begin()
    {
        _inFlight = true;
        return plan.Steps[_cursor].BindingId is { } id && IsYielded(id);
    }

    internal bool IsYielded(string id) => _objects.GetValueOrDefault(id)?.Status == "Yielded";

    public void Yield(string id, string reason = "PositionUnavailable")
    {
        ScriptExecutionRuntimeDiagnostics.Info(ScriptExecutionRuntimeLogCategory.Action, $"Yielding binding '{id}': {reason}.");
        CurrentPanelUpgradeConfirmed = false;
        State.RemoveMonkeyState(id);
        _objects[id] = new(id, "Yielded", null, null, null, reason);
    }

    public void Observe(string id, ScriptUpgradeLevelState levels)
    {
        if (_objects.TryGetValue(id, out var obj) && obj.ObservedLevels != levels)
        {
            _objects[id] = obj with { ObservedLevels = levels };
            Publish();
        }
    }

    public void Complete(ScriptTaskFlowStep step, bool skipped)
    {
        var id = plan.Steps[_cursor++].BindingId;
        if (skipped) _skipped.Add(step.Index);
        else if (!string.IsNullOrEmpty(id))
        {
            if (step.CommandType == SellMonkey && _objects.TryGetValue(id, out var sold))
                _objects[id] = sold with { Status = "Sold" };
            else if (State.TryGetMonkeyState(id, out var tower) && tower.LastKnownCoordinate is { } p)
            {
                var previous = _objects.GetValueOrDefault(id);
                var hero = ScriptEditorInstructionService.IsHeroSelectionCode(tower.SelectionCode);
                var status = previous?.Status ?? "Unverified";
                if (step.CommandType == PlaceMonkey)
                    status = hero || step.Instruction.PlacementDetectionEnabled != false
                        ? "Placed" : "Unverified";
                _objects[id] = new(id, status, p.X, p.Y, hero ? null : tower.ExpectedUpgradeLevels,
                    ObservedLevels: previous?.ObservedLevels);
            }
        }
        if (!skipped && (id == null || _objects.GetValueOrDefault(id)?.Status != "Yielded")) _successful++;
        RecheckingUpgrade = false;
        PlacementPhase = null;
        _inFlight = false;
        Publish();
    }

    public DeploymentSnapshot Snapshot() => _published;

    private void Publish() => _published = new(plan.SchemaVersion, plan.PlanRevision,
        Cooperative ? "cooperative" : "normal", plan.Steps.ElementAtOrDefault(_cursor),
        plan.Steps.ElementAtOrDefault(_cursor + 1), _objects.Values.ToArray(), _skipped.ToArray())
    {
        SuccessfulCount = _successful
    };
}
