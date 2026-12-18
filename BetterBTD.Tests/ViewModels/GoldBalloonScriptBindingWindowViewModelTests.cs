using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.GameElements;
using BetterBTD.Models.MyScripts;
using BetterBTD.Models.ScriptEditor;
using BetterBTD.Services.ChildSession;
using BetterBTD.ViewModels;

namespace BetterBTD.Tests.ViewModels;

public sealed class GoldBalloonScriptBindingWindowViewModelTests
{
    [Fact]
    public void MonkeyXp_OverridesOnlySelectedTowerAndRestoresDefault()
    {
        var rootDirectory = CreateRootDirectory();
        try
        {
            var service = CreateLibraryService(rootDirectory);
            var imported = ImportGoldBalloonScript(service, rootDirectory, GameMapType.MonkeyMeadow, []);
            using var viewModel = new GoldBalloonScriptBindingWindowViewModel(
                LocalizationService.Instance, AppDialogService.Instance, service, static () => { }, AutoTaskKind.MonkeyXp);

            Assert.Equal(GameElementCatalog.MonkeyTowers.Count, viewModel.Rows.Count);
            Assert.All(viewModel.Rows, row => Assert.Equal(string.Empty, row.SelectedScript?.ScriptId));
            var dart = Assert.Single(viewModel.Rows, row => row.SlotId == "monkeyxp/DartMonkey");
            var sub = Assert.Single(viewModel.Rows, row => row.SlotId == "monkeyxp/MonkeySub");
            Assert.Equal(GameMapType.SpaPits, sub.Map);
            Assert.DoesNotContain(sub.ScriptChoices, choice => choice.ScriptId == imported.ScriptId);

            dart.SelectedScript = Assert.Single(dart.ScriptChoices, choice => choice.ScriptId == imported.ScriptId);
            viewModel.SaveCommand.Execute(null);
            var reloaded = CreateLibraryService(rootDirectory);
            Assert.True(reloaded.TryResolveSlotBinding(dart.SlotId, out var id, out _));
            Assert.Equal(imported.ScriptId, id);
            Assert.False(reloaded.TryResolveSlotBinding("monkeyxp/BombShooter", out _, out _));
            Assert.False(reloaded.TryResolveSlotBinding("goldballoon/MonkeyMeadow", out _, out _));

            dart.SelectedScript = dart.ScriptChoices[0];
            viewModel.SaveCommand.Execute(null);
            Assert.False(reloaded.TryResolveSlotBinding(dart.SlotId, out _, out _));
        }
        finally
        {
            Directory.Delete(rootDirectory, recursive: true);
        }
    }

    [Fact]
    public void Constructor_LoadsBeginnerMapSlotsCleanly()
    {
        var rootDirectory = CreateRootDirectory();

        try
        {
            var service = CreateLibraryService(rootDirectory);
            using var viewModel = CreateViewModel(service);

            Assert.Equal(
                GameElementCatalog.Maps.Count(map => map.Tier == MapDifficultyTier.Beginner),
                viewModel.Rows.Count);
            Assert.False(viewModel.IsDirty);
            Assert.False(viewModel.SaveCommand.CanExecute(null));
            Assert.False(viewModel.ClearAllCommand.CanExecute(null));
        }
        finally
        {
            Directory.Delete(rootDirectory, recursive: true);
        }
    }

    [Fact]
    public void SaveCommand_PersistsEditedGoldBalloonBindings()
    {
        var rootDirectory = CreateRootDirectory();

        try
        {
            var service = CreateLibraryService(rootDirectory);
            var imported = ImportGoldBalloonScript(service, rootDirectory, GameMapType.MonkeyMeadow, ["gold-balloon"]);
            using var viewModel = CreateViewModel(service);
            var row = Assert.Single(viewModel.Rows, item =>
                item.SlotId == ManagedScriptSlotIdFactory.CreateGoldBalloonSlotId(GameMapType.MonkeyMeadow));
            var choice = Assert.Single(row.ScriptChoices, item => item.ScriptId == imported.ScriptId);

            row.SelectedScript = choice;

            Assert.True(viewModel.IsDirty);
            Assert.True(viewModel.SaveCommand.CanExecute(null));

            viewModel.SaveCommand.Execute(null);

            Assert.False(viewModel.IsDirty);
            Assert.False(viewModel.SaveCommand.CanExecute(null));
            Assert.True(service.TryResolveSlotBinding(row.SlotId, out var scriptId, out var filePath));
            Assert.Equal(imported.ScriptId, scriptId);
            Assert.True(File.Exists(filePath));
        }
        finally
        {
            Directory.Delete(rootDirectory, recursive: true);
        }
    }

