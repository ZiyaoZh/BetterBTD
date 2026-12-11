using BetterBTD.Models.GameElements;
using BetterBTD.Models.MyScripts;
using BetterBTD.Models.ScriptEditor;
using BetterBTD.Services.ChildSession;
using BetterBTD.ViewModels;

namespace BetterBTD.Tests.ViewModels;

public sealed class BlackBorderScriptBindingWindowViewModelTests
{
    [Fact]
    public void Constructor_LoadsCategoriesAndPaginatesOneMapPerPage()
    {
        var rootDirectory = CreateRootDirectory();

        try
        {
            var service = CreateLibraryService(rootDirectory);
            using var viewModel = CreateViewModel(service, BlackBorderMapCategory.Expert, GameMapType.DarkCastle);

            Assert.Equal(BlackBorderTaskCatalog.Categories.Count, viewModel.Categories.Count);
            Assert.Equal(BlackBorderMapCategory.Expert, viewModel.SelectedCategory?.Category);
            Assert.Equal(GameMapType.DarkCastle, viewModel.CurrentMap);
            Assert.Equal(14, viewModel.CurrentPageRows.Count);
            Assert.Equal(
                GameElementCatalog.Maps.Count(map => map.Tier == MapDifficultyTier.Expert),
                viewModel.TotalPages);
            Assert.All(viewModel.CurrentPageRows, row => Assert.Equal(GameMapType.DarkCastle, row.Map));
            Assert.False(viewModel.IsDirty);
            Assert.False(viewModel.SaveCommand.CanExecute(null));
        }
        finally
        {
            Directory.Delete(rootDirectory, recursive: true);
        }
    }

    [Fact]
    public void PaginationAndCategorySwitching_PreservesCrossPageDraftsAndSavesTogether()
    {
        var rootDirectory = CreateRootDirectory();

        try
        {
            var service = CreateLibraryService(rootDirectory);
            var beginnerMaps = BlackBorderTaskCatalog.GetMapsByCategory(BlackBorderMapCategory.Beginner).ToList();
            var firstMap = beginnerMaps[0].Type;
            var secondMap = beginnerMaps[1].Type;
            var firstScript = ImportBlackBorderScript(
                service,
                rootDirectory,
                firstMap,
                StageDifficulty.Easy,
                StageMode.Standard,
                ["black-border"],
                "first-easy-std");
            var secondScript = ImportBlackBorderScript(
                service,
                rootDirectory,
                secondMap,
                StageDifficulty.Hard,
                StageMode.CHIMPS,
                ["black-border"],
                "second-chimps");
            var expertScript = ImportBlackBorderScript(
                service,
                rootDirectory,
                GameMapType.DarkCastle,
                StageDifficulty.Hard,
                StageMode.Impoppable,
                ["black-border"],
                "darkcastle-impoppable");

            using var viewModel = CreateViewModel(service, BlackBorderMapCategory.Beginner, null);

            // Edit page 1 (first beginner map)
            Assert.Equal(firstMap, viewModel.CurrentMap);
            var firstSlotId = ManagedScriptSlotIdFactory.CreateBlackBorderSlotId(firstMap, StageDifficulty.Easy, StageMode.Standard);
            var firstRow = Assert.Single(viewModel.CurrentPageRows, row => row.SlotId == firstSlotId);
            firstRow.SelectedScript = Assert.Single(firstRow.ScriptChoices, choice => choice.ScriptId == firstScript.ScriptId);

            // Move to page 2 (second beginner map) and edit
            Assert.True(viewModel.NextPageCommand.CanExecute(null));
            viewModel.NextPageCommand.Execute(null);
            Assert.Equal(secondMap, viewModel.CurrentMap);
            var secondSlotId = ManagedScriptSlotIdFactory.CreateBlackBorderSlotId(secondMap, StageDifficulty.Hard, StageMode.CHIMPS);
            var secondRow = Assert.Single(viewModel.CurrentPageRows, row => row.SlotId == secondSlotId);
            secondRow.SelectedScript = Assert.Single(secondRow.ScriptChoices, choice => choice.ScriptId == secondScript.ScriptId);

            // Switch to Expert category and jump to DarkCastle
            viewModel.SelectedCategory = Assert.Single(viewModel.Categories, c => c.Category == BlackBorderMapCategory.Expert);
            viewModel.SelectedPageOption = Assert.Single(viewModel.PageOptions, option => option.Map == GameMapType.DarkCastle);
            Assert.Equal(GameMapType.DarkCastle, viewModel.CurrentMap);
            var expertSlotId = ManagedScriptSlotIdFactory.CreateBlackBorderSlotId(
                GameMapType.DarkCastle,
                StageDifficulty.Hard,
                StageMode.Impoppable);
            var expertRow = Assert.Single(viewModel.CurrentPageRows, row => row.SlotId == expertSlotId);
            expertRow.SelectedScript = Assert.Single(expertRow.ScriptChoices, choice => choice.ScriptId == expertScript.ScriptId);

            // Navigate back to Beginner page 1 and verify draft is still there before saving
            viewModel.SelectedCategory = Assert.Single(viewModel.Categories, c => c.Category == BlackBorderMapCategory.Beginner);
            Assert.Equal(firstMap, viewModel.CurrentMap);
            var restoredFirstRow = Assert.Single(viewModel.CurrentPageRows, row => row.SlotId == firstSlotId);
            Assert.Equal(firstScript.ScriptId, restoredFirstRow.SelectedScript?.ScriptId);

            Assert.True(viewModel.IsDirty);
            viewModel.SaveCommand.Execute(null);

            Assert.False(viewModel.IsDirty);
            Assert.True(service.TryResolveSlotBinding(firstSlotId, out var savedFirstId, out _));
            Assert.Equal(firstScript.ScriptId, savedFirstId);
            Assert.True(service.TryResolveSlotBinding(secondSlotId, out var savedSecondId, out _));
            Assert.Equal(secondScript.ScriptId, savedSecondId);
            Assert.True(service.TryResolveSlotBinding(expertSlotId, out var savedExpertId, out _));
            Assert.Equal(expertScript.ScriptId, savedExpertId);
        }
        finally
        {
            Directory.Delete(rootDirectory, recursive: true);
        }
    }

