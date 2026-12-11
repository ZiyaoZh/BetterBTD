using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using BetterBTD.Helpers;

namespace BetterBTD.Services.Diagnostics;

public enum RuntimeLogCategory
{
    AutoTaskError,
    ScriptError,
    ScriptExecution,
    Capture,
    Other
}

public sealed class RuntimeLogEntry
{
    public required RuntimeLogCategory Category { get; init; }

    public required string DisplayName { get; init; }

    public required string PrimaryFilePath { get; init; }

    public required string DirectoryPath { get; init; }

    public string? ObservationImagePath { get; init; }

    public bool HasObservationImage => !string.IsNullOrWhiteSpace(ObservationImagePath);

    public bool IsArtifactDirectory { get; init; }

    public required DateTimeOffset Timestamp { get; init; }

    public required long SizeBytes { get; init; }
}

public sealed class RuntimeLogOverview
{
    public required string RootDirectory { get; init; }

    public int TotalFileCount { get; init; }

    public long TotalSizeBytes { get; init; }

    public IReadOnlyList<RuntimeLogEntry> RecentEntries { get; init; } = [];
}

public sealed class RuntimeLogClearResult
{
    public int DeletedFileCount { get; init; }

    public long FreedBytes { get; init; }

    public int SkippedFileCount { get; init; }
}

public sealed class RuntimeLogManagementService
{
    private static readonly Lazy<RuntimeLogManagementService> InstanceHolder =
        new(() => new RuntimeLogManagementService());

    private static readonly EnumerationOptions SafeRecursiveEnumeration = new()
    {
        IgnoreInaccessible = true,
        RecurseSubdirectories = true,
        ReturnSpecialDirectories = false
    };

    private readonly string _logsRootDirectory;
    private readonly Action<ProcessStartInfo> _processStarter;

    private RuntimeLogManagementService()
        : this(UserDataPathHelper.GetUserDataPath("Logs"))
    {
    }