    [Fact]
    public void ScriptChoices_AreFilteredToRowMapAndPrioritizeGoldBalloonTag()
    {
        var rootDirectory = CreateRootDirectory();

        try
        {
            var service = CreateLibraryService(rootDirectory);
            var regularScript = ImportGoldBalloonScript(service, rootDirectory, GameMapType.MonkeyMeadow, [], "a-regular");
            var taggedScript = ImportGoldBalloonScript(service, rootDirectory, GameMapType.MonkeyMeadow, ["gold-balloon"], "z-tagged");
            var otherMapScript = ImportGoldBalloonScript(service, rootDirectory, GameMapType.Logs, ["gold-balloon"], "logs-gb");
            using var viewModel = CreateViewModel(service);

            var row = Assert.Single(viewModel.Rows, item =>
                item.SlotId == ManagedScriptSlotIdFactory.CreateGoldBalloonSlotId(GameMapType.MonkeyMeadow));

            Assert.Equal(3, row.ScriptChoices.Count);
            Assert.Equal(string.Empty, row.ScriptChoices[0].ScriptId);
            Assert.Equal(taggedScript.ScriptId, row.ScriptChoices[1].ScriptId);
            Assert.Equal(regularScript.ScriptId, row.ScriptChoices[2].ScriptId);
            Assert.DoesNotContain(row.ScriptChoices, choice => choice.ScriptId == otherMapScript.ScriptId);
        }
        finally
        {
            Directory.Delete(rootDirectory, recursive: true);
        }
    }

