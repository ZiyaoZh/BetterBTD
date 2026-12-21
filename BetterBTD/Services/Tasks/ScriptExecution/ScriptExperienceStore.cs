using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using BetterBTD.Core.ScriptExecution;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Services.ChildSession;

namespace BetterBTD.Services.Tasks.ScriptExecution;

internal sealed class ScriptExperienceStore(string directory)
{
    public static ScriptExperienceStore Local { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BetterBTD", "ScriptExperience"));

    internal string GetPath(ScriptTaskFlow flow) => Path.Combine(directory, Fingerprint(flow) + ".json");

    internal static string Fingerprint(ScriptTaskFlow flow)
    {
        var metadata = flow.Document.Metadata;
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new
        {
            metadata.Map, metadata.Difficulty, metadata.Mode, metadata.Hero,
            flow.Document.MonkeyObjects, flow.Steps
        });
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    internal static bool IsFresh(DateTime updated) => updated > DateTime.UtcNow.AddDays(-60) && updated <= DateTime.UtcNow;

    internal static bool IsValid(ScriptExperienceData data) =>
        data is { Version: 1, Positions: not null, Upgrades: not null } &&
        data.Upgrades.Values.All(samples => samples is { Count: <= ScriptExperienceSession.HistoryLimit } &&
            samples.All(sample => sample.LastMiss > 0 && sample.LastMiss < sample.Success));

    internal ScriptExperienceData? ReadSnapshot(string path, out DateTime updated)
    {
        updated = File.GetLastWriteTimeUtc(path);
        if (!IsFresh(updated)) return null;
        try
        {
            using var file = File.OpenRead(path);
            var data = JsonSerializer.Deserialize<ScriptExperienceData>(file);
            return data is not null && IsValid(data) &&
                (data.Positions.Count > 0 || data.Upgrades.Values.Any(samples => samples.Count > 0)) ? data : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal bool ImportSnapshot(string path, ScriptExperienceData data, DateTime updated, bool overwrite)
    {
        ChildSessionRuntimeState.EnsureSharedDataWritable();
        Directory.CreateDirectory(directory);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = File.Create(temporary))
            {
                JsonSerializer.Serialize(file, data);
            }
            File.SetLastWriteTimeUtc(temporary, updated);
            lock (_writeLock)
            {
                if (!overwrite && ReadSnapshot(path, out _) is not null) return false;
                File.Move(temporary, path, overwrite: true);
            }
            return true;
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private readonly object _writeLock = new();

    // Only project upper bounds. Cooperative handlers never receive the learning session.
    internal async Task<IReadOnlyDictionary<string, int>> LoadUpgradeBoundsAsync(ScriptTaskFlow flow, CancellationToken token)
    {
        var bounds = new Dictionary<string, int>();
        var session = await LoadAsync(GetPath(flow), ScriptExperienceMode.Apply, token).ConfigureAwait(false);
        if (session is null) return bounds;

        foreach (var (key, samples) in session.Data.Upgrades)
        {
            var recent = samples.TakeLast(5).ToArray();
            if (recent.Length < 3) continue;
            var upper = recent.Max(sample => sample.Success);
            var lowestSuccess = recent.Min(sample => sample.Success);
            if (recent.All(sample => sample.LastMiss < lowestSuccess && sample.LastMiss >= upper * 0.85))
                bounds[key] = upper;
        }
        return bounds;
    }

    public async Task<ScriptExperienceSession?> LoadAsync(string path, ScriptExperienceMode mode, CancellationToken token)
    {
        if (mode == ScriptExperienceMode.Off)
        {
            return null;
        }

        try
        {
            if (File.Exists(path) && File.GetLastWriteTimeUtc(path) > DateTime.UtcNow.AddDays(-60))
            {
                await using var file = File.OpenRead(path);
                var data = await JsonSerializer.DeserializeAsync<ScriptExperienceData>(file, cancellationToken: token).ConfigureAwait(false);
                if (data is not null && IsValid(data))
                {
                    return new ScriptExperienceSession(mode, data);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            ScriptExecutionRuntimeDiagnostics.Warning(ScriptExecutionRuntimeLogCategory.Session,
                $"Ignoring unavailable script experience: {ex.Message}");
        }

        return new ScriptExperienceSession(mode, new ScriptExperienceData());
    }

    public async Task SaveAsync(string path, ScriptExperienceSession session, CancellationToken token)
    {
        if (!session.Dirty || !ChildSessionRuntimeState.CanPersistSharedData)
        {
            return;
        }

        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(directory);
            try
            {
                await using (var file = File.Create(temporary))
                {
                    await JsonSerializer.SerializeAsync(file, session.Data, cancellationToken: token).ConfigureAwait(false);
                }

                token.ThrowIfCancellationRequested();
                lock (_writeLock)
                {
                    File.Move(temporary, path, overwrite: true);
                }
            }
            finally
            {
                File.Delete(temporary);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ScriptExecutionRuntimeDiagnostics.Warning(ScriptExecutionRuntimeLogCategory.Session,
                $"Could not save script experience: {ex.Message}");
        }
    }
}
