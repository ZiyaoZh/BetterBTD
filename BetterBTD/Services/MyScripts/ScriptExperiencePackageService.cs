using System.IO;
using System.IO.Compression;
using System.Text.Json;
using BetterBTD.Core.ScriptExecution;
using BetterBTD.Models.MyScripts;
using BetterBTD.Models.ScriptEditor;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Services.ChildSession;

namespace BetterBTD.Services.MyScripts;

public sealed class ExperienceImportResult
{
    public int Imported { get; internal set; }
    public int Kept { get; internal set; }
    public int Missing { get; internal set; }
    public int Mismatched { get; internal set; }
    public int Expired { get; internal set; }
    public int Invalid { get; internal set; }
}

internal sealed class ScriptExperiencePackageService(ManagedScriptLibraryService library, ScriptExperienceStore store)
{
    private const string Manifest = "experience/manifest.json";
    private const string Scripts = "scripts/manifest.json";
    private const int ItemLimit = 10000;
    private const int EntryLimit = 8 * 1024 * 1024;
    private const long PackageLimit = 256L * 1024 * 1024;
    private sealed record ScriptItem(string ScriptId, string DisplayName);
    private sealed record ScriptList(int Version, List<ScriptItem> Scripts);
    private sealed record Snapshot(List<string> ScriptIds, string Fingerprint, DateTimeOffset UpdatedUtc);
    private sealed record SnapshotList(int Version, List<Snapshot> Entries);

    internal static bool HasExperience(string file)
    {
        using var archive = ZipFile.OpenRead(file);
        return archive.GetEntry(Manifest) is not null;
    }

