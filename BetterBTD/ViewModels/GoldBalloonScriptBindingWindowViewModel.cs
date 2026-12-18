using System.Collections.ObjectModel;
using System.ComponentModel;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.GameElements;
using BetterBTD.Models.MyScripts;
using BetterBTD.Services.ChildSession;
using BetterBTD.Services.MyScripts;
using BetterBTD.Services.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterBTD.ViewModels;

public sealed partial class GoldBalloonScriptBindingWindowViewModel : ObservableObject, IDisposable
{
    private readonly AutoTaskKind _taskKind;
    private bool IsMonkeyXp => _taskKind == AutoTaskKind.MonkeyXp;
    private string BindingText(string key) => _localizationService.T(
        IsMonkeyXp ? $"Tasks.MonkeyXpBinding.{key}" : $"Tasks.GoldBalloonBinding.{key}");

    private readonly LocalizationService _localizationService;
    private readonly AppDialogService _appDialogService;
    private readonly ManagedScriptLibraryService _managedScriptLibraryService;
    private readonly Action _closeWindow;
    private readonly Dictionary<string, string> _savedBindings = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<GoldBalloonScriptBindingRowViewModel> _allRows = [];
    private IReadOnlyList<ManagedScriptAssetEntry> _scripts = [];
    private Dictionary<GameMapType, IReadOnlyList<ManagedScriptAssetEntry>> _scriptsByMap = [];
    private bool _isSynchronizingRows;
    private bool _isDisposed;

    [ObservableProperty]
    private bool _isDirty;

    [ObservableProperty]
    private bool _isRefreshing;

    [ObservableProperty]
    private string _statusText = string.Empty;

    [ObservableProperty]
    private string _configuredCountText = string.Empty;

    [ObservableProperty]
    private string _mapSearchText = string.Empty;

    [ObservableProperty]
    private bool _canEdit;

    internal GoldBalloonScriptBindingWindowViewModel(
        LocalizationService localizationService,
        AppDialogService appDialogService,
        ManagedScriptLibraryService managedScriptLibraryService,
        Action closeWindow,
        AutoTaskKind taskKind = AutoTaskKind.GoldBalloon)
    {
        _taskKind = taskKind;
        _localizationService = localizationService ?? throw new ArgumentNullException(nameof(localizationService));
        _appDialogService = appDialogService ?? throw new ArgumentNullException(nameof(appDialogService));
        _managedScriptLibraryService = managedScriptLibraryService ?? throw new ArgumentNullException(nameof(managedScriptLibraryService));
        _closeWindow = closeWindow ?? throw new ArgumentNullException(nameof(closeWindow));
        _canEdit = ChildSessionRuntimeState.CanPersistSharedData;

        SaveCommand = new RelayCommand(Save, CanSave);
        CloseCommand = new RelayCommand(_closeWindow);
        ClearAllCommand = new RelayCommand(ClearAll, CanClearAll);
        RefreshCommand = new AsyncRelayCommand(RefreshAsync, CanRefresh);

        LoadInitial();
        _localizationService.LanguageChanged += OnLanguageChanged;
    }

    public ObservableCollection<GoldBalloonScriptBindingRowViewModel> Rows { get; } = [];

    public IRelayCommand SaveCommand { get; }

    public IRelayCommand CloseCommand { get; }

    public IRelayCommand ClearAllCommand { get; }

    public IAsyncRelayCommand RefreshCommand { get; }

    public bool IsEditable => CanEdit && !IsRefreshing;

    public string WindowTitle => BindingText("WindowTitle");

    public string PageDescription => BindingText("Description");

    public string MapHeader => IsMonkeyXp ? BindingText("Monkey") : _localizationService.T("Tasks.CollectionBinding.Map");

    public string ScriptHeader => _localizationService.T("Tasks.CollectionBinding.Script");

    public string SearchPlaceholder => IsMonkeyXp ? BindingText("Search") : _localizationService.T("Tasks.Binding.SearchMapPlaceholder");

    public string RefreshText => _localizationService.T("Tasks.Binding.Refresh");

    public string ClearAllText => BindingText("ClearAll");

    public string CancelText => _localizationService.T("Tasks.Dialog.Cancel");

    public string SaveText => _localizationService.T("Tasks.CollectionBinding.Save");

