using BetterBTD.Models;
using BetterBTD.Services.Diagnostics;

namespace BetterBTD.Tests.Services;

public sealed class GameCaptureDiagnosticsServiceTests
{
    [Fact]
    public void StartSession_RespectsRuntimeLoggingToggleAndUnlocksFileWhenDisabled()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "BetterBTD.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var counter = 0;
        var loggingEnabled = false;
        try
        {
            using var service = new GameCaptureDiagnosticsService(
                () => loggingEnabled,
                subscribeToConfiguration: false,
                logFilePathFactory: session => Path.Combine(tempDir, $"{Interlocked.Increment(ref counter)}_{session}.log"));

            var windowInfo = new GameWindowInfo { Title = "BloonsTD6", Handle = new nint(0x1234) };
            var options = new GameCaptureOptions { CaptureModeName = "WindowsGraphicsCapture", CaptureIntervalMs = 50 };

            service.StartSession(windowInfo, options);
            Assert.Equal(string.Empty, service.CurrentLogFilePath);
            Assert.Empty(Directory.GetFiles(tempDir));

            loggingEnabled = true;
            service.ApplyRuntimeLoggingSetting(true);
            var firstLogPath = service.CurrentLogFilePath;
            Assert.False(string.IsNullOrWhiteSpace(firstLogPath));
            Assert.True(File.Exists(firstLogPath));

            loggingEnabled = false;
            service.ApplyRuntimeLoggingSetting(false);
            Assert.Equal(string.Empty, service.CurrentLogFilePath);

            // Closing the writer must unlock the file immediately so log cleanup can delete it.
            File.Delete(firstLogPath);
            Assert.False(File.Exists(firstLogPath));

            service.StopSession("TestComplete");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
