using System.Collections.ObjectModel;
using System.ComponentModel;
using BetterBTD.Models;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.GameElements;
using BetterBTD.Models.MyScripts;
using BetterBTD.Services.ChildSession;
using BetterBTD.Services.MyScripts;
using BetterBTD.Services.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterBTD.ViewModels;

public sealed partial class BlackBorderScriptBindingWindowViewModel : ObservableObject, IDisposable
{
    private const string FilterAllCode = "__all__";
    private const string FilterConfiguredOnlyCode = "configured";
    private const string FilterUnconfiguredOnlyCode = "unconfigured";

    private readonly LocalizationService _localizationService;
    private readonly AppDialogService _appDialogService;
    private readonly ManagedScriptLibraryService _managedScriptLibraryService;
    private readonly Action _closeWindow;
    private readonly Dictionary<string, string> _savedBindings = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _draftBindings = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<GameMapType, IReadOnlyList<BlackBorderSlotDescriptor>> _slotsByMap = [];
    private IReadOnlyList<ManagedScriptAssetEntry> _scripts = [];
    private Dictionary<GameMapType, IReadOnlyList<ManagedScriptAssetEntry>> _scriptsByMap = [];
    private List<GameMapType> _filteredMaps = [];
    private bool _isInitializing;
    private bool _isSynchronizingRows;
    private bool _isUpdatingSelection;
    private bool _isDisposed;

    [ObservableProperty]
    private BlackBorderCategoryTabViewModel? _selectedCategory;

    [ObservableProperty]
    private BlackBorderPageOptionViewModel? _selectedPageOption;

    [ObservableProperty]
    private LanguageOption? _selectedDifficultyFilter;

    [ObservableProperty]
    private LanguageOption? _selectedBindingStateFilter;

    [ObservableProperty]
    private string _mapSearchText = string.Empty;

    [ObservableProperty]
    private GameMapType? _currentMap;

    [ObservableProperty]
    private string _currentMapHeaderText = string.Empty;

    [ObservableProperty]
    private string _pageSummaryText = string.Empty;

    [ObservableProperty]
    private string _totalConfiguredText = string.Empty;

    [ObservableProperty]
    private int _currentPageNumber;

    [ObservableProperty]
    private int _totalPages;

    [ObservableProperty]
    private bool _hasCurrentPageRows;

    [ObservableProperty]
    private bool _isDirty;

    [ObservableProperty]
    private bool _isRefreshing;

    [ObservableProperty]
    private string _statusText = string.Empty;

    [ObservableProperty]
    private bool _canEdit;

    internal BlackBorderScriptBindingWindowViewModel(
        LocalizationService localizationService,
        AppDialogService appDialogService,
        ManagedScriptLibraryService managedScriptLibraryService,
        BlackBorderMapCategory? initialCategory,
        GameMapType? initialMap,
        Action closeWindow)
    {
        _localizationService = localizationService ?? throw new ArgumentNullException(nameof(localizationService));
        _appDialogService = appDialogService ?? throw new ArgumentNullException(nameof(appDialogService));
        _managedScriptLibraryService = managedScriptLibraryService ?? throw new ArgumentNullException(nameof(managedScriptLibraryService));
        _closeWindow = closeWindow ?? throw new ArgumentNullException(nameof(closeWindow));
        _canEdit = ChildSessionRuntimeState.CanPersistSharedData;

        SaveCommand = new RelayCommand(Save, CanSave);
        CloseCommand = new RelayCommand(_closeWindow);
        ClearCurrentMapCommand = new RelayCommand(ClearCurrentMap, CanClearCurrentMap);
        PreviousPageCommand = new RelayCommand(GoToPreviousPage, CanGoToPreviousPage);
        NextPageCommand = new RelayCommand(GoToNextPage, CanGoToNextPage);
        RefreshCommand = new AsyncRelayCommand(RefreshAsync, CanRefresh);

        BuildStaticCatalog();
        LoadInitial(initialCategory, initialMap);
        _localizationService.LanguageChanged += OnLanguageChanged;
    }

    public ObservableCollection<BlackBorderCategoryTabViewModel> Categories { get; } = [];

    public ObservableCollection<BlackBorderPageOptionViewModel> PageOptions { get; } = [];

    public ObservableCollection<LanguageOption> DifficultyFilterOptions { get; } = [];

    public ObservableCollection<LanguageOption> BindingStateFilterOptions { get; } = [];

    public ObservableCollection<BlackBorderScriptBindingRowViewModel> CurrentPageRows { get; } = [];