    internal int Export(string file, IReadOnlyCollection<string> ids, bool includeScripts)
    {
        var selected = ids.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var scripts = library.GetSnapshot().Scripts.Where(s => selected.Contains(s.ScriptId)).ToList();
        if (scripts.Count == 0 || scripts.Count != selected.Count) throw new InvalidDataException("Missing script.");

        var temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            int count;
            using (var archive = ZipFile.Open(temporary, ZipArchiveMode.Create))
            {
                if (includeScripts)
                {
                    if (scripts.Count > ItemLimit) throw new InvalidDataException("Too many scripts.");
                    long remaining = PackageLimit;
                    var items = new List<ScriptItem>();
                    foreach (var script in scripts)
                    {
                        var length = new FileInfo(script.StoredFilePath).Length;
                        if (script.HasMetadataIssue || length is <= 0 or > EntryLimit || (remaining -= length) < 0)
                            throw new InvalidDataException($"Invalid or oversized script '{script.DisplayName}'.");
                        archive.CreateEntryFromFile(script.StoredFilePath, $"scripts/{items.Count}.btd");
                        items.Add(new(script.ScriptId, script.DisplayName));
                    }
                    Write(archive, Scripts, new ScriptList(1, items));
                }
                count = WriteExperience(archive, scripts);
            }
            if (count > 0 || includeScripts) File.Move(temporary, file, overwrite: true);
            return count;
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    internal int WriteExperience(ZipArchive archive, IEnumerable<ManagedScriptAssetEntry> scripts)
    {
        long remaining = PackageLimit;
        var entries = new Dictionary<string, Snapshot>();
        foreach (var script in scripts)
        {
            var flow = TryLoad(script);
            if (flow is null) continue;
            var path = store.GetPath(flow);
            var fingerprint = Path.GetFileNameWithoutExtension(path);
            if (entries.TryGetValue(fingerprint, out var existing))
            {
                existing.ScriptIds.Add(script.ScriptId);
                continue;
            }
            var data = store.ReadSnapshot(path, out var updated);
            if (data is null || !MatchesSteps(data, flow)) continue;
            if (entries.Count >= ItemLimit || (remaining -= Write(archive, $"experience/{fingerprint}.json", data)) < 0)
                throw new InvalidDataException("Experience package too large.");
            entries.Add(fingerprint, new([script.ScriptId], fingerprint, updated));
        }
        if (entries.Count > 0) Write(archive, Manifest, new SnapshotList(1, [.. entries.Values]));
        return entries.Count;
    }

    internal ExperienceImportResult Import(string file, bool includeScripts, bool overwrite)
    {
        ChildSessionRuntimeState.EnsureSharedDataWritable();
        using var archive = ZipFile.OpenRead(file);
        HashSet<string>? scope = null;
        if (includeScripts)
        {
            var list = Read<ScriptList>(GetEntry(archive, Scripts));
            if (list is not { Version: 1, Scripts.Count: > 0 and <= ItemLimit })
                throw new InvalidDataException("Invalid script list.");

            scope = new(StringComparer.OrdinalIgnoreCase);
            var temp = Directory.CreateTempSubdirectory("betterbtd-share-");
            try
            {
                long remaining = PackageLimit;
                for (var i = 0; i < list.Scripts.Count; i++)
                {
                    var item = list.Scripts[i];
                    if (item is null || string.IsNullOrWhiteSpace(item.ScriptId) ||
                        item.ScriptId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || !scope.Add(item.ScriptId))
                        throw new InvalidDataException("Invalid or duplicate script ID.");

                    var entry = GetEntry(archive, $"scripts/{i}.btd");
                    if ((remaining -= entry.Length) < 0) throw new InvalidDataException("Script package too large.");
                    var path = Path.Combine(temp.FullName, $"{i}.btd");
                    entry.ExtractToFile(path);
                    var document = ScriptDocumentService.Instance.Load(path);
                    if (!string.Equals(document.Metadata.ScriptId, item.ScriptId, StringComparison.Ordinal))
                        throw new InvalidDataException("Mismatched script ID.");
                }
                for (var i = 0; i < list.Scripts.Count; i++)
                {
                    var item = list.Scripts[i];
                    library.UpsertScript(Path.Combine(temp.FullName, $"{i}.btd"), scriptId: item.ScriptId, displayName: item.DisplayName);
                }
            }
            finally
            {
                temp.Delete(recursive: true);
            }
        }
        return ReadExperience(archive, overwrite, scope) ?? (includeScripts
            ? new ExperienceImportResult() : throw new InvalidDataException("Missing experience manifest."));
    }

    internal ExperienceImportResult? ReadExperience(ZipArchive archive, bool overwrite, IEnumerable<string>? scope)
    {
        if (archive.GetEntry(Manifest) is null) return null;
        ChildSessionRuntimeState.EnsureSharedDataWritable();
        var result = new ExperienceImportResult();
        SnapshotList list;
        try
        {
            list = Read<SnapshotList>(GetEntry(archive, Manifest));
            if (list is not { Version: 1, Entries.Count: > 0 and <= ItemLimit })
                return new() { Invalid = 1 };
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException)
        {
            return new() { Invalid = 1 };
        }

        var ids = scope?.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var scripts = library.GetSnapshot().Scripts.Where(s => ids is null || ids.Contains(s.ScriptId)).ToList();
        var known = scripts.Select(s => s.ScriptId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var pending = new Dictionary<string, Snapshot>();
        foreach (var item in list.Entries)
        {
            if (item is null || item.ScriptIds is not { Count: > 0 } || item.ScriptIds.Any(string.IsNullOrWhiteSpace) ||
                item.Fingerprint is not { Length: 64 } || !item.Fingerprint.All(char.IsAsciiHexDigit) ||
                item.UpdatedUtc > DateTimeOffset.UtcNow)
                result.Invalid++;
            else if (!ScriptExperienceStore.IsFresh(item.UpdatedUtc.UtcDateTime))
                result.Expired++;
            else if (!pending.TryAdd(item.Fingerprint, item))
                result.Invalid++;
        }

        // Never use a package-supplied ID or path to locate a cache file.
        long remaining = PackageLimit;
        var preferredIds = pending.Values.SelectMany(item => item.ScriptIds).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var script in scripts.OrderByDescending(s => preferredIds.Contains(s.ScriptId)))
        {
            if (pending.Count == 0) break;
            var flow = TryLoad(script);
            if (flow is null) continue;
            var path = store.GetPath(flow);
            var fingerprint = Path.GetFileNameWithoutExtension(path);
            if (!pending.Remove(fingerprint, out var item)) continue;
            try
            {
                var name = $"experience/{fingerprint}.json";
                var entry = GetEntry(archive, name);
                if ((remaining -= entry.Length) < 0) throw new InvalidDataException("Experience package too large.");
                var data = Read<ScriptExperienceData>(entry);
                if (!ScriptExperienceStore.IsValid(data) || !MatchesSteps(data, flow)) result.Invalid++;
                else if (store.ImportSnapshot(path, data, item.UpdatedUtc.UtcDateTime, overwrite)) result.Imported++;
                else result.Kept++;
            }
            catch (Exception ex) when (ex is InvalidDataException or JsonException or IOException or UnauthorizedAccessException)
            {
                result.Invalid++;
            }
        }
        foreach (var item in pending.Values)
        {
            if (item.ScriptIds.Any(known.Contains)) result.Mismatched++;
            else result.Missing++;
        }
        return result;
    }

    private static bool MatchesSteps(ScriptExperienceData data, ScriptTaskFlow flow)
    {
        bool HasStep(int index, ScriptCommandType type) =>
            index >= 0 && index < flow.Steps.Count && flow.Steps[index].CommandType == type;

        if (data.Positions.Count == 0 && !data.Upgrades.Values.Any(samples => samples.Count > 0)) return false;
        if (data.Positions.Keys.Any(index => !HasStep(index, ScriptCommandType.PlaceMonkey))) return false;
        foreach (var key in data.Upgrades.Keys)
        {
            var parts = key.Split(':');
            if (parts.Length != 3 || !int.TryParse(parts[0], out var index) || !HasStep(index, ScriptCommandType.UpgradeMonkey) ||
                !Enum.TryParse<UpgradePathType>(parts[1], out var path) || !Enum.IsDefined(path) ||
                !int.TryParse(parts[2], out var level) || level is < 0 or > 20) return false;
        }
        return true;
    }

    private static ScriptTaskFlow? TryLoad(ManagedScriptAssetEntry script)
    {
        try
        {
            return ScriptTaskFlowService.Instance.LoadFromFile(script.StoredFilePath);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or JsonException or ScriptExecutionException)
        {
            return null;
        }
    }

    private static ZipArchiveEntry GetEntry(ZipArchive archive, string name) =>
        archive.GetEntry(name) is { Length: > 0 and <= EntryLimit } entry
            ? entry : throw new InvalidDataException($"Missing or invalid entry '{name}'.");

    private static T Read<T>(ZipArchiveEntry entry) where T : class
    {
        using var stream = entry.Open();
        return JsonSerializer.Deserialize<T>(stream) ?? throw new InvalidDataException($"Empty entry '{entry.FullName}'.");
    }

    private static int Write<T>(ZipArchive archive, string name, T value)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value);
        if (bytes.Length > EntryLimit) throw new InvalidDataException($"Entry '{name}' too large.");
        using var stream = archive.CreateEntry(name).Open();
        stream.Write(bytes);
        return bytes.Length;
    }
}