    partial void OnIsDirtyChanged(bool value)
    {
        SaveCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsRefreshingChanged(bool value)
    {
        OnPropertyChanged(nameof(IsEditable));
        SaveCommand.NotifyCanExecuteChanged();
        ClearAllCommand.NotifyCanExecuteChanged();
        RefreshCommand.NotifyCanExecuteChanged();
    }

    partial void OnCanEditChanged(bool value)
    {
        OnPropertyChanged(nameof(IsEditable));
        SaveCommand.NotifyCanExecuteChanged();
        ClearAllCommand.NotifyCanExecuteChanged();
        StatusText = BuildStatusText();
    }

    partial void OnMapSearchTextChanged(string value)
    {
        RebuildVisibleRows();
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
            Title = BindingText("Unsaved.Title"),
            Message = BindingText("Unsaved.Message"),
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
        foreach (var row in _allRows)
        {
            row.PropertyChanged -= OnRowPropertyChanged;
        }
    }

    private void LoadInitial()
    {
        var snapshot = _managedScriptLibraryService.GetTaskBindingSnapshot(
            _taskKind,
            refreshMetadata: false);
        ApplySnapshot(snapshot, preserveDirtyDrafts: false);
        IsDirty = false;
        StatusText = BuildStatusText();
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
                    _taskKind,
                    refreshMetadata: true));
            if (_isDisposed)
            {
                return;
            }

            ApplySnapshot(snapshot, preserveDirtyDrafts: true);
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

