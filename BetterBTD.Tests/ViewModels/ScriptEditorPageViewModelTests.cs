using System.Reflection;
using BetterBTD.Models.ScriptEditor;
using BetterBTD.Services;
using BetterBTD.Services.MyScripts;
using BetterBTD.ViewModels;

namespace BetterBTD.Tests.ViewModels;

public sealed class ScriptEditorPageViewModelTests
{
    [Fact]
    public void SaveScriptFileCommand_FirstSavePromptsName_SavesDirectlyToManagedLibrary_AndResaveDoesNotPromptAgain()
    {
        var rootDirectory = Path.Combine(Path.GetTempPath(), $"betterbtd-editor-tests-{Guid.NewGuid():N}");
        var managedRootDirectory = Path.Combine(rootDirectory, "managed");
        var libraryService = new ManagedScriptLibraryService(
            managedRootDirectory,
            ScriptDocumentService.Instance,
            ManagedScriptSlotCatalogService.Instance);
        var promptCount = 0;
        string? capturedDefaultName = null;
        var viewModel = new ScriptEditorPageViewModel(
            LocalizationService.Instance,
            libraryService,
            defaultName =>
            {
                promptCount++;
                capturedDefaultName = defaultName;
                return "optimized-script";
            });

        try
        {
            viewModel.ImportScriptDocument(new ScriptDocument
            {
                Metadata = new ScriptMetadataDocument
                {
                    Tags = ["collection", "custom-tag"]
                },
                Instructions =
                [
                    new ScriptInstructionDocument
                    {
                        CommandType = ScriptCommandType.UpgradeMonkey.ToString(),
                        TargetMonkeyBindingId = "dart-bind",
                        TargetMonkeyObjectId = "DartMonkey:1",
                        UpgradePath = UpgradePathType.Top.ToString(),
                        UpgradeCount = 1,
                        IntervalToNextInstructionMs = 0
                    },
                    new ScriptInstructionDocument
                    {
                        CommandType = ScriptCommandType.UpgradeMonkey.ToString(),
                        TargetMonkeyBindingId = "dart-bind",
                        TargetMonkeyObjectId = "DartMonkey:1",
                        UpgradePath = UpgradePathType.Top.ToString(),
                        UpgradeCount = 2,
                        IntervalToNextInstructionMs = 0
                    },
                    new ScriptInstructionDocument
                    {
                        CommandType = ScriptCommandType.NextRound.ToString(),
                        NextRoundAction = "SendNextRound",
                        NextRoundSendCount = 1,
                        IntervalToNextInstructionMs = 0
                    },
                    new ScriptInstructionDocument
                    {
                        CommandType = ScriptCommandType.NextRound.ToString(),
                        NextRoundAction = "SendNextRound",
                        NextRoundSendCount = 2,
                        IntervalToNextInstructionMs = 0
                    }
                ]
            });

            Assert.Equal(4, viewModel.InstructionSequence.Count);

            viewModel.SaveScriptFileCommand.Execute(null);

            var snapshot = libraryService.GetSnapshot();
            var savedScript = Assert.Single(snapshot.Scripts);
            var saved = ScriptDocumentService.Instance.Load(savedScript.StoredFilePath);

            Assert.Equal(1, promptCount);
            Assert.False(string.IsNullOrWhiteSpace(capturedDefaultName));
            Assert.Equal(savedScript.StoredFilePath, viewModel.CurrentScriptFilePath);
            Assert.Contains("optimized-script", viewModel.CurrentFileText);
            Assert.DoesNotContain(savedScript.ScriptId, viewModel.CurrentFileText, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(2, viewModel.InstructionSequence.Count);
            Assert.Equal(3, viewModel.InstructionSequence[0].UpgradeCount);
            Assert.Equal(3, viewModel.InstructionSequence[1].NextRoundSendCount);
            Assert.Equal(["collection", "custom-tag"], saved.Metadata.Tags);
            Assert.Equal("optimized-script", savedScript.DisplayName);
            Assert.Equal("optimized-script.btd", savedScript.SourceFileName);
            Assert.False(savedScript.HasMissingFile);

            viewModel.ScriptDescription = "updated-in-place";
            viewModel.SaveScriptFileCommand.Execute(null);

            var snapshotAfterResave = libraryService.GetSnapshot();
            var updatedScript = Assert.Single(snapshotAfterResave.Scripts);
            Assert.Equal(1, promptCount);
            Assert.Equal(savedScript.ScriptId, updatedScript.ScriptId);
            Assert.Equal("optimized-script", updatedScript.DisplayName);
            Assert.Equal("updated-in-place", updatedScript.Description);
        }
        finally
        {
            if (Directory.Exists(rootDirectory))
            {
                Directory.Delete(rootDirectory, recursive: true);
            }
        }
    }

    [Fact]
    public void SaveScriptFileCommand_WhenNamePromptCancelled_DoesNotPersistManagedScript()
    {
        var rootDirectory = Path.Combine(Path.GetTempPath(), $"betterbtd-editor-tests-{Guid.NewGuid():N}");
        var managedRootDirectory = Path.Combine(rootDirectory, "managed");
        var libraryService = new ManagedScriptLibraryService(
            managedRootDirectory,
            ScriptDocumentService.Instance,
            ManagedScriptSlotCatalogService.Instance);
        var viewModel = new ScriptEditorPageViewModel(
            LocalizationService.Instance,
            libraryService,
            _ => null);

        try
        {
            viewModel.ScriptDescription = "unsaved-draft";
            viewModel.SaveScriptFileCommand.Execute(null);

            Assert.Equal(string.Empty, viewModel.CurrentScriptFilePath);
            Assert.Empty(libraryService.GetSnapshot().Scripts);
        }
        finally
        {
            if (Directory.Exists(rootDirectory))
            {
                Directory.Delete(rootDirectory, recursive: true);
            }
        }
    }

    [Fact]
    public void LoadManagedScript_UsesManagedDisplayNameForCurrentFileAndRuntimeTitle_AndResaveDoesNotDuplicateLibraryEntry()
    {
        var rootDirectory = Path.Combine(Path.GetTempPath(), $"betterbtd-editor-tests-{Guid.NewGuid():N}");
        var externalFilePath = Path.Combine(rootDirectory, "external", "friendly-name.btd");
        var managedRootDirectory = Path.Combine(rootDirectory, "managed");
        var libraryService = new ManagedScriptLibraryService(
            managedRootDirectory,
            ScriptDocumentService.Instance,
            ManagedScriptSlotCatalogService.Instance);
        var viewModel = new ScriptEditorPageViewModel(LocalizationService.Instance, libraryService);

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(externalFilePath)!);
            ScriptDocumentService.Instance.Save(externalFilePath, new ScriptDocument
            {
                Metadata = new ScriptMetadataDocument
                {
                    Description = "before-update"
                }
            });

            var importedScript = libraryService.ImportScript(externalFilePath);

            viewModel.LoadScriptDocument(importedScript.StoredFilePath);

            var resolveDisplayNameMethod = typeof(ScriptEditorPageViewModel).GetMethod(
                "ResolveExecutionScriptDisplayName",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(resolveDisplayNameMethod);

            var runtimeDisplayName = (string?)resolveDisplayNameMethod!.Invoke(viewModel, null);
            Assert.Equal("friendly-name", runtimeDisplayName);
            Assert.Contains("friendly-name", viewModel.CurrentFileText);
            Assert.DoesNotContain(importedScript.ScriptId, viewModel.CurrentFileText, StringComparison.OrdinalIgnoreCase);

            viewModel.ScriptDescription = "after-update";
            viewModel.SaveScriptDocument(importedScript.StoredFilePath);

            var snapshot = libraryService.GetSnapshot();
            var script = Assert.Single(snapshot.Scripts);
            Assert.Equal(importedScript.ScriptId, script.ScriptId);
            Assert.Equal("friendly-name", script.DisplayName);
            Assert.Equal("friendly-name.btd", script.SourceFileName);
            Assert.Equal("after-update", script.Description);
        }
        finally
        {
            if (Directory.Exists(rootDirectory))
            {
                Directory.Delete(rootDirectory, recursive: true);
            }
        }
    }