    public IRelayCommand SaveCommand { get; }

    public IRelayCommand CloseCommand { get; }

    public IRelayCommand ClearCurrentMapCommand { get; }

    public IRelayCommand PreviousPageCommand { get; }

    public IRelayCommand NextPageCommand { get; }

    public IAsyncRelayCommand RefreshCommand { get; }

    public bool IsEditable => CanEdit && !IsRefreshing;

    public bool ShowEmptyFilterState => !HasCurrentPageRows;

    public string WindowTitle => _localizationService.T("Tasks.BlackBorderBinding.WindowTitle");

    public string PageDescription => _localizationService.T("Tasks.BlackBorderBinding.Description");

    public string MapHeader => _localizationService.T("Tasks.CollectionBinding.Map");

    public string DifficultyHeader => _localizationService.T("Tasks.DifficultyLabel");

    public string ModeHeader => _localizationService.T("Tasks.ModeLabel");

    public string ScriptHeader => _localizationService.T("Tasks.CollectionBinding.Script");

    public string SearchPlaceholder => _localizationService.T("Tasks.Binding.SearchMapPlaceholder");

    public string DifficultyFilterLabel => _localizationService.T("Tasks.BlackBorderBinding.Filter.Difficulty");

    public string StatusFilterLabel => _localizationService.T("Tasks.BlackBorderBinding.Filter.Status");

    public string MapPageLabel => _localizationService.T("Tasks.BlackBorderBinding.MapPage");

    public string PreviousPageText => _localizationService.T("Tasks.BlackBorderBinding.PreviousPage");

    public string NextPageText => _localizationService.T("Tasks.BlackBorderBinding.NextPage");

    public string EmptyFilterText => _localizationService.T("Tasks.BlackBorderBinding.EmptyFilter");

    public string RefreshText => _localizationService.T("Tasks.Binding.Refresh");

    public string ClearCurrentMapText => _localizationService.T("Tasks.BlackBorderBinding.ClearCurrentMap");

    public string CancelText => _localizationService.T("Tasks.Dialog.Cancel");

    public string SaveText => _localizationService.T("Tasks.CollectionBinding.Save");

    partial void OnSelectedCategoryChanged(BlackBorderCategoryTabViewModel? value)
    {
        if (_isInitializing)
        {
            return;
        }

        RebuildFilteredPages(preferredMap: null);
        StatusText = BuildStatusText();
    }

    partial void OnSelectedPageOptionChanged(BlackBorderPageOptionViewModel? value)
    {
        if (_isInitializing || _isUpdatingSelection || value is null)
        {
            return;
        }

        var pageIndex = _filteredMaps.IndexOf(value.Map);
        if (pageIndex >= 0)
        {
            LoadPage(pageIndex);
        }
    }

    partial void OnSelectedDifficultyFilterChanged(LanguageOption? value)
    {
        if (_isInitializing || _isUpdatingSelection)
        {
            return;
        }

        RebuildFilteredPages(preferredMap: CurrentMap);
    }

    partial void OnSelectedBindingStateFilterChanged(LanguageOption? value)
    {
        if (_isInitializing || _isUpdatingSelection)
        {
            return;
        }

        RebuildFilteredPages(preferredMap: CurrentMap);
    }

    partial void OnMapSearchTextChanged(string value)
    {
        if (_isInitializing)
        {
            return;
        }

        RebuildFilteredPages(preferredMap: CurrentMap);
    }

    partial void OnHasCurrentPageRowsChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowEmptyFilterState));
    }

    partial void OnIsDirtyChanged(bool value)
    {
        SaveCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsRefreshingChanged(bool value)
    {
        OnPropertyChanged(nameof(IsEditable));
        SaveCommand.NotifyCanExecuteChanged();
        ClearCurrentMapCommand.NotifyCanExecuteChanged();
        RefreshCommand.NotifyCanExecuteChanged();
    }

    partial void OnCanEditChanged(bool value)
    {
        OnPropertyChanged(nameof(IsEditable));
        SaveCommand.NotifyCanExecuteChanged();
        ClearCurrentMapCommand.NotifyCanExecuteChanged();
        StatusText = BuildStatusText();
    }

    public void RefreshWritableState()
    {
        CanEdit = ChildSessionRuntimeState.CanPersistSharedData;
    }

    public bool ConfirmClose()
    {
        if (!IsDirty)
        {
            return true;
        }

        var result = _appDialogService.Show(new AppDialogRequest
        {
            Title = _localizationService.T("Tasks.BlackBorderBinding.Unsaved.Title"),
            Message = _localizationService.T("Tasks.BlackBorderBinding.Unsaved.Message"),
            PrimaryButtonText = SaveText,
            SecondaryButtonText = _localizationService.T("Tasks.CollectionBinding.Discard"),
            CloseButtonText = CancelText
        });

        if (result == AppDialogResult.Primary)
        {
            Save();
            return !IsDirty;
        }

        return result == AppDialogResult.Secondary;
    }

    public void Dispose()
    {
        _isDisposed = true;
        _localizationService.LanguageChanged -= OnLanguageChanged;
        ClearCurrentPageRowSubscriptions();
    }

    private void BuildStaticCatalog()
    {
        _slotsByMap.Clear();
        foreach (var map in GameElementCatalog.Maps)
        {
            var descriptors = new List<BlackBorderSlotDescriptor>(14);
            foreach (var difficulty in BlackBorderTaskCatalog.Difficulties)
            {
                foreach (var mode in BlackBorderTaskCatalog.GetModesForDifficulty(difficulty))
                {
                    descriptors.Add(new BlackBorderSlotDescriptor(
                        ManagedScriptSlotIdFactory.CreateBlackBorderSlotId(map.Type, difficulty, mode),
                        map.Type,
                        difficulty,
                        mode));
                }
            }

            _slotsByMap[map.Type] = descriptors;
        }
    }

    private void LoadInitial(BlackBorderMapCategory? initialCategory, GameMapType? initialMap)
    {
        _isInitializing = true;
        try
        {
            PopulateFilterOptions(null, null);

            Categories.Clear();
            foreach (var category in BlackBorderTaskCatalog.Categories)
            {
                Categories.Add(new BlackBorderCategoryTabViewModel(
                    category,
                    ResolveCategoryDisplayName(category)));
            }

            var snapshot = _managedScriptLibraryService.GetTaskBindingSnapshot(
                AutoTaskKind.BlackBorder,
                refreshMetadata: false);
            ApplySnapshotData(snapshot, preserveDirtyDrafts: false);

            var resolvedCategory = ResolveInitialCategory(initialCategory, initialMap);
            SelectedCategory = Categories.FirstOrDefault(item => item.Category == resolvedCategory)
                               ?? Categories.FirstOrDefault();
            RefreshAllCategoryCounts();
            RebuildFilteredPages(preferredMap: initialMap);
            IsDirty = false;
            StatusText = BuildStatusText();
        }
        finally
        {
            _isInitializing = false;
        }
    }

    private bool CanRefresh() => !IsRefreshing;

    private async Task RefreshAsync()
    {
        if (IsRefreshing || _isDisposed)
        {
            return;
        }

        IsRefreshing = true;
        StatusText = _localizationService.T("Tasks.Binding.Refreshing");
        try
        {
            var snapshot = await Task.Run(() =>
                _managedScriptLibraryService.GetTaskBindingSnapshot(
                    AutoTaskKind.BlackBorder,
                    refreshMetadata: true));
            if (_isDisposed)
            {
                return;
            }

            ApplySnapshotData(snapshot, preserveDirtyDrafts: true);
            RefreshAllCategoryCounts();
            RebuildFilteredPages(preferredMap: CurrentMap);
            UpdateDirtyState();
            StatusText = $"{_localizationService.T("Tasks.Binding.Refreshed")} - {BuildStatusText()}";
        }
        catch (Exception ex)
        {
            if (!_isDisposed)
            {
                StatusText = BuildStatusText();
                var error = UserFacingErrorService.Instance.TranslateException(ex);
                _appDialogService.Show(
                    UserFacingErrorService.Instance.BuildDialogRequest(
                        _localizationService.T("Tasks.Binding.RefreshFailed"),
                        error,
                        primaryButtonText: _localizationService.T("Tasks.Dialog.Ok")));
            }
        }
        finally
        {
            if (!_isDisposed)
            {
                IsRefreshing = false;
            }
        }
    }

    private void ApplySnapshotData(ManagedScriptLibrarySnapshot snapshot, bool preserveDirtyDrafts)
    {
        var previousSaved = new Dictionary<string, string>(_savedBindings, StringComparer.OrdinalIgnoreCase);
        var previousDrafts = new Dictionary<string, string>(_draftBindings, StringComparer.OrdinalIgnoreCase);

        _scripts = snapshot.Scripts;
        _scriptsByMap = TaskScriptBindingHelper.IndexScriptsByMap(_scripts);

        var snapshotBindings = snapshot.Slots
            .Where(slot => slot.Definition.TaskKind == AutoTaskKind.BlackBorder)
            .ToDictionary(
                slot => slot.Definition.SlotId,
                slot => slot.BoundScriptId,
                StringComparer.OrdinalIgnoreCase);

        _savedBindings.Clear();
        _draftBindings.Clear();
        foreach (var descriptor in _slotsByMap.Values.SelectMany(list => list))
        {
            snapshotBindings.TryGetValue(descriptor.SlotId, out var savedScriptId);
            savedScriptId ??= string.Empty;
            _savedBindings[descriptor.SlotId] = savedScriptId;

            var effectiveDraft = savedScriptId;
            if (preserveDirtyDrafts &&
                previousDrafts.TryGetValue(descriptor.SlotId, out var previousDraft))
            {
                previousSaved.TryGetValue(descriptor.SlotId, out var previousSavedValue);
                if (!string.Equals(previousDraft, previousSavedValue ?? string.Empty, StringComparison.OrdinalIgnoreCase))
                {
                    effectiveDraft = previousDraft;
                }
            }

            _draftBindings[descriptor.SlotId] = effectiveDraft;
        }
    }

    private void RebuildFilteredPages(GameMapType? preferredMap)
    {
        if (SelectedCategory is null)
        {
            _filteredMaps = [];
            PageOptions.Clear();
            SelectedPageOption = null;
            LoadPage(-1);
            return;
        }

        var query = MapSearchText?.Trim() ?? string.Empty;
        var difficultyFilter = ParseDifficultyFilter();
        var bindingStateFilter = SelectedBindingStateFilter?.Code ?? FilterAllCode;

        var categoryMaps = BlackBorderTaskCatalog.GetMapsByCategory(SelectedCategory.Category);
        _filteredMaps = [];
        foreach (var map in categoryMaps)
        {
            if (query.Length > 0)
            {
                var mapDisplayName = GameElementCatalog.GetMapDisplayName(map.Type);
                if (!mapDisplayName.Contains(query, StringComparison.CurrentCultureIgnoreCase) &&
                    !map.Type.ToString().Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
            }

            if (GetMatchingSlotsForMap(map.Type, difficultyFilter, bindingStateFilter).Count == 0)
            {
                continue;
            }

            _filteredMaps.Add(map.Type);
        }

        TotalPages = _filteredMaps.Count;

        _isUpdatingSelection = true;
        try
        {
            PageOptions.Clear();
            for (var index = 0; index < _filteredMaps.Count; index++)
            {
                var map = _filteredMaps[index];
                PageOptions.Add(new BlackBorderPageOptionViewModel(
                    map,
                    index + 1,
                    FormatPageOptionText(map, index + 1)));
            }
        }
        finally
        {
            _isUpdatingSelection = false;
        }

        if (_filteredMaps.Count == 0)
        {
            LoadPage(-1);
            return;
        }

        var targetIndex = preferredMap is not null
            ? _filteredMaps.IndexOf(preferredMap.Value)
            : 0;
        if (targetIndex < 0)
        {
            targetIndex = 0;
        }

        LoadPage(targetIndex);
    }

    private void LoadPage(int pageIndex)
    {
        ClearCurrentPageRowSubscriptions();
        CurrentPageRows.Clear();

        if (pageIndex < 0 || pageIndex >= _filteredMaps.Count)
        {
            CurrentMap = null;
            CurrentPageNumber = 0;
            HasCurrentPageRows = false;
            CurrentMapHeaderText = string.Empty;
            PageSummaryText = string.Format(
                _localizationService.T("Tasks.BlackBorderBinding.PageSummary"),
                0,
                0);
            _isUpdatingSelection = true;
            try
            {
                SelectedPageOption = null;
            }
            finally
            {
                _isUpdatingSelection = false;
            }

            NotifyPaginationCommandsChanged();
            ClearCurrentMapCommand.NotifyCanExecuteChanged();
            return;
        }

        var map = _filteredMaps[pageIndex];
        CurrentMap = map;
        CurrentPageNumber = pageIndex + 1;

        var difficultyFilter = ParseDifficultyFilter();
        var bindingStateFilter = SelectedBindingStateFilter?.Code ?? FilterAllCode;
        var slots = GetMatchingSlotsForMap(map, difficultyFilter, bindingStateFilter);
        var mapDisplayName = GameElementCatalog.GetMapDisplayName(map);

        _isSynchronizingRows = true;
        try
        {
            foreach (var slot in slots)
            {
                _draftBindings.TryGetValue(slot.SlotId, out var draftScriptId);
                draftScriptId ??= string.Empty;
                var isBroken = draftScriptId.Length > 0 &&
                               _scripts.All(script => !string.Equals(script.ScriptId, draftScriptId, StringComparison.OrdinalIgnoreCase));
                var choices = TaskScriptBindingHelper.BuildBlackBorderScriptChoices(
                    _scriptsByMap,
                    slot.Map,
                    slot.Difficulty,
                    slot.Mode,
                    draftScriptId,
                    isBroken,
                    _localizationService);
                var selectedChoice = TaskScriptBindingHelper.SelectChoice(choices, draftScriptId);

                var row = new BlackBorderScriptBindingRowViewModel(
                    slot.SlotId,
                    slot.Map,
                    slot.Difficulty,
                    slot.Mode,
                    mapDisplayName,
                    GameElementCatalog.GetStageDifficultyDisplayName(slot.Difficulty),
                    GameElementCatalog.GetStageModeDisplayName(slot.Mode),
                    choices,
                    selectedChoice);
                row.PropertyChanged += OnRowPropertyChanged;
                CurrentPageRows.Add(row);
            }
        }
        finally
        {
            _isSynchronizingRows = false;
        }

        HasCurrentPageRows = CurrentPageRows.Count > 0;

        _isUpdatingSelection = true;
        try
        {
            SelectedPageOption = pageIndex < PageOptions.Count ? PageOptions[pageIndex] : null;
        }
        finally
        {
            _isUpdatingSelection = false;
        }

        RefreshCurrentMapSummary();
        PageSummaryText = string.Format(
            _localizationService.T("Tasks.BlackBorderBinding.PageSummary"),
            CurrentPageNumber,
            TotalPages);
        NotifyPaginationCommandsChanged();
        ClearCurrentMapCommand.NotifyCanExecuteChanged();
    }

    private List<BlackBorderSlotDescriptor> GetMatchingSlotsForMap(
        GameMapType map,
        StageDifficulty? difficultyFilter,
        string bindingStateFilter)
    {
        if (!_slotsByMap.TryGetValue(map, out var allMapSlots))
        {
            return [];
        }

        var result = new List<BlackBorderSlotDescriptor>(allMapSlots.Count);
        foreach (var slot in allMapSlots)
        {
            if (difficultyFilter is not null && slot.Difficulty != difficultyFilter.Value)
            {
                continue;
            }

            _draftBindings.TryGetValue(slot.SlotId, out var boundScriptId);
            var isConfigured = !string.IsNullOrWhiteSpace(boundScriptId);
            if (string.Equals(bindingStateFilter, FilterConfiguredOnlyCode, StringComparison.OrdinalIgnoreCase) && !isConfigured)
            {
                continue;
            }

            if (string.Equals(bindingStateFilter, FilterUnconfiguredOnlyCode, StringComparison.OrdinalIgnoreCase) && isConfigured)
            {
                continue;
            }

            result.Add(slot);
        }

        return result;
    }

    private bool CanGoToPreviousPage() => CurrentPageNumber > 1;

    private void GoToPreviousPage()
    {
        if (CanGoToPreviousPage())
        {
            LoadPage(CurrentPageNumber - 2);
        }
    }

    private bool CanGoToNextPage() => CurrentPageNumber > 0 && CurrentPageNumber < TotalPages;

    private void GoToNextPage()
    {
        if (CanGoToNextPage())
        {
            LoadPage(CurrentPageNumber);
        }
    }

    private bool CanSave() => CanEdit && !IsRefreshing && IsDirty;

    private void Save()
    {
        try
        {
            var changedBindings = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in _draftBindings)
            {
                _savedBindings.TryGetValue(entry.Key, out var savedScriptId);
                if (!string.Equals(savedScriptId ?? string.Empty, entry.Value, StringComparison.OrdinalIgnoreCase))
                {
                    changedBindings[entry.Key] = entry.Value;
                }
            }

            if (changedBindings.Count > 0)
            {
                _managedScriptLibraryService.SetTaskBindings(AutoTaskKind.BlackBorder, changedBindings);
                foreach (var entry in changedBindings)
                {
                    _savedBindings[entry.Key] = entry.Value ?? string.Empty;
                }
            }

            IsDirty = false;
            StatusText = _localizationService.T("Tasks.BlackBorderBinding.Saved");
        }
        catch (Exception ex)
        {
            var error = UserFacingErrorService.Instance.TranslateException(ex);
            _appDialogService.Show(
                UserFacingErrorService.Instance.BuildDialogRequest(
                    _localizationService.T("Tasks.BlackBorderBinding.SaveFailed"),
                    error,
                    primaryButtonText: _localizationService.T("Tasks.Dialog.Ok")));
        }
    }

    private bool CanClearCurrentMap()
    {
        if (!CanEdit || IsRefreshing || CurrentMap is null)
        {
            return false;
        }

        return _slotsByMap.TryGetValue(CurrentMap.Value, out var mapSlots) &&
               mapSlots.Any(slot => _draftBindings.TryGetValue(slot.SlotId, out var scriptId) &&
                                    !string.IsNullOrWhiteSpace(scriptId));
    }

    private void ClearCurrentMap()
    {
        if (CurrentMap is null || !_slotsByMap.TryGetValue(CurrentMap.Value, out var mapSlots))
        {
            return;
        }

        var mapDisplayName = GameElementCatalog.GetMapDisplayName(CurrentMap.Value);
        var result = _appDialogService.Show(new AppDialogRequest
        {
            Title = _localizationService.T("Tasks.BlackBorderBinding.ClearMapConfirm.Title"),
            Message = string.Format(
                _localizationService.T("Tasks.BlackBorderBinding.ClearMapConfirm.Message"),
                mapDisplayName),
            PrimaryButtonText = ClearCurrentMapText,
            SecondaryButtonText = CancelText
        });
        if (result != AppDialogResult.Primary)
        {
            return;
        }

        foreach (var slot in mapSlots)
        {
            _draftBindings[slot.SlotId] = string.Empty;
        }

        _isSynchronizingRows = true;
        try
        {
            foreach (var row in CurrentPageRows)
            {
                row.SelectedScript = row.ScriptChoices[0];
            }
        }
        finally
        {
            _isSynchronizingRows = false;
        }

        RefreshCountsAfterEdit();
    }

    private void OnRowPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_isSynchronizingRows ||
            sender is not BlackBorderScriptBindingRowViewModel row ||
            e.PropertyName != nameof(BlackBorderScriptBindingRowViewModel.SelectedScript))
        {
            return;
        }

        _draftBindings[row.SlotId] = row.SelectedScript?.ScriptId ?? string.Empty;
        RefreshCountsAfterEdit();
    }

    private void RefreshCountsAfterEdit()
    {
        RefreshAllCategoryCounts();
        RefreshCurrentMapSummary();
        if (CurrentMap is not null && SelectedPageOption is not null)
        {
            SelectedPageOption.DisplayText = FormatPageOptionText(CurrentMap.Value, SelectedPageOption.PageNumber);
        }

        UpdateDirtyState();
        StatusText = BuildStatusText();
        ClearCurrentMapCommand.NotifyCanExecuteChanged();
    }

    private void RefreshAllCategoryCounts()
    {
        var totalConfigured = 0;
        var totalSlots = 0;

        foreach (var categoryTab in Categories)
        {
            var categoryConfigured = 0;
            var categoryTotal = 0;
            foreach (var map in BlackBorderTaskCatalog.GetMapsByCategory(categoryTab.Category))
            {
                if (!_slotsByMap.TryGetValue(map.Type, out var mapSlots))
                {
                    continue;
                }

                categoryTotal += mapSlots.Count;
                foreach (var slot in mapSlots)
                {
                    if (_draftBindings.TryGetValue(slot.SlotId, out var scriptId) &&
                        !string.IsNullOrWhiteSpace(scriptId))
                    {
                        categoryConfigured++;
                    }
                }
            }

            categoryTab.ConfiguredCountText = string.Format(
                _localizationService.T("Tasks.CollectionBinding.ConfiguredCount"),
                categoryConfigured,
                categoryTotal);
            totalConfigured += categoryConfigured;
            totalSlots += categoryTotal;
        }

        TotalConfiguredText = string.Format(
            _localizationService.T("Tasks.BlackBorderBinding.TotalConfigured"),
            totalConfigured,
            totalSlots);
    }

    private void RefreshCurrentMapSummary()
    {
        if (CurrentMap is null || !_slotsByMap.TryGetValue(CurrentMap.Value, out var mapSlots))
        {
            CurrentMapHeaderText = string.Empty;
            return;
        }

        var configuredCount = mapSlots.Count(slot =>
            _draftBindings.TryGetValue(slot.SlotId, out var scriptId) &&
            !string.IsNullOrWhiteSpace(scriptId));
        CurrentMapHeaderText = string.Format(
            _localizationService.T("Tasks.BlackBorderBinding.CurrentMapProgress"),
            GameElementCatalog.GetMapDisplayName(CurrentMap.Value),
            configuredCount,
            mapSlots.Count);
    }

    private string FormatPageOptionText(GameMapType map, int pageNumber)
    {
        var total = _slotsByMap.TryGetValue(map, out var mapSlots) ? mapSlots.Count : 0;
        var configured = mapSlots?.Count(slot =>
            _draftBindings.TryGetValue(slot.SlotId, out var scriptId) &&
            !string.IsNullOrWhiteSpace(scriptId)) ?? 0;
        return $"{pageNumber}. {GameElementCatalog.GetMapDisplayName(map)} ({configured}/{total})";
    }

    private void UpdateDirtyState()
    {
        IsDirty = _draftBindings.Any(entry =>
            !_savedBindings.TryGetValue(entry.Key, out var savedScriptId) ||
            !string.Equals(savedScriptId, entry.Value, StringComparison.OrdinalIgnoreCase));
    }

    private string BuildStatusText()
    {
        if (SelectedCategory is null)
        {
            return TotalConfiguredText;
        }

        var summary = $"{SelectedCategory.DisplayName} {SelectedCategory.ConfiguredCountText} · {TotalConfiguredText}";
        return CanEdit
            ? summary
            : $"{_localizationService.T("Tasks.CollectionBinding.ReadOnly")} - {summary}";
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        var previousDifficultyCode = SelectedDifficultyFilter?.Code;
        var previousBindingStateCode = SelectedBindingStateFilter?.Code;

        _isUpdatingSelection = true;
        try
        {
            PopulateFilterOptions(previousDifficultyCode, previousBindingStateCode);
            foreach (var categoryTab in Categories)
            {
                categoryTab.DisplayName = ResolveCategoryDisplayName(categoryTab.Category);
            }
        }
        finally
        {
            _isUpdatingSelection = false;
        }

        RefreshAllCategoryCounts();
        RebuildFilteredPages(preferredMap: CurrentMap);
        RaiseLocalizedProperties();
        StatusText = BuildStatusText();
    }

    private void PopulateFilterOptions(string? previousDifficultyCode, string? previousBindingStateCode)
    {
        DifficultyFilterOptions.Clear();
        DifficultyFilterOptions.Add(new LanguageOption
        {
            Code = FilterAllCode,
            DisplayName = _localizationService.T("Tasks.Map.All")
        });
        foreach (var difficulty in BlackBorderTaskCatalog.Difficulties)
        {
            DifficultyFilterOptions.Add(new LanguageOption
            {
                Code = difficulty.ToString(),
                DisplayName = GameElementCatalog.GetStageDifficultyDisplayName(difficulty)
            });
        }

        SelectedDifficultyFilter = DifficultyFilterOptions.FirstOrDefault(option =>
                                       string.Equals(option.Code, previousDifficultyCode, StringComparison.OrdinalIgnoreCase))
                                   ?? DifficultyFilterOptions[0];

        BindingStateFilterOptions.Clear();
        BindingStateFilterOptions.Add(new LanguageOption
        {
            Code = FilterAllCode,
            DisplayName = _localizationService.T("Tasks.Map.All")
        });
        BindingStateFilterOptions.Add(new LanguageOption
        {
            Code = FilterConfiguredOnlyCode,
            DisplayName = _localizationService.T("Tasks.BlackBorderBinding.Filter.Configured")
        });
        BindingStateFilterOptions.Add(new LanguageOption
        {
            Code = FilterUnconfiguredOnlyCode,
            DisplayName = _localizationService.T("Tasks.BlackBorderBinding.Filter.Unconfigured")
        });

        SelectedBindingStateFilter = BindingStateFilterOptions.FirstOrDefault(option =>
                                         string.Equals(option.Code, previousBindingStateCode, StringComparison.OrdinalIgnoreCase))
                                     ?? BindingStateFilterOptions[0];
    }

    private StageDifficulty? ParseDifficultyFilter()
    {
        var code = SelectedDifficultyFilter?.Code;
        if (string.IsNullOrWhiteSpace(code) ||
            string.Equals(code, FilterAllCode, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return Enum.TryParse<StageDifficulty>(code, ignoreCase: true, out var difficulty)
            ? difficulty
            : null;
    }

    private BlackBorderMapCategory ResolveInitialCategory(
        BlackBorderMapCategory? initialCategory,
        GameMapType? initialMap)
    {
        if (initialMap is not null)
        {
            var mapDefinition = GameElementCatalog.Maps.FirstOrDefault(map => map.Type == initialMap.Value);
            if (mapDefinition is not null)
            {
                return mapDefinition.Tier switch
                {
                    MapDifficultyTier.Beginner => BlackBorderMapCategory.Beginner,
                    MapDifficultyTier.Intermediate => BlackBorderMapCategory.Intermediate,
                    MapDifficultyTier.Advanced => BlackBorderMapCategory.Advanced,
                    MapDifficultyTier.Expert => BlackBorderMapCategory.Expert,
                    _ => BlackBorderMapCategory.Beginner
                };
            }
        }

        return initialCategory ?? BlackBorderMapCategory.Beginner;
    }

    private string ResolveCategoryDisplayName(BlackBorderMapCategory category)
    {
        return _localizationService.T($"Tasks.BlackBorderCategory.{category}");
    }

    private void ClearCurrentPageRowSubscriptions()
    {
        foreach (var row in CurrentPageRows)
        {
            row.PropertyChanged -= OnRowPropertyChanged;
        }
    }

    private void NotifyPaginationCommandsChanged()
    {
        PreviousPageCommand.NotifyCanExecuteChanged();
        NextPageCommand.NotifyCanExecuteChanged();
    }

    private void RaiseLocalizedProperties()
    {
        OnPropertyChanged(nameof(WindowTitle));
        OnPropertyChanged(nameof(PageDescription));
        OnPropertyChanged(nameof(MapHeader));
        OnPropertyChanged(nameof(DifficultyHeader));
        OnPropertyChanged(nameof(ModeHeader));
        OnPropertyChanged(nameof(ScriptHeader));
        OnPropertyChanged(nameof(SearchPlaceholder));
        OnPropertyChanged(nameof(DifficultyFilterLabel));
        OnPropertyChanged(nameof(StatusFilterLabel));
        OnPropertyChanged(nameof(MapPageLabel));
        OnPropertyChanged(nameof(PreviousPageText));
        OnPropertyChanged(nameof(NextPageText));
        OnPropertyChanged(nameof(EmptyFilterText));
        OnPropertyChanged(nameof(RefreshText));
        OnPropertyChanged(nameof(ClearCurrentMapText));
        OnPropertyChanged(nameof(CancelText));
        OnPropertyChanged(nameof(SaveText));
    }

    private sealed record BlackBorderSlotDescriptor(
        string SlotId,
        GameMapType Map,
        StageDifficulty Difficulty,
        StageMode Mode);
}

public sealed partial class BlackBorderCategoryTabViewModel : ObservableObject
{
    [ObservableProperty]
    private string _displayName;

    [ObservableProperty]
    private string _configuredCountText = string.Empty;

    public BlackBorderCategoryTabViewModel(BlackBorderMapCategory category, string displayName)
    {
        Category = category;
        _displayName = displayName;
    }

    public BlackBorderMapCategory Category { get; }
}

public sealed partial class BlackBorderPageOptionViewModel : ObservableObject
{
    [ObservableProperty]
    private string _displayText;

    public BlackBorderPageOptionViewModel(GameMapType map, int pageNumber, string displayText)
    {
        Map = map;
        PageNumber = pageNumber;
        _displayText = displayText;
    }

    public GameMapType Map { get; }

    public int PageNumber { get; }
}

public sealed partial class BlackBorderScriptBindingRowViewModel : ObservableObject
{
    [ObservableProperty]
    private string _mapDisplayName;

    [ObservableProperty]
    private string _difficultyDisplayName;

    [ObservableProperty]
    private string _modeDisplayName;

    [ObservableProperty]
    private TaskScriptChoiceViewModel? _selectedScript;

    public BlackBorderScriptBindingRowViewModel(
        string slotId,
        GameMapType map,
        StageDifficulty difficulty,
        StageMode mode,
        string mapDisplayName,
        string difficultyDisplayName,
        string modeDisplayName,
        ObservableCollection<TaskScriptChoiceViewModel> scriptChoices,
        TaskScriptChoiceViewModel selectedScript)
    {
        SlotId = slotId;
        Map = map;
        Difficulty = difficulty;
        Mode = mode;
        _mapDisplayName = mapDisplayName;
        _difficultyDisplayName = difficultyDisplayName;
        _modeDisplayName = modeDisplayName;
        ScriptChoices = scriptChoices;
        _selectedScript = selectedScript;
    }

    public string SlotId { get; }

    public GameMapType Map { get; }

    public StageDifficulty Difficulty { get; }

    public StageMode Mode { get; }

    public ObservableCollection<TaskScriptChoiceViewModel> ScriptChoices { get; }
}