    private void ApplySnapshot(ManagedScriptLibrarySnapshot snapshot, bool preserveDirtyDrafts)
    {
        var previousSaved = new Dictionary<string, string>(_savedBindings, StringComparer.OrdinalIgnoreCase);
        var previousDrafts = _allRows.ToDictionary(
            row => row.SlotId,
            row => row.SelectedScript?.ScriptId ?? string.Empty,
            StringComparer.OrdinalIgnoreCase);

        _scripts = IsMonkeyXp
            ? snapshot.Scripts.Where(script => script.Difficulty == StageDifficulty.Easy &&
                                              script.Mode == StageMode.Standard &&
                                              script.Hero == HeroType.Quincy).ToList()
            : snapshot.Scripts;
        _scriptsByMap = TaskScriptBindingHelper.IndexScriptsByMap(_scripts);

        var taskSlots = snapshot.Slots
            .Where(slot => slot.Definition.TaskKind == _taskKind)
            .ToList();

        _savedBindings.Clear();
        foreach (var slot in taskSlots)
        {
            _savedBindings[slot.Definition.SlotId] = slot.BoundScriptId;
        }

        foreach (var row in _allRows)
        {
            row.PropertyChanged -= OnRowPropertyChanged;
        }
        _allRows.Clear();

        _isSynchronizingRows = true;
        try
        {
            var orderedSlots = taskSlots
                .Select(slot =>
                {
                    var hasMap = TryGetSlotMap(slot.Definition, out var parsedMap);
                    var mapDisplayName = IsMonkeyXp
                        ? GetMonkeyName(slot.Definition.SlotId)
                        : hasMap ? GameElementCatalog.GetMapDisplayName(parsedMap) : slot.Definition.DisplayName;
                    return (Slot: slot, Map: hasMap ? parsedMap : (GameMapType?)null, DisplayName: mapDisplayName);
                })
                .OrderBy(item => item.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                .ToList();

            foreach (var item in orderedSlots)
            {
                var slotId = item.Slot.Definition.SlotId;
                var effectiveScriptId = item.Slot.BoundScriptId;
                if (preserveDirtyDrafts &&
                    previousDrafts.TryGetValue(slotId, out var draftScriptId))
                {
                    previousSaved.TryGetValue(slotId, out var oldSavedScriptId);
                    if (!string.Equals(draftScriptId, oldSavedScriptId ?? string.Empty, StringComparison.OrdinalIgnoreCase))
                    {
                        effectiveScriptId = draftScriptId;
                    }
                }

                var isBroken = effectiveScriptId.Length > 0 &&
                               _scripts.All(script => !string.Equals(script.ScriptId, effectiveScriptId, StringComparison.OrdinalIgnoreCase));
                var choices = TaskScriptBindingHelper.BuildMapScriptChoices(
                    _scriptsByMap,
                    item.Map,
                    IsMonkeyXp ? "monkey-xp" : "gold-balloon",
                    effectiveScriptId,
                    isBroken,
                    _localizationService);
                SetDefaultLabel(choices, item.Map);
                var selectedChoice = TaskScriptBindingHelper.SelectChoice(choices, effectiveScriptId);
                var row = new GoldBalloonScriptBindingRowViewModel(
                    slotId,
                    item.Map,
                    item.DisplayName,
                    choices,
                    selectedChoice);
                row.PropertyChanged += OnRowPropertyChanged;
                _allRows.Add(row);
            }
        }
        finally
        {
            _isSynchronizingRows = false;
        }

        RebuildVisibleRows();
        RefreshConfiguredCount();
        ClearAllCommand.NotifyCanExecuteChanged();
    }

    private static string GetMonkeyName(string slotId)
    {
        var id = slotId[(slotId.LastIndexOf('/') + 1)..];
        return GameElementCatalog.GetMonkeyTowerDisplayName(Enum.Parse<MonkeyTowerType>(id));
    }

    private void SetDefaultLabel(ObservableCollection<TaskScriptChoiceViewModel> choices, GameMapType? map)
    {
        if (IsMonkeyXp && map.HasValue)
        {
            choices[0] = choices[0] with
            {
                DisplayText = $"{BindingText("BuiltIn")} ({GameElementCatalog.GetMapDisplayName(map.Value)})"
            };
        }
    }

    private void RebuildVisibleRows()
    {
        var query = MapSearchText?.Trim() ?? string.Empty;
        Rows.Clear();
        foreach (var row in _allRows)
        {
            if (query.Length == 0 ||
                row.MapDisplayName.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                (IsMonkeyXp && row.SlotId.Contains(query, StringComparison.OrdinalIgnoreCase)) ||
                (row.Map is not null &&
                 (row.Map.Value.ToString().Contains(query, StringComparison.OrdinalIgnoreCase) ||
                  GameElementCatalog.GetMapDisplayName(row.Map.Value).Contains(query, StringComparison.CurrentCultureIgnoreCase))))
            {
                Rows.Add(row);
            }
        }
    }

    private bool CanSave() => CanEdit && !IsRefreshing && IsDirty;

    private void Save()
    {
        try
        {
            var bindings = _allRows.ToDictionary(
                row => row.SlotId,
                row => (string?)row.SelectedScript?.ScriptId,
                StringComparer.OrdinalIgnoreCase);
            _managedScriptLibraryService.SetTaskBindings(_taskKind, bindings);

            _savedBindings.Clear();
            foreach (var binding in bindings)
            {
                _savedBindings[binding.Key] = binding.Value ?? string.Empty;
            }

            IsDirty = false;
            StatusText = BindingText("Saved");
        }
        catch (Exception ex)
        {
            var error = UserFacingErrorService.Instance.TranslateException(ex);
            _appDialogService.Show(
                UserFacingErrorService.Instance.BuildDialogRequest(
                    BindingText("SaveFailed"),
                    error,
                    primaryButtonText: _localizationService.T("Tasks.Dialog.Ok")));
        }
    }

    private bool CanClearAll()
    {
        return CanEdit &&
               !IsRefreshing &&
               _allRows.Any(row => !string.IsNullOrWhiteSpace(row.SelectedScript?.ScriptId));
    }

    private void ClearAll()
    {
        var result = _appDialogService.Show(new AppDialogRequest
        {
            Title = BindingText("ClearConfirm.Title"),
            Message = BindingText("ClearConfirm.Message"),
            PrimaryButtonText = ClearAllText,
            SecondaryButtonText = CancelText
        });
        if (result != AppDialogResult.Primary)
        {
            return;
        }

        _isSynchronizingRows = true;
        try
        {
            foreach (var row in _allRows)
            {
                row.SelectedScript = row.ScriptChoices[0];
            }
        }
        finally
        {
            _isSynchronizingRows = false;
        }

        RefreshConfiguredCount();
        UpdateDirtyState();
        StatusText = BuildStatusText();
        ClearAllCommand.NotifyCanExecuteChanged();
    }

    private void OnRowPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_isSynchronizingRows ||
            sender is not GoldBalloonScriptBindingRowViewModel ||
            e.PropertyName != nameof(GoldBalloonScriptBindingRowViewModel.SelectedScript))
        {
            return;
        }

