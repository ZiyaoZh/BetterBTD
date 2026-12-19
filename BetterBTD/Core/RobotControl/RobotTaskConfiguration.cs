using System.Text.Json;
using BetterBTD.Models;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.GameElements;
using BetterBTD.Models.MyScripts;
using BetterBTD.Models.ScriptEditor;
using BetterBTD.Services.MyScripts;

namespace BetterBTD.Core.RobotControl;

internal sealed class RobotTaskConfiguration(
    ManagedScriptLibraryService library,
    Func<string, CancellationToken, Task<AutoTaskConfig>> read,
    Func<AutoTaskConfig, CancellationToken, Task> save,
    Func<AutoTaskConfig, AutoTaskRequest> build,
    Func<AutoTaskRequest, CancellationToken, Task> preflight)
{
    internal sealed record Field(string Type, int? Minimum = null, int? Maximum = null,
        string[]? Values = null, bool RunOnly = false, bool Required = false);

    internal static Dictionary<string, Field> Fields(string key)
    {
        var fields = new Dictionary<string, Field> { ["operationIntervalMs"] = new("integer", 20, 60000) };
        if (key is "loopstage" or "race")
            fields["scriptId"] = new("string", Required: true);
        else
            fields["bindings"] = new("object", RunOnly: true);

        switch (key)
        {
            case "loopstage":
                fields["runMode"] = new("enum", Values: Enum.GetNames<LoopStageRunMode>());
                fields["exitAfterRound"] = new("integer", 1, int.MaxValue);
                fields["maxRuns"] = new("integer", 0, int.MaxValue, RunOnly: true);
                break;
            case "race":
                fields["targetWins"] = new("integer", 0, int.MaxValue);
                fields["allowPaidRetry"] = new("boolean", RunOnly: true, Required: true);
                break;
            case "blackborder":
                fields["category"] = new("enum", Values: BlackBorderTaskCatalog.Categories.Select(x => x.ToString()).ToArray());
                fields["map"] = new("enum", Values: ["__all__", .. GameElementCatalog.Maps.Select(m => m.Type.ToString())]);
                break;
        }
        return fields;
    }

    internal static object Describe(string key) => new
    {
        taskKey = key,
        fields = Fields(key),
        mapsByCategory = key == "blackborder" ? BlackBorderTaskCatalog.Categories.ToDictionary(
            c => c.ToString(), c => BlackBorderTaskCatalog.GetMapsByCategory(c).Select(m => m.Type.ToString())) : null,
        warnings = Warnings(key)
    };

    private static string[] Warnings(string key) => key switch
    {
        "race" => ["PaidRetry"],
        "loopstage" or "blackborder" or "goldballoon" => ["OverwriteSave"],
        _ => []
    };

    internal static Dictionary<string, object> Options(AutoTaskConfig task)
    {
        var values = new Dictionary<string, object> { ["operationIntervalMs"] = task.OperationIntervalMs };
        switch (task.Key)
        {
            case "loopstage":
                values["scriptId"] = task.ScriptId;
                values["runMode"] = task.SelectedLoopStageModeOption?.Code ?? "Standard";
                values["exitAfterRound"] = task.ExitAfterRound;
                break;
            case "race":
                values["scriptId"] = task.ScriptId;
                values["targetWins"] = task.RaceTargetWins;
                break;
            case "blackborder":
                values["category"] = task.SelectedVariantOption?.Code ?? "Beginner";
                values["map"] = task.SelectedMapOption?.Code ?? "__all__";
                break;
        }
        return values;
    }

    internal static AutoTaskConfig Merge(AutoTaskConfig source, JsonElement patch, bool saving = false)
    {
        var fields = Fields(source.Key);
        var values = Options(source);
        if (patch.ValueKind != JsonValueKind.Object) throw new JsonException("Expected an options object.");
        var seen = new HashSet<string>();
        foreach (var property in patch.EnumerateObject())
        {
            var (name, value) = (property.Name, property.Value);
            if (!seen.Add(name) || !fields.TryGetValue(name, out var field) || (saving && field.RunOnly))
                throw new JsonException($"Unexpected or duplicate option '{name}'.");
            values[name] = field.Type switch
            {
                "integer" when value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var n)
                    && n >= field.Minimum && n <= field.Maximum => n,
                "boolean" when value.ValueKind is JsonValueKind.True or JsonValueKind.False => value.GetBoolean(),
                "object" when value.ValueKind == JsonValueKind.Object => value,
                "string" when value.ValueKind == JsonValueKind.String => value.GetString()?.Trim() ?? "",
                "enum" when value.ValueKind == JsonValueKind.String &&
                    field.Values?.FirstOrDefault(v => v.Equals(value.GetString(), StringComparison.OrdinalIgnoreCase)) is { } code => code,
                _ => throw new JsonException($"Invalid value for '{name}'.")
            };
        }

        if (source.Key == "blackborder")
        {
            if (seen.Contains("category") && !seen.Contains("map") && !Equals(values["category"], source.SelectedVariantOption?.Code))
                values["map"] = "__all__";
            var category = Enum.Parse<BlackBorderMapCategory>((string)values["category"]);
            if ((string)values["map"] != "__all__" &&
                !BlackBorderTaskCatalog.GetMapsByCategory(category).Any(m => m.Type.ToString() == (string)values["map"]))
                throw new JsonException("Map does not belong to category.");
        }

        LanguageOption? Option(string name) => values.TryGetValue(name, out var code) && code is string text
            ? new LanguageOption { Code = text, DisplayName = text } : null;
        return new AutoTaskConfig
        {
            Key = source.Key,
            OperationIntervalMs = (int)values["operationIntervalMs"],
            ScriptId = (string)values.GetValueOrDefault("scriptId", ""),
            RaceTargetWins = (int)values.GetValueOrDefault("targetWins", 0),
            ExitAfterRound = (int)values.GetValueOrDefault("exitAfterRound", 102),
            SelectedVariantOption = Option("category"),
            SelectedMapOption = Option("map"),
            SelectedLoopStageModeOption = Option("runMode")
        };
    }

    internal async Task<object> ConfigAsync(string key, JsonElement? patch, CancellationToken token)
    {
        var card = await read(key, token).ConfigureAwait(false);
        if (patch is { } options)
        {
            card = Merge(card, options, saving: true);
            if (card.ScriptId.Length > 0)
                RequireScript(library.GetScriptIndex(), card.ScriptId);
            await save(card, token).ConfigureAwait(false);
        }
        return new { taskKey = key, options = Options(card) };
    }

    private static ManagedScriptAssetEntry RequireScript(IReadOnlyList<ManagedScriptAssetEntry> scripts, string id)
    {
        if (string.IsNullOrWhiteSpace(id)) throw new JsonException("scriptId is required.");
        return scripts.FirstOrDefault(s => s.ScriptId.Equals(id, StringComparison.OrdinalIgnoreCase) &&
            RobotScriptAction.Available(s)) ?? throw new JsonException("Unknown or unavailable scriptId.");
    }

    internal static AutoTaskKind BindingKind(string key) => key switch
    {
        "monkeyxp" => AutoTaskKind.MonkeyXp,
        "goldballoon" => AutoTaskKind.GoldBalloon,
        "blackborder" => AutoTaskKind.BlackBorder,
        _ => throw new JsonException("This task does not use bindings.")
    };

    internal static bool Matches(ManagedScriptSlotDefinition slot, ManagedScriptAssetEntry script) =>
        slot.StageTarget is { } target
            ? target.Map == script.Map
            : slot.Qualifiers.GetValueOrDefault("map") == script.Map.ToString() &&
              (slot.TaskKind != AutoTaskKind.MonkeyXp || RobotScriptAction.IsXpScript(script));

    internal static Dictionary<string, string?> ParseBindings(ManagedScriptLibrarySnapshot snapshot, JsonElement patch)
    {
        if (patch.ValueKind != JsonValueKind.Object) throw new JsonException("Expected bindings object.");
        var slots = snapshot.Slots.ToDictionary(s => s.Definition.SlotId, StringComparer.OrdinalIgnoreCase);
        var changes = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in patch.EnumerateObject())
        {
            var (name, value) = (property.Name, property.Value);
            if (!slots.TryGetValue(name, out var slot) || !changes.TryAdd(slot.Definition.SlotId, null))
                throw new JsonException($"Invalid or duplicate slot '{name}'.");
            if (value.ValueKind == JsonValueKind.Null) continue;
            if (value.ValueKind != JsonValueKind.String) throw new JsonException("Expected scriptId or null.");
            var script = RequireScript(snapshot.Scripts, value.GetString() ?? "");
            if (!Matches(slot.Definition, script)) throw new JsonException($"Script does not match slot '{name}'.");
            changes[slot.Definition.SlotId] = script.ScriptId;
        }
        return changes;
    }

    internal object Bindings(string key, JsonElement? patch)
    {
        var kind = BindingKind(key);
        var snapshot = library.GetTaskBindingSnapshot(kind);
        if (patch is { } changes)
        {
            library.SetTaskBindings(kind, ParseBindings(snapshot, changes));
            snapshot = library.GetTaskBindingSnapshot(kind);
        }
        return new
        {
            taskKey = key,
            slots = snapshot.Slots.Select(s => new
            {
                s.Definition.SlotId, s.Definition.StageTarget, s.Definition.Qualifiers,
                scriptId = s.BoundScriptId,
                builtIn = kind == AutoTaskKind.MonkeyXp && string.IsNullOrEmpty(s.BoundScriptId),
                available = s.BoundScript is { } script && RobotScriptAction.Available(script) && Matches(s.Definition, script)
            })
        };
    }

    internal async Task<AutoTaskRequest> PrepareAsync(string key, JsonElement options, CancellationToken token)
    {
        var card = Merge(await read(key, token).ConfigureAwait(false), options);
        token.ThrowIfCancellationRequested();
        if (key == "race" && (!options.TryGetProperty("allowPaidRetry", out var consent) || !consent.GetBoolean()))
            throw new JsonException("Race may spend monkey money. Set allowPaidRetry to true.");

        if (key is "loopstage" or "race")
        {
            var script = RequireScript(library.GetScriptIndex(), card.ScriptId);
            card.ScriptId = script.ScriptId;
            var single = build(card);
            single.ScriptName = script.DisplayName;
            single.ScriptMap = script.Map.ToString();
            if (options.TryGetProperty("maxRuns", out var max)) single.MaxRuns = max.GetInt32();
            if (single.LoopStageRunMode == LoopStageRunMode.FreeplayUntilRound &&
                ScriptDocumentService.Instance.LoadCompatible(script.StoredFilePath).Document.Instructions.Count(i =>
                    string.Equals(i.CommandType, nameof(ScriptCommandType.FreeplayBoundary), StringComparison.OrdinalIgnoreCase)) != 1)
                throw new JsonException("Freeplay requires exactly one FreeplayBoundary.");
            await preflight(single, token).ConfigureAwait(false);
            return single;
        }

        var request = build(card);
        token.ThrowIfCancellationRequested();
        var snapshot = library.GetTaskBindingSnapshot(BindingKind(key));
        var changes = options.TryGetProperty("bindings", out var patch)
            ? ParseBindings(snapshot, patch) : new Dictionary<string, string?>();
        var scope = request.RequiredScriptSlotIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var scripts = snapshot.Scripts.Where(RobotScriptAction.Available)
            .ToDictionary(s => s.ScriptId, StringComparer.OrdinalIgnoreCase);
        foreach (var slot in snapshot.Slots)
        {
            var name = slot.Definition.SlotId;
            if (key != "monkeyxp" && !scope.Contains(name))
            {
                if (changes.ContainsKey(name)) throw new JsonException($"Slot outside selected scope '{name}'.");
                continue;
            }
            var id = changes.TryGetValue(name, out var replacement) ? replacement : slot.BoundScriptId;
            if (string.IsNullOrEmpty(id)) continue;
            if (!scripts.TryGetValue(id, out var script) || !Matches(slot.Definition, script))
                throw new JsonException($"Unavailable or incompatible binding '{name}'.");
            paths[name] = script.StoredFilePath;
        }
        if (key != "monkeyxp" && paths.Count == 0) throw new JsonException("No bindings for selected scope.");
        request.BoundScriptPaths = paths;
        await preflight(request, token).ConfigureAwait(false);
        return request;
    }

    internal async Task<object> ValidateAsync(string key, JsonElement options, CancellationToken token)
    {
        var request = await PrepareAsync(key, options, token).ConfigureAwait(false);
        return new
        {
            valid = true, taskKey = key, warnings = Warnings(key),
            missingSlots = request.RequiredScriptSlotIds.Where(id => request.BoundScriptPaths?.ContainsKey(id) != true)
        };
    }
}