    [Fact]
    public void ScriptChoices_RankExactStageMatchWithBlackBorderTagFirst()
    {
        var rootDirectory = CreateRootDirectory();

        try
        {
            var service = CreateLibraryService(rootDirectory);
            var wrongModeScript = ImportBlackBorderScript(
                service,
                rootDirectory,
                GameMapType.DarkCastle,
                StageDifficulty.Easy,
                StageMode.Standard,
                ["black-border"],
                "a-easy-bb");
            var exactUntaggedScript = ImportBlackBorderScript(
                service,
                rootDirectory,
                GameMapType.DarkCastle,
                StageDifficulty.Hard,
                StageMode.CHIMPS,
                [],
                "b-chimps-plain");
            var exactTaggedScript = ImportBlackBorderScript(
                service,
                rootDirectory,
                GameMapType.DarkCastle,
                StageDifficulty.Hard,
                StageMode.CHIMPS,
                ["black-border"],
                "z-chimps-bb");
            var otherMapScript = ImportBlackBorderScript(
                service,
                rootDirectory,
                GameMapType.MonkeyMeadow,
                StageDifficulty.Hard,
                StageMode.CHIMPS,
                ["black-border"],
                "meadow-chimps-bb");

            using var viewModel = CreateViewModel(service, BlackBorderMapCategory.Expert, GameMapType.DarkCastle);
            var chimpsRow = Assert.Single(viewModel.CurrentPageRows, row =>
                row.Difficulty == StageDifficulty.Hard && row.Mode == StageMode.CHIMPS);

            Assert.Equal(4, chimpsRow.ScriptChoices.Count);
            Assert.Equal(string.Empty, chimpsRow.ScriptChoices[0].ScriptId);
            Assert.Equal(exactTaggedScript.ScriptId, chimpsRow.ScriptChoices[1].ScriptId);
            Assert.Equal(exactUntaggedScript.ScriptId, chimpsRow.ScriptChoices[2].ScriptId);
            Assert.Equal(wrongModeScript.ScriptId, chimpsRow.ScriptChoices[3].ScriptId);
            Assert.DoesNotContain(chimpsRow.ScriptChoices, choice => choice.ScriptId == otherMapScript.ScriptId);
        }
        finally
        {
            Directory.Delete(rootDirectory, recursive: true);
        }
    }

