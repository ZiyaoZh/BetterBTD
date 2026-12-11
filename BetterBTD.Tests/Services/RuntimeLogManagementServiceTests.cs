using System.Diagnostics;
using BetterBTD.Services.Diagnostics;

namespace BetterBTD.Tests.Services;

public sealed class RuntimeLogManagementServiceTests
{
    [Fact]
    public void GetOverview_WhenDirectoryDoesNotExist_ReturnsEmptyWithoutCreatingDirectory()
    {
        var logsRoot = Path.Combine(Path.GetTempPath(), "BetterBTD.Tests", Guid.NewGuid().ToString("N"), "Logs");
        var service = new RuntimeLogManagementService(logsRoot, _ => { });

        var overview = service.GetOverview();

        Assert.Equal(Path.GetFullPath(logsRoot), overview.RootDirectory);
        Assert.Equal(0, overview.TotalFileCount);
        Assert.Equal(0L, overview.TotalSizeBytes);
        Assert.Empty(overview.RecentEntries);
        Assert.False(Directory.Exists(logsRoot));
    }

    [Fact]
    public void GetOverview_GroupsFailureArtifactDirectoriesAndOrdersNewestFirst()
    {
        var logsRoot = CreateTemporaryDirectory();
        try
        {
            var autoTaskDir = Directory.CreateDirectory(Path.Combine(
                logsRoot, "AutoTasks", "Errors", "Primary-Session-1", "20261211", "20261211_151448_839_loopstage")).FullName;
            var autoTaskLog = Path.Combine(autoTaskDir, "task.log");
            var autoTaskImage = Path.Combine(autoTaskDir, "observation.png");
            File.WriteAllText(autoTaskLog, "task failure");
            File.WriteAllBytes(autoTaskImage, new byte[128]);
            File.SetLastWriteTime(autoTaskLog, new DateTime(2026, 12, 11, 15, 14, 48));
            File.SetLastWriteTime(autoTaskImage, new DateTime(2026, 12, 11, 15, 14, 49));

            var scriptErrorDir = Directory.CreateDirectory(Path.Combine(
                logsRoot, "ScriptExecution", "Primary-Session-1", "20261211", "Error_151000_000_abc")).FullName;
            var scriptErrorLog = Path.Combine(scriptErrorDir, "script.log");
            File.WriteAllText(scriptErrorLog, "script failure");
            File.SetLastWriteTime(scriptErrorLog, new DateTime(2026, 12, 11, 15, 10, 0));

            var scriptRunDir = Directory.CreateDirectory(Path.Combine(
                logsRoot, "ScriptExecution", "Primary-Session-1", "20261211")).FullName;
            var scriptRunLog = Path.Combine(scriptRunDir, "150500_000_myscript.log");
            File.WriteAllText(scriptRunLog, "script run log");
            File.SetLastWriteTime(scriptRunLog, new DateTime(2026, 12, 11, 15, 5, 0));

            var captureDir = Directory.CreateDirectory(Path.Combine(
                logsRoot, "Capture", "Primary-Session-1", "20261211")).FullName;
            var captureLog = Path.Combine(captureDir, "152000_000_BloonsTD6_WGC.log");
            File.WriteAllText(captureLog, "capture log");
            File.SetLastWriteTime(captureLog, new DateTime(2026, 12, 11, 15, 20, 0));

            var service = new RuntimeLogManagementService(logsRoot, _ => { });
            var overview = service.GetOverview(maxRecentEntries: 3);

            Assert.Equal(5, overview.TotalFileCount);
            Assert.True(overview.TotalSizeBytes >= 128);
            Assert.Equal(3, overview.RecentEntries.Count);

            Assert.Equal(RuntimeLogCategory.Capture, overview.RecentEntries[0].Category);
            Assert.Equal("152000_000_BloonsTD6_WGC.log", overview.RecentEntries[0].DisplayName);
            Assert.False(overview.RecentEntries[0].IsArtifactDirectory);
            Assert.False(overview.RecentEntries[0].HasObservationImage);

            Assert.Equal(RuntimeLogCategory.AutoTaskError, overview.RecentEntries[1].Category);
            Assert.Equal("20261211_151448_839_loopstage", overview.RecentEntries[1].DisplayName);
            Assert.True(overview.RecentEntries[1].IsArtifactDirectory);
            Assert.True(overview.RecentEntries[1].HasObservationImage);
            Assert.Equal(autoTaskLog, overview.RecentEntries[1].PrimaryFilePath);
            Assert.Equal(autoTaskImage, overview.RecentEntries[1].ObservationImagePath);

            Assert.Equal(RuntimeLogCategory.ScriptError, overview.RecentEntries[2].Category);
            Assert.True(overview.RecentEntries[2].IsArtifactDirectory);
            Assert.False(overview.RecentEntries[2].HasObservationImage);
        }
        finally
        {
            Directory.Delete(logsRoot, recursive: true);
        }
    }