    internal RuntimeLogManagementService(
        string logsRootDirectory,
        Action<ProcessStartInfo>? processStarter = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logsRootDirectory);
        _logsRootDirectory = Path.GetFullPath(logsRootDirectory);
        _processStarter = processStarter ?? StartProcess;
    }

    public static RuntimeLogManagementService Instance => InstanceHolder.Value;

    public string LogsRootDirectory => _logsRootDirectory;

    public RuntimeLogOverview GetOverview(int maxRecentEntries = 20)
    {
        if (!Directory.Exists(_logsRootDirectory))
        {
            return new RuntimeLogOverview
            {
                RootDirectory = _logsRootDirectory,
                TotalFileCount = 0,
                TotalSizeBytes = 0,
                RecentEntries = []
            };
        }

        var filesByDirectory = new Dictionary<string, List<FileMetadata>>(StringComparer.OrdinalIgnoreCase);
        var totalFileCount = 0;
        var totalSizeBytes = 0L;

        try
        {
            foreach (var filePath in Directory.EnumerateFiles(_logsRootDirectory, "*", SafeRecursiveEnumeration))
            {
                if (!TryReadFileMetadata(filePath, out var metadata))
                {
                    continue;
                }

                totalFileCount++;
                totalSizeBytes += metadata.Length;

                var directoryPath = Path.GetDirectoryName(filePath) ?? _logsRootDirectory;
                if (!filesByDirectory.TryGetValue(directoryPath, out var directoryFiles))
                {
                    directoryFiles = [];
                    filesByDirectory[directoryPath] = directoryFiles;
                }

                directoryFiles.Add(metadata);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"Failed to enumerate runtime logs: {ex.Message}");
        }

        var entries = new List<RuntimeLogEntry>();
        foreach (var (directoryPath, files) in filesByDirectory)
        {
            var taskLog = files.FirstOrDefault(file =>
                string.Equals(file.FileName, "task.log", StringComparison.OrdinalIgnoreCase));
            var scriptLog = files.FirstOrDefault(file =>
                string.Equals(file.FileName, "script.log", StringComparison.OrdinalIgnoreCase));

            if (taskLog is not null || scriptLog is not null)
            {
                var primaryFile = taskLog ?? scriptLog!;
                var observationImage = files.FirstOrDefault(file =>
                    string.Equals(file.FileName, "observation.png", StringComparison.OrdinalIgnoreCase));
                var directoryName = Path.GetFileName(directoryPath);
                entries.Add(new RuntimeLogEntry
                {
                    Category = taskLog is not null
                        ? RuntimeLogCategory.AutoTaskError
                        : RuntimeLogCategory.ScriptError,
                    DisplayName = string.IsNullOrWhiteSpace(directoryName) ? primaryFile.FileName : directoryName,
                    PrimaryFilePath = primaryFile.FullPath,
                    DirectoryPath = directoryPath,
                    ObservationImagePath = observationImage?.FullPath,
                    IsArtifactDirectory = true,
                    Timestamp = files.Max(file => file.LastWriteTime),
                    SizeBytes = files.Sum(file => file.Length)
                });
                continue;
            }

            foreach (var file in files)
            {
                if (!string.Equals(Path.GetExtension(file.FileName), ".log", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                entries.Add(new RuntimeLogEntry
                {
                    Category = ResolveCategory(file.FullPath),
                    DisplayName = file.FileName,
                    PrimaryFilePath = file.FullPath,
                    DirectoryPath = directoryPath,
                    ObservationImagePath = null,
                    IsArtifactDirectory = false,
                    Timestamp = file.LastWriteTime,
                    SizeBytes = file.Length
                });
            }
        }

        var limit = Math.Max(0, maxRecentEntries);
        var recentEntries = entries
            .OrderByDescending(entry => entry.Timestamp)
            .ThenByDescending(entry => entry.DisplayName, StringComparer.OrdinalIgnoreCase)
            .Take(limit)
            .ToArray();

        return new RuntimeLogOverview
        {
            RootDirectory = _logsRootDirectory,
            TotalFileCount = totalFileCount,
            TotalSizeBytes = totalSizeBytes,
            RecentEntries = recentEntries
        };
    }

    public RuntimeLogClearResult ClearLogs()
    {
        if (!Directory.Exists(_logsRootDirectory))
        {
            return new RuntimeLogClearResult();
        }

        var deletedFileCount = 0;
        var freedBytes = 0L;
        var skippedFileCount = 0;

        List<string> files;
        try
        {
            files = Directory.EnumerateFiles(_logsRootDirectory, "*", SafeRecursiveEnumeration).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"Failed to enumerate runtime logs for cleanup: {ex.Message}");
            return new RuntimeLogClearResult();
        }

        foreach (var filePath in files)
        {
            var sizeBytes = TryGetFileLength(filePath);
            try
            {
                File.Delete(filePath);
                deletedFileCount++;
                freedBytes += sizeBytes;
            }
            catch (FileNotFoundException)
            {
                // Already removed externally.
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                skippedFileCount++;
                Debug.WriteLine($"Skipped locked or inaccessible log file '{filePath}': {ex.Message}");
            }
        }

        PruneEmptyDirectories();

        return new RuntimeLogClearResult
        {
            DeletedFileCount = deletedFileCount,
            FreedBytes = freedBytes,
            SkippedFileCount = skippedFileCount
        };
    }

    public void OpenLogsRootDirectory()
    {
        Directory.CreateDirectory(_logsRootDirectory);
        _processStarter(new ProcessStartInfo(_logsRootDirectory)
        {
            UseShellExecute = true
        });
    }

    public bool TryOpenLogFile(RuntimeLogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (!File.Exists(entry.PrimaryFilePath))
        {
            return false;
        }

        _processStarter(new ProcessStartInfo(entry.PrimaryFilePath)
        {
            UseShellExecute = true
        });
        return true;
    }

    public bool TryOpenObservationImage(RuntimeLogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (string.IsNullOrWhiteSpace(entry.ObservationImagePath) ||
            !File.Exists(entry.ObservationImagePath))
        {
            return false;
        }

        _processStarter(new ProcessStartInfo(entry.ObservationImagePath)
        {
            UseShellExecute = true
        });
        return true;
    }

    public bool TryOpenContainingFolder(RuntimeLogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.IsArtifactDirectory && Directory.Exists(entry.DirectoryPath))
        {
            _processStarter(new ProcessStartInfo(entry.DirectoryPath)
            {
                UseShellExecute = true
            });
            return true;
        }

        if (File.Exists(entry.PrimaryFilePath))
        {
            _processStarter(new ProcessStartInfo("explorer.exe", $"/select,\"{entry.PrimaryFilePath}\"")
            {
                UseShellExecute = true
            });
            return true;
        }

        if (Directory.Exists(entry.DirectoryPath))
        {
            _processStarter(new ProcessStartInfo(entry.DirectoryPath)
            {
                UseShellExecute = true
            });
            return true;
        }

        return false;
    }

    public static string FormatByteSize(long bytes)
    {
        var normalized = Math.Max(0L, bytes);
        if (normalized < 1024)
        {
            return $"{normalized.ToString(CultureInfo.InvariantCulture)} B";
        }

        if (normalized < 1024L * 1024L)
        {
            return $"{(normalized / 1024d).ToString("F1", CultureInfo.InvariantCulture)} KB";
        }

        if (normalized < 1024L * 1024L * 1024L)
        {
            return $"{(normalized / (1024d * 1024d)).ToString("F1", CultureInfo.InvariantCulture)} MB";
        }

        return $"{(normalized / (1024d * 1024d * 1024d)).ToString("F2", CultureInfo.InvariantCulture)} GB";
    }

    private RuntimeLogCategory ResolveCategory(string filePath)
    {
        var relativePath = Path.GetRelativePath(_logsRootDirectory, filePath);
        var separatorIndex = relativePath.IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]);
        var topSegment = separatorIndex >= 0 ? relativePath[..separatorIndex] : string.Empty;

        if (string.Equals(topSegment, "AutoTasks", StringComparison.OrdinalIgnoreCase))
        {
            return RuntimeLogCategory.AutoTaskError;
        }

        if (string.Equals(topSegment, "ScriptExecution", StringComparison.OrdinalIgnoreCase))
        {
            return RuntimeLogCategory.ScriptExecution;
        }

        if (string.Equals(topSegment, "Capture", StringComparison.OrdinalIgnoreCase))
        {
            return RuntimeLogCategory.Capture;
        }

        return RuntimeLogCategory.Other;
    }

    private void PruneEmptyDirectories()
    {
        List<string> directories;
        try
        {
            directories = Directory
                .EnumerateDirectories(_logsRootDirectory, "*", SafeRecursiveEnumeration)
                .OrderByDescending(path => path.Length)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"Failed to enumerate log directories for pruning: {ex.Message}");
            return;
        }

        foreach (var directory in directories)
        {
            try
            {
                if (!Directory.EnumerateFileSystemEntries(directory).Any())
                {
                    Directory.Delete(directory, recursive: false);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Keep directories that still contain active files or cannot be removed.
            }
        }
    }

    private static bool TryReadFileMetadata(string filePath, [NotNullWhen(true)] out FileMetadata? metadata)
    {
        try
        {
            var info = new FileInfo(filePath);
            if (!info.Exists)
            {
                metadata = null;
                return false;
            }

            metadata = new FileMetadata(
                info.FullName,
                info.Name,
                info.Length,
                new DateTimeOffset(info.LastWriteTime));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            metadata = null;
            return false;
        }
    }

    private static long TryGetFileLength(string filePath)
    {
        try
        {
            var info = new FileInfo(filePath);
            return info.Exists ? info.Length : 0L;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0L;
        }
    }

    private static void StartProcess(ProcessStartInfo startInfo)
    {
        Process.Start(startInfo)?.Dispose();
    }

    private sealed record FileMetadata(
        string FullPath,
        string FileName,
        long Length,
        DateTimeOffset LastWriteTime);
}