    [Fact]
    public void MapSearchText_FiltersVisibleRowsWithoutLosingEditedBindings()
    {
        var rootDirectory = CreateRootDirectory();

        try
        {
            var service = CreateLibraryService(rootDirectory);
            var imported = ImportGoldBalloonScript(service, rootDirectory, GameMapType.Logs, ["gold-balloon"]);
            using var viewModel = CreateViewModel(service);

            viewModel.MapSearchText = nameof(GameMapType.Logs);
            var logsRow = Assert.Single(viewModel.Rows);
            Assert.Equal(GameMapType.Logs, logsRow.Map);

            logsRow.SelectedScript = Assert.Single(logsRow.ScriptChoices, choice => choice.ScriptId == imported.ScriptId);
            viewModel.MapSearchText = string.Empty;

            Assert.Equal(
                GameElementCatalog.Maps.Count(map => map.Tier == MapDifficultyTier.Beginner),
                viewModel.Rows.Count);
            Assert.True(viewModel.IsDirty);
            viewModel.SaveCommand.Execute(null);
            Assert.True(service.TryResolveSlotBinding(logsRow.SlotId, out var boundScriptId, out _));
            Assert.Equal(imported.ScriptId, boundScriptId);
        }
        finally
        {
            Directory.Delete(rootDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task RefreshCommand_LoadsNewlyImportedScriptsWhilePreservingUnsavedDraft()
    {
        var rootDirectory = CreateRootDirectory();

        try
        {
            var service = CreateLibraryService(rootDirectory);
            var firstScript = ImportGoldBalloonScript(service, rootDirectory, GameMapType.MonkeyMeadow, ["gold-balloon"], "first");
            using var viewModel = CreateViewModel(service);

            var meadowRow = Assert.Single(viewModel.Rows, item => item.Map == GameMapType.MonkeyMeadow);
            meadowRow.SelectedScript = Assert.Single(meadowRow.ScriptChoices, choice => choice.ScriptId == firstScript.ScriptId);
            Assert.True(viewModel.IsDirty);

            var secondScript = ImportGoldBalloonScript(service, rootDirectory, GameMapType.MonkeyMeadow, ["gold-balloon"], "second");
            await viewModel.RefreshCommand.ExecuteAsync(null);

            var refreshedRow = Assert.Single(viewModel.Rows, item => item.Map == GameMapType.MonkeyMeadow);
            Assert.Equal(firstScript.ScriptId, refreshedRow.SelectedScript?.ScriptId);
            Assert.Contains(refreshedRow.ScriptChoices, choice => choice.ScriptId == secondScript.ScriptId);
            Assert.True(viewModel.IsDirty);
        }
        finally
        {
            Directory.Delete(rootDirectory, recursive: true);
        }
    }

    [Fact]
    public void DisposeWithoutSaving_DoesNotPersistEditedBinding()
    {
        var rootDirectory = CreateRootDirectory();

        try
        {
            var service = CreateLibraryService(rootDirectory);
            var imported = ImportGoldBalloonScript(service, rootDirectory, GameMapType.MonkeyMeadow, ["gold-balloon"]);
            var viewModel = CreateViewModel(service);
            var row = Assert.Single(viewModel.Rows, item => item.Map == GameMapType.MonkeyMeadow);

            row.SelectedScript = Assert.Single(row.ScriptChoices, item => item.ScriptId == imported.ScriptId);
            viewModel.Dispose();

            Assert.False(service.TryResolveSlotBinding(row.SlotId, out _, out _));
        }
        finally
        {
            Directory.Delete(rootDirectory, recursive: true);
        }
    }

    [Fact]
    public void RefreshWritableState_DisablesEditingAfterChildSessionTakesControl()
    {
        var rootDirectory = CreateRootDirectory();

        try
        {
            var service = CreateLibraryService(rootDirectory);
            using var viewModel = CreateViewModel(service);
            Assert.True(viewModel.CanEdit);

            ChildSessionRuntimeState.Initialize(new InstanceLaunchOptions(
                BetterBtdInstanceRole.ChildSession,
                null,
                null));
            viewModel.RefreshWritableState();

            Assert.False(viewModel.CanEdit);
            Assert.False(viewModel.IsEditable);
            Assert.False(viewModel.ClearAllCommand.CanExecute(null));
            Assert.False(viewModel.SaveCommand.CanExecute(null));
        }
        finally
        {
            ChildSessionRuntimeState.Initialize(new InstanceLaunchOptions(
                BetterBtdInstanceRole.Primary,
                null,
                null));
            Directory.Delete(rootDirectory, recursive: true);
        }
    }

    private static GoldBalloonScriptBindingWindowViewModel CreateViewModel(ManagedScriptLibraryService service)
    {
        return new GoldBalloonScriptBindingWindowViewModel(
            LocalizationService.Instance,
            AppDialogService.Instance,
            service,
            static () => { });
    }

    private static ManagedScriptAssetEntry ImportGoldBalloonScript(
        ManagedScriptLibraryService service,
        string rootDirectory,
        GameMapType map,
        IReadOnlyList<string> tags,
        string? fileStem = null)
    {
        var sourceFilePath = Path.Combine(rootDirectory, "source", $"{fileStem ?? map.ToString()}.btd");
        Directory.CreateDirectory(Path.GetDirectoryName(sourceFilePath)!);
        ScriptDocumentService.Instance.Save(sourceFilePath, new ScriptDocument
        {
            Metadata = new ScriptMetadataDocument
            {
                Map = map.ToString(),
                Difficulty = StageDifficulty.Easy.ToString(),
                Mode = StageMode.Standard.ToString(),
                Hero = HeroType.Quincy.ToString(),
                Tags = [.. tags]
            }
        });
        return service.ImportScript(sourceFilePath);
    }

    private static ManagedScriptLibraryService CreateLibraryService(string rootDirectory)
    {
        return new ManagedScriptLibraryService(
            Path.Combine(rootDirectory, "managed"),
            ScriptDocumentService.Instance,
            ManagedScriptSlotCatalogService.Instance);
    }

    private static string CreateRootDirectory()
    {
        var rootDirectory = Path.Combine(Path.GetTempPath(), $"betterbtd-goldballoon-binding-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(rootDirectory);
        return rootDirectory;
    }
}
