using System.Diagnostics;
using System.IO;
using System.Text.Json;
using BetterBTD.Models.ChildSession;

namespace BetterBTD.Services.ChildSession;

internal sealed class ChildSessionConfigStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _configFilePath;

    public ChildSessionConfigStore()
        : this(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "BetterBTD",
            "child-session.json"))
    {
    }

    internal ChildSessionConfigStore(string configFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(configFilePath);
        _configFilePath = Path.GetFullPath(configFilePath);
    }

    public ChildSessionConfig Load()
    {
        if (!File.Exists(_configFilePath))
        {
            return new ChildSessionConfig();
        }

        try
        {
            var json = File.ReadAllText(_configFilePath);
            return JsonSerializer.Deserialize<ChildSessionConfig>(json) ?? new ChildSessionConfig();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Debug.WriteLine($"Load child session configuration failed: {ex.Message}");
            return new ChildSessionConfig();
        }
    }

    public void Save(ChildSessionConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (ChildSessionRuntimeState.IsChildSession)
        {
            return;
        }

        try
        {
            var directory = Path.GetDirectoryName(_configFilePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var json = JsonSerializer.Serialize(config, JsonOptions);
            var tempPath = _configFilePath + ".tmp";
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, _configFilePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Debug.WriteLine($"Save child session configuration failed: {ex.Message}");
        }
    }
}