    [Fact]
    public void Filters_FilterByDifficultyBindingStateAndMapSearch()
    {
        var rootDirectory = CreateRootDirectory();

        try
        {
            var service = CreateLibraryService(rootDirectory);
            var script = ImportBlackBorderScript(
                service,
                rootDirectory,
                GameMapType.DarkCastle,
                StageDifficulty.Hard,
                StageMode.CHIMPS,
                ["black-border"]);
            var chimpsSlotId = ManagedScriptSlotIdFactory.CreateBlackBorderSlotId(
                GameMapType.DarkCastle,
                StageDifficulty.Hard,
                StageMode.CHIMPS);
            service.SetBinding(chimpsSlotId, script.ScriptId);

            using var viewModel = CreateViewModel(service, BlackBorderMapCategory.Expert, GameMapType.DarkCastle);

            viewModel.SelectedDifficultyFilter = Assert.Single(
                viewModel.DifficultyFilterOptions,
                option => option.Code == StageDifficulty.Hard.ToString());
            Assert.Equal(7, viewModel.CurrentPageRows.Count);
            Assert.All(viewModel.CurrentPageRows, row => Assert.Equal(StageDifficulty.Hard, row.Difficulty));

            viewModel.SelectedBindingStateFilter = Assert.Single(
                viewModel.BindingStateFilterOptions,
                option => option.Code == "configured");
            Assert.Equal(1, viewModel.TotalPages);
            Assert.Equal(GameMapType.DarkCastle, viewModel.CurrentMap);
            var configuredRow = Assert.Single(viewModel.CurrentPageRows);
            Assert.Equal(chimpsSlotId, configuredRow.SlotId);

            viewModel.MapSearchText = "NoSuchMapName";
            Assert.Equal(0, viewModel.TotalPages);
            Assert.Empty(viewModel.CurrentPageRows);
            Assert.True(viewModel.ShowEmptyFilterState);
        }
        finally
        {
            Directory.Delete(rootDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task RefreshCommand_ReloadsNewScriptsWhilePreservingUnsavedDraft()
    {
        var rootDirectory = CreateRootDirectory();

        try
        {
            var service = CreateLibraryService(rootDirectory);
            var firstScript = ImportBlackBorderScript(
                service,
                rootDirectory,
                GameMapType.DarkCastle,
                StageDifficulty.Easy,
                StageMode.Standard,
                ["black-border"],
                "first");
            using var viewModel = CreateViewModel(service, BlackBorderMapCategory.Expert, GameMapType.DarkCastle);

            var slotId = ManagedScriptSlotIdFactory.CreateBlackBorderSlotId(
                GameMapType.DarkCastle,
                StageDifficulty.Easy,
                StageMode.Standard);
            var row = Assert.Single(viewModel.CurrentPageRows, item => item.SlotId == slotId);
            row.SelectedScript = Assert.Single(row.ScriptChoices, choice => choice.ScriptId == firstScript.ScriptId);
            Assert.True(viewModel.IsDirty);

            var secondScript = ImportBlackBorderScript(
                service,
                rootDirectory,
                GameMapType.DarkCastle,
                StageDifficulty.Easy,
                StageMode.Standard,
                ["black-border"],
                "second");

            await viewModel.RefreshCommand.ExecuteAsync(null);

            var refreshedRow = Assert.Single(viewModel.CurrentPageRows, item => item.SlotId == slotId);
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
            var script = ImportBlackBorderScript(
                service,
                rootDirectory,
                GameMapType.DarkCastle,
                StageDifficulty.Easy,
                StageMode.Standard,
                ["black-border"]);
            var viewModel = CreateViewModel(service, BlackBorderMapCategory.Expert, GameMapType.DarkCastle);
            var row = Assert.Single(viewModel.CurrentPageRows, item =>
                item.Difficulty == StageDifficulty.Easy && item.Mode == StageMode.Standard);

            row.SelectedScript = Assert.Single(row.ScriptChoices, choice => choice.ScriptId == script.ScriptId);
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
            using var viewModel = CreateViewModel(service, BlackBorderMapCategory.Expert, GameMapType.DarkCastle);
            Assert.True(viewModel.CanEdit);

            ChildSessionRuntimeState.Initialize(new InstanceLaunchOptions(
                BetterBtdInstanceRole.ChildSession,
                null,
                null));
            viewModel.RefreshWritableState();

            Assert.False(viewModel.CanEdit);
            Assert.False(viewModel.IsEditable);
            Assert.False(viewModel.ClearCurrentMapCommand.CanExecute(null));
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

    private static BlackBorderScriptBindingWindowViewModel CreateViewModel(
        ManagedScriptLibraryService service,
        BlackBorderMapCategory? initialCategory,
        GameMapType? initialMap)
    {
        return new BlackBorderScriptBindingWindowViewModel(
            LocalizationService.Instance,
            AppDialogService.Instance,
            service,
            initialCategory,
            initialMap,
            static () => { });
    }

    private static ManagedScriptAssetEntry ImportBlackBorderScript(
        ManagedScriptLibraryService service,
        string rootDirectory,
        GameMapType map,
        StageDifficulty difficulty,
        StageMode mode,
        IReadOnlyList<string> tags,
        string? fileStem = null)
    {
        var sourceFilePath = Path.Combine(rootDirectory, "source", $"{fileStem ?? $"{map}-{difficulty}-{mode}"}.btd");
        Directory.CreateDirectory(Path.GetDirectoryName(sourceFilePath)!);
        ScriptDocumentService.Instance.Save(sourceFilePath, new ScriptDocument
        {
            Metadata = new ScriptMetadataDocument
            {
                Map = map.ToString(),
                Difficulty = difficulty.ToString(),
                Mode = mode.ToString(),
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
        var rootDirectory = Path.Combine(Path.GetTempPath(), $"betterbtd-blackborder-binding-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(rootDirectory);
        return rootDirectory;
    }
}
