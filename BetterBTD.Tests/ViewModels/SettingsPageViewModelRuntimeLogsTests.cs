using System.Diagnostics;
using BetterBTD.Services;
using BetterBTD.Services.Diagnostics;
using BetterBTD.Services.Settings;
using BetterBTD.Services.Shared;
using BetterBTD.Services.Updates;
using BetterBTD.ViewModels;

namespace BetterBTD.Tests.ViewModels;

public sealed class SettingsPageViewModelRuntimeLogsTests
{
    [Fact]
    public void ScriptGuideIsSharedAndSurvivesUnrelatedSettingsChanges()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(root.FullName, "appsettings.json");
            File.WriteAllText(path, "{}");
            var service = new ConfigurationService(path);
            using var settings = new SettingsPageViewModel(service, LocalizationService.Instance,
                ThemeService.Instance, ApplicationUpdateService.Instance,
                new RuntimeLogManagementService(root.FullName, _ => { }), _ => AppDialogResult.Close);
            var window = new ScriptExecutionWindowViewModel(LocalizationService.Instance, "test", "test", [],
                static (_, _) => Task.CompletedTask, static () => { }, configurationService: service);
            Assert.False(window.ScriptOptions.ScriptOverlayEnabled);
            Assert.PropertyChanged(settings.ScriptOptions, nameof(ConfigurationService.ScriptOverlayEnabled),
                () => window.ScriptOptions.ScriptOverlayEnabled = true);
            settings.RuntimeLoggingEnabled = false;
            Assert.True(new ConfigurationService(path).ScriptOverlayEnabled);
            settings.ScriptOptions.ScriptOverlayEnabled = false;
            Assert.False(window.ScriptOptions.ScriptOverlayEnabled);
            Assert.False(new ConfigurationService(path).ScriptOverlayEnabled);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public void RuntimeLogs_ToggleExpandClearAndOpenActionsWork()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "BetterBTD.Tests", Guid.NewGuid().ToString("N"));
        var configPath = Path.Combine(tempRoot, "appsettings.json");
        var logsRoot = Path.Combine(tempRoot, "Logs");
        Directory.CreateDirectory(logsRoot);

        try
        {
            var started = new List<ProcessStartInfo>();
            var dialogResult = AppDialogResult.Close;
            var dialogCalls = 0;

            var configService = new ConfigurationService(configPath);
            var logService = new RuntimeLogManagementService(logsRoot, started.Add);
            using var viewModel = new SettingsPageViewModel(
                configService,
                LocalizationService.Instance,
                ThemeService.Instance,
                ApplicationUpdateService.Instance,
                logService,
                _ =>
                {
                    dialogCalls++;
                    return dialogResult;
                });

            Assert.True(viewModel.RuntimeLoggingEnabled);
            Assert.True(viewModel.ErrorLogUploadEnabled);
            Assert.True(viewModel.CanEditErrorLogUpload);
            Assert.False(viewModel.HasRecentRuntimeLogs);
            Assert.False(viewModel.ClearRuntimeLogsCommand.CanExecute(null));

            viewModel.RuntimeLoggingEnabled = false;
            Assert.False(new ConfigurationService(configPath).Current.RuntimeLoggingEnabled);
            Assert.False(viewModel.CanEditErrorLogUpload);
            Assert.True(viewModel.ErrorLogUploadEnabled);

            viewModel.RuntimeLoggingEnabled = true;
            Assert.True(viewModel.CanEditErrorLogUpload);

            viewModel.ErrorLogUploadEnabled = false;
            Assert.False(new ConfigurationService(configPath).Current.ErrorLogUploadEnabled);

            var artifactDir = Directory.CreateDirectory(Path.Combine(logsRoot, "AutoTasks", "Errors", "S1", "20261211", "run1")).FullName;
            var taskLog = Path.Combine(artifactDir, "task.log");
            var obsPath = Path.Combine(artifactDir, "observation.png");
            File.WriteAllText(taskLog, "failure details");
            File.WriteAllBytes(obsPath, new byte[64]);

            viewModel.IsRuntimeLogsExpanded = true;
            Assert.True(viewModel.HasRecentRuntimeLogs);
            Assert.True(viewModel.HasRuntimeLogFiles);
            Assert.True(viewModel.ClearRuntimeLogsCommand.CanExecute(null));

            var item = Assert.Single(viewModel.RecentRuntimeLogs);
            Assert.True(item.HasObservationImage);

            viewModel.OpenRuntimeLogFileCommand.Execute(item);
            viewModel.OpenRuntimeLogObservationCommand.Execute(item);
            viewModel.OpenRuntimeLogContainingFolderCommand.Execute(item);
            viewModel.OpenRuntimeLogDirectoryCommand.Execute(null);

            Assert.Equal(4, started.Count);
            Assert.Equal(taskLog, started[0].FileName);
            Assert.Equal(obsPath, started[1].FileName);
            Assert.Equal(artifactDir, started[2].FileName);
            Assert.Equal(logsRoot, started[3].FileName);

            // Cancel confirmation should keep logs intact.
            dialogResult = AppDialogResult.Close;
            viewModel.ClearRuntimeLogsCommand.Execute(null);
            Assert.Equal(1, dialogCalls);
            Assert.True(viewModel.HasRuntimeLogFiles);

            // Confirming clears logs and updates status text.
            dialogResult = AppDialogResult.Primary;
            viewModel.ClearRuntimeLogsCommand.Execute(null);
            Assert.Equal(2, dialogCalls);
            Assert.False(viewModel.HasRuntimeLogFiles);
            Assert.Empty(viewModel.RecentRuntimeLogs);
            Assert.True(viewModel.HasRuntimeLogActionStatusText);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }
}