    [Fact]
    public void ClearLogs_DeletesUnlockedFilesPrunesEmptyDirectoriesAndSkipsLockedFiles()
    {
        var logsRoot = CreateTemporaryDirectory();
        try
        {
            var removableDir = Directory.CreateDirectory(Path.Combine(logsRoot, "ScriptExecution", "Primary-Session-1", "20261211")).FullName;
            var removableLog = Path.Combine(removableDir, "old.log");
            File.WriteAllText(removableLog, "0123456789");

            var lockedDir = Directory.CreateDirectory(Path.Combine(logsRoot, "Capture", "Primary-Session-1", "20261211")).FullName;
            var lockedLog = Path.Combine(lockedDir, "active.log");

            var service = new RuntimeLogManagementService(logsRoot, _ => { });
            RuntimeLogClearResult result;
            using (new FileStream(lockedLog, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                result = service.ClearLogs();
            }

            Assert.Equal(1, result.DeletedFileCount);
            Assert.Equal(10L, result.FreedBytes);
            Assert.Equal(1, result.SkippedFileCount);
            Assert.False(File.Exists(removableLog));
            Assert.False(Directory.Exists(Path.Combine(logsRoot, "ScriptExecution")));
            Assert.True(File.Exists(lockedLog));

            var secondResult = service.ClearLogs();
            Assert.Equal(1, secondResult.DeletedFileCount);
            Assert.Equal(0, secondResult.SkippedFileCount);
            Assert.Empty(Directory.EnumerateFileSystemEntries(logsRoot));
        }
        finally
        {
            Directory.Delete(logsRoot, recursive: true);
        }
    }

    [Fact]
    public void OpenActions_LaunchExpectedShellTargetsAndHandleMissingFiles()
    {
        var logsRoot = CreateTemporaryDirectory();
        try
        {
            var started = new List<ProcessStartInfo>();
            var service = new RuntimeLogManagementService(logsRoot, started.Add);

            var artifactDir = Directory.CreateDirectory(Path.Combine(logsRoot, "AutoTasks", "Errors", "S1", "20261211", "run1")).FullName;
            var taskLog = Path.Combine(artifactDir, "task.log");
            var obsPath = Path.Combine(artifactDir, "observation.png");
            File.WriteAllText(taskLog, "err");
            File.WriteAllBytes(obsPath, [1, 2, 3]);

            var captureDir = Directory.CreateDirectory(Path.Combine(logsRoot, "Capture", "S1", "20261211")).FullName;
            var captureLog = Path.Combine(captureDir, "cap.log");
            File.WriteAllText(captureLog, "cap");

            var overview = service.GetOverview();
            var artifactEntry = overview.RecentEntries.Single(e => e.IsArtifactDirectory);
            var captureEntry = overview.RecentEntries.Single(e => !e.IsArtifactDirectory);

            service.OpenLogsRootDirectory();
            Assert.True(service.TryOpenLogFile(artifactEntry));
            Assert.True(service.TryOpenObservationImage(artifactEntry));
            Assert.True(service.TryOpenContainingFolder(artifactEntry));
            Assert.True(service.TryOpenContainingFolder(captureEntry));

            Assert.Equal(logsRoot, started[0].FileName);
            Assert.Equal(taskLog, started[1].FileName);
            Assert.Equal(obsPath, started[2].FileName);
            Assert.Equal(artifactDir, started[3].FileName);
            Assert.Equal("explorer.exe", started[4].FileName);
            Assert.Equal($"/select,\"{captureLog}\"", started[4].Arguments);

            File.Delete(captureLog);
            Assert.False(service.TryOpenLogFile(captureEntry));
            Assert.False(service.TryOpenObservationImage(captureEntry));
        }
        finally
        {
            Directory.Delete(logsRoot, recursive: true);
        }
    }

    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(512, "512 B")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(2 * 1024 * 1024, "2.0 MB")]
    public void FormatByteSize_FormatsReadableUnits(long bytes, string expected)
    {
        Assert.Equal(expected, RuntimeLogManagementService.FormatByteSize(bytes));
    }

    private static string CreateTemporaryDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "BetterBTD.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }
}