    [Fact]
    public void ExportScriptDocumentToFile_WritesExternalCopyWithoutDuplicatingManagedLibraryOrSwitchingCurrentFile()
    {
        var rootDirectory = Path.Combine(Path.GetTempPath(), $"betterbtd-editor-tests-{Guid.NewGuid():N}");
        var exportedFilePath = Path.Combine(rootDirectory, "external", "exported-copy.btd");
        var managedRootDirectory = Path.Combine(rootDirectory, "managed");
        var libraryService = new ManagedScriptLibraryService(
            managedRootDirectory,
            ScriptDocumentService.Instance,
            ManagedScriptSlotCatalogService.Instance);
        var viewModel = new ScriptEditorPageViewModel(LocalizationService.Instance, libraryService);

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(exportedFilePath)!);
            viewModel.ScriptDescription = "original";
            var managedEntry = viewModel.SaveManagedScriptDocument("original-script");

            viewModel.ScriptDescription = "exported-draft";
            viewModel.ExportScriptDocumentToFile(exportedFilePath);

            var exportedDocument = ScriptDocumentService.Instance.Load(exportedFilePath);
            var snapshotAfterExport = libraryService.GetSnapshot();
            var remainingScript = Assert.Single(snapshotAfterExport.Scripts);

            Assert.Equal(managedEntry.StoredFilePath, viewModel.CurrentScriptFilePath);
            Assert.Contains("original-script", viewModel.CurrentFileText);
            Assert.Equal(managedEntry.ScriptId, remainingScript.ScriptId);
            Assert.Equal("original", remainingScript.Description);
            Assert.Equal("exported-draft", exportedDocument.Metadata.Description);
        }
        finally
        {
            if (Directory.Exists(rootDirectory))
            {
                Directory.Delete(rootDirectory, recursive: true);
            }
        }
    }

    [Fact]
    public void AddTargetedMonkeyInstruction_DefaultsToLastMonkeyObject()
    {
        var viewModel = new ScriptEditorPageViewModel(LocalizationService.Instance);
        viewModel.ImportScriptDocument(new ScriptDocument
        {
            Instructions =
            [
                new ScriptInstructionDocument
                {
                    CommandType = ScriptCommandType.PlaceMonkey.ToString(),
                    MonkeyBindingId = "first-bind",
                    MonkeyObjectId = "DartMonkey:1",
                    SelectedMonkeyTower = "Tower:DartMonkey"
                },
                new ScriptInstructionDocument
                {
                    CommandType = ScriptCommandType.PlaceMonkey.ToString(),
                    MonkeyBindingId = "second-bind",
                    MonkeyObjectId = "BoomerangMonkey:1",
                    SelectedMonkeyTower = "Tower:BoomerangMonkey"
                }
            ]
        });
        var upgradeTemplate = viewModel.InstructionLibrary.Single(x => x.Type == ScriptCommandType.UpgradeMonkey);

        viewModel.AddInstructionToSequenceCommand.Execute(upgradeTemplate);

        var addedInstruction = viewModel.InstructionSequence.Last();
        Assert.Equal(ScriptCommandType.UpgradeMonkey, addedInstruction.Type);
        Assert.Equal("second-bind", addedInstruction.TargetMonkeyBindingId);
        Assert.Equal("BoomerangMonkey:1", addedInstruction.TargetMonkeyObjectId);
    }

    [Fact]
    public void AddScriptTagCommand_ResolvesBuiltInAliasAndKeepsCustomTags()
    {
        var viewModel = new ScriptEditorPageViewModel(LocalizationService.Instance);

        viewModel.PendingTagInput = "Black Border";
        viewModel.AddScriptTagCommand.Execute(null);

        viewModel.PendingTagInput = "custom-run";
        viewModel.AddScriptTagCommand.Execute(null);

        viewModel.PendingTagInput = "black-border";
        viewModel.AddScriptTagCommand.Execute(null);

        var exported = viewModel.ExportScriptDocument();

        Assert.Equal(["black-border", "custom-run"], exported.Metadata.Tags);
        Assert.Collection(
            viewModel.SelectedTagOptions,
            first =>
            {
                Assert.Equal("black-border", first.Code);
                Assert.Equal(ScriptTagCatalog.GetDisplayName("black-border"), first.DisplayName);
            },
            second =>
            {
                Assert.Equal("custom-run", second.Code);
                Assert.Equal("custom-run", second.DisplayName);
            });
    }

    [Fact]
    public void PersistentCoordinateSelection_StaysActiveAcrossInstructionSwitchesAndWritesToCurrentInstruction()
    {
        var viewModel = new ScriptEditorPageViewModel(LocalizationService.Instance);
        // This test supplies coordinates directly. Do not open an overlay on a live game.
        var config = BetterBTD.Services.Settings.ConfigurationService.Instance.Current;
        var originalTitle = config.MaskWindowTargetTitle;
        try
        {
            config.MaskWindowTargetTitle = $"BetterBTD.Tests.{Guid.NewGuid():N}";
            var placeTemplate = viewModel.InstructionLibrary.Single(x => x.Type == ScriptCommandType.PlaceMonkey);
            var upgradeTemplate = viewModel.InstructionLibrary.Single(x => x.Type == ScriptCommandType.UpgradeMonkey);
            var abilityTemplate = viewModel.InstructionLibrary.Single(x => x.Type == ScriptCommandType.ActivateAbility);
            var waitTemplate = viewModel.InstructionLibrary.Single(x => x.Type == ScriptCommandType.Wait);

            viewModel.AddInstructionToSequenceCommand.Execute(placeTemplate);
            var placeInstruction = viewModel.InstructionSequence.Last();
            viewModel.AddInstructionToSequenceCommand.Execute(upgradeTemplate);
            var upgradeInstruction = viewModel.InstructionSequence.Last();
            viewModel.AddInstructionToSequenceCommand.Execute(abilityTemplate);
            var abilityInstruction = viewModel.InstructionSequence.Last();
            viewModel.AddInstructionToSequenceCommand.Execute(waitTemplate);
            var waitInstruction = viewModel.InstructionSequence.Last();

            viewModel.SelectedSequenceInstruction = placeInstruction;
            viewModel.StartCoordinateSelectionCommand.Execute(null);
            Assert.True(viewModel.IsCoordinateSelectionActive);

            Assert.True(viewModel.TryApplyCoordinateSelection(120, 240));
            Assert.Equal(120, placeInstruction.PositionX);
            Assert.Equal(240, placeInstruction.PositionY);
            Assert.True(viewModel.IsCoordinateSelectionActive);

            // Re-picking immediately overwrites the selected instruction without re-clicking start.
            Assert.True(viewModel.TryApplyCoordinateSelection(320, 440));
            Assert.Equal(320, placeInstruction.PositionX);
            Assert.Equal(440, placeInstruction.PositionY);
            Assert.True(viewModel.IsCoordinateSelectionActive);

            placeInstruction.CoordinatePeriod = 3;
            placeInstruction.CaptureRemainder = 2;
            Assert.True(viewModel.TryApplyCoordinateSelection(560, 640));
            Assert.Equal(320, placeInstruction.PositionX);
            Assert.Equal(560, placeInstruction.AdditionalRows[1].X);
            Assert.Equal(640, placeInstruction.AdditionalRows[1].Y);
            placeInstruction.CoordinatePeriod = 1;
            Assert.Equal(0, placeInstruction.CaptureRemainder);

            // Switching to a non-coordinate instruction keeps selection mode active but ignores writes.
            viewModel.SelectedSequenceInstruction = upgradeInstruction;
            Assert.True(viewModel.IsCoordinateSelectionActive);
            Assert.False(viewModel.TryApplyCoordinateSelection(500, 600));

            // Conditional ability coordinate only accepts writes when enabled.
            viewModel.SelectedSequenceInstruction = abilityInstruction;
            abilityInstruction.RequiresAbilityCoordinate = false;
            Assert.False(viewModel.TryApplyCoordinateSelection(510, 610));
            abilityInstruction.RequiresAbilityCoordinate = true;
            Assert.True(viewModel.TryApplyCoordinateSelection(510, 610));
            Assert.Equal(510, abilityInstruction.AbilityCoordinateX);
            Assert.Equal(610, abilityInstruction.AbilityCoordinateY);
            Assert.True(viewModel.IsCoordinateSelectionActive);

            // Conditional WaitColor coordinate writes both coordinates and sampled color hex.
            viewModel.SelectedSequenceInstruction = waitInstruction;
            waitInstruction.WaitMode = "Time";
            Assert.False(viewModel.TryApplyCoordinateSelection(700, 800, "#12AB34"));
            waitInstruction.WaitMode = "CoordinateColor";
            Assert.True(viewModel.TryApplyCoordinateSelection(700, 800, "#12AB34"));
            Assert.Equal(700, waitInstruction.WaitColorCoordinateX);
            Assert.Equal(800, waitInstruction.WaitColorCoordinateY);
            Assert.Equal("#12AB34", waitInstruction.WaitColorHex);
            Assert.True(viewModel.IsCoordinateSelectionActive);

            // Cancelling stops coordinate selection and prevents further writes.
            viewModel.CancelCoordinateSelectionCommand.Execute(null);
            Assert.False(viewModel.IsCoordinateSelectionActive);
            Assert.False(viewModel.TryApplyCoordinateSelection(900, 950, "#FFFFFF"));
            Assert.Equal(700, waitInstruction.WaitColorCoordinateX);
            Assert.Equal(800, waitInstruction.WaitColorCoordinateY);
        }
        finally
        {
            config.MaskWindowTargetTitle = originalTitle;
            viewModel.CancelCoordinateSelection();
        }
    }
}