        RefreshConfiguredCount();
        UpdateDirtyState();
        StatusText = BuildStatusText();
        ClearAllCommand.NotifyCanExecuteChanged();
    }

    private void UpdateDirtyState()
    {
        IsDirty = _allRows.Any(row =>
            !_savedBindings.TryGetValue(row.SlotId, out var savedScriptId) ||
            !string.Equals(savedScriptId, row.SelectedScript?.ScriptId ?? string.Empty, StringComparison.OrdinalIgnoreCase));
    }

    private void RefreshConfiguredCount()
    {
        var configuredCount = _allRows.Count(row => !string.IsNullOrWhiteSpace(row.SelectedScript?.ScriptId));
        ConfiguredCountText = string.Format(
            IsMonkeyXp ? BindingText("Overrides") : _localizationService.T("Tasks.CollectionBinding.ConfiguredCount"),
            configuredCount,
            _allRows.Count);
    }

    private string BuildStatusText()
    {
        return CanEdit
            ? ConfiguredCountText
            : $"{_localizationService.T("Tasks.CollectionBinding.ReadOnly")} - {ConfiguredCountText}";
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        _isSynchronizingRows = true;
        try
        {
            foreach (var row in _allRows)
            {
                var selectedScriptId = row.SelectedScript?.ScriptId ?? string.Empty;
                if (IsMonkeyXp)
                {
                    row.MapDisplayName = GetMonkeyName(row.SlotId);
                }
                else if (row.Map is not null)
                {
                    row.MapDisplayName = GameElementCatalog.GetMapDisplayName(row.Map.Value);
                }

                var isBroken = selectedScriptId.Length > 0 &&
                               _scripts.All(script => !string.Equals(script.ScriptId, selectedScriptId, StringComparison.OrdinalIgnoreCase));
                var choices = TaskScriptBindingHelper.BuildMapScriptChoices(
                    _scriptsByMap,
                    row.Map,
                    IsMonkeyXp ? "monkey-xp" : "gold-balloon",
                    selectedScriptId,
                    isBroken,
                    _localizationService);
                SetDefaultLabel(choices, row.Map);
                row.ScriptChoices.Clear();
                foreach (var choice in choices)
                {
                    row.ScriptChoices.Add(choice);
                }

                row.SelectedScript = TaskScriptBindingHelper.SelectChoice(row.ScriptChoices, selectedScriptId);
            }

            _allRows.Sort((left, right) =>
                StringComparer.CurrentCultureIgnoreCase.Compare(left.MapDisplayName, right.MapDisplayName));
        }
        finally
        {
            _isSynchronizingRows = false;
        }

        RebuildVisibleRows();
        RefreshConfiguredCount();
        RaiseLocalizedProperties();
        StatusText = BuildStatusText();
    }

    private void RaiseLocalizedProperties()
    {
        OnPropertyChanged(nameof(WindowTitle));
        OnPropertyChanged(nameof(PageDescription));
        OnPropertyChanged(nameof(MapHeader));
        OnPropertyChanged(nameof(ScriptHeader));
        OnPropertyChanged(nameof(SearchPlaceholder));
        OnPropertyChanged(nameof(RefreshText));
        OnPropertyChanged(nameof(ClearAllText));
        OnPropertyChanged(nameof(CancelText));
        OnPropertyChanged(nameof(SaveText));
    }

    private static bool TryGetSlotMap(ManagedScriptSlotDefinition definition, out GameMapType map)
    {
        if (definition.Qualifiers.TryGetValue("map", out var qualifier) &&
            Enum.TryParse(qualifier, ignoreCase: true, out map))
        {
            return true;
        }

        var separatorIndex = definition.SlotId.LastIndexOf('/');
        var mapName = separatorIndex >= 0 ? definition.SlotId[(separatorIndex + 1)..] : definition.SlotId;
        return Enum.TryParse(mapName, ignoreCase: true, out map);
    }
}

public sealed partial class GoldBalloonScriptBindingRowViewModel : ObservableObject
{
    [ObservableProperty]
    private string _mapDisplayName;

    [ObservableProperty]
    private TaskScriptChoiceViewModel? _selectedScript;

    public GoldBalloonScriptBindingRowViewModel(
        string slotId,
        GameMapType? map,
        string mapDisplayName,
        ObservableCollection<TaskScriptChoiceViewModel> scriptChoices,
        TaskScriptChoiceViewModel selectedScript)
    {
        SlotId = slotId;
        Map = map;
        _mapDisplayName = mapDisplayName;
        ScriptChoices = scriptChoices;
        _selectedScript = selectedScript;
    }

    public string SlotId { get; }

    public GameMapType? Map { get; }

    public ObservableCollection<TaskScriptChoiceViewModel> ScriptChoices { get; }
}
