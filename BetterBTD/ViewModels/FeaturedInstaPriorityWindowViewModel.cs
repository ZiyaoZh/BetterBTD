using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using BetterBTD.Models.GameElements;
using BetterBTD.Services;
using BetterBTD.Services.Settings;

namespace BetterBTD.ViewModels;

public sealed partial class FeaturedInstaTowerItem : ObservableObject
{
    public required MonkeyTowerType TowerType { get; init; }

    public required MonkeyTowerCategory Category { get; init; }

    [ObservableProperty]
    private int _rank;

    [ObservableProperty]
    private string _displayName = string.Empty;

    [ObservableProperty]
    private string _categoryDisplayName = string.Empty;

    public string RankText => $"#{Rank}";

    partial void OnRankChanged(int value)
    {
        OnPropertyChanged(nameof(RankText));
    }
}

public sealed partial class FeaturedInstaPriorityWindowViewModel : ObservableObject
{
    private readonly LocalizationService _localizationService;
    private readonly ConfigurationService _configurationService;
    private readonly Action _closeWindow;
    private readonly Action? _onSaved;
    private readonly List<FeaturedInstaTowerItem> _allTowers = [];

    [ObservableProperty]
    private bool _autoSelectEnabled;

    [ObservableProperty]
    private string _searchText = string.Empty;

    public FeaturedInstaPriorityWindowViewModel(
        LocalizationService localizationService,
        ConfigurationService configurationService,
        Action closeWindow,
        Action? onSaved = null)
    {
        _localizationService = localizationService ?? throw new ArgumentNullException(nameof(localizationService));
        _configurationService = configurationService ?? throw new ArgumentNullException(nameof(configurationService));
        _closeWindow = closeWindow ?? throw new ArgumentNullException(nameof(closeWindow));
        _onSaved = onSaved;

        AvailableTowers = [];
        PriorityTowers = [];

        AddTowerCommand = new RelayCommand<FeaturedInstaTowerItem?>(AddTower);
        RemoveTowerCommand = new RelayCommand<FeaturedInstaTowerItem?>(RemoveTower);
        MoveUpCommand = new RelayCommand<FeaturedInstaTowerItem?>(MoveUp);
        MoveDownCommand = new RelayCommand<FeaturedInstaTowerItem?>(MoveDown);
        MoveTopCommand = new RelayCommand<FeaturedInstaTowerItem?>(MoveTop);
        ClearPriorityCommand = new RelayCommand(ClearPriority);
        SaveCommand = new RelayCommand(Save);
        CancelCommand = new RelayCommand(() => _closeWindow());

        LoadFromConfiguration();
    }

    public ObservableCollection<FeaturedInstaTowerItem> AvailableTowers { get; }

    public ObservableCollection<FeaturedInstaTowerItem> PriorityTowers { get; }

    public IRelayCommand<FeaturedInstaTowerItem?> AddTowerCommand { get; }

    public IRelayCommand<FeaturedInstaTowerItem?> RemoveTowerCommand { get; }

    public IRelayCommand<FeaturedInstaTowerItem?> MoveUpCommand { get; }

    public IRelayCommand<FeaturedInstaTowerItem?> MoveDownCommand { get; }

    public IRelayCommand<FeaturedInstaTowerItem?> MoveTopCommand { get; }

    public IRelayCommand ClearPriorityCommand { get; }

    public IRelayCommand SaveCommand { get; }

    public IRelayCommand CancelCommand { get; }

    public string WindowTitle => _localizationService.T("Tasks.FeaturedInsta.WindowTitle");

    public string PageDescription => _localizationService.T("Tasks.FeaturedInsta.WindowDescription");

    public string EnableLabel => _localizationService.T("Tasks.FeaturedInsta.EnableLabel");

    public string EnableDescription => _localizationService.T("Tasks.FeaturedInsta.EnableDescription");

    public string AvailableHeader => _localizationService.T("Tasks.FeaturedInsta.AvailableHeader");

    public string PriorityHeader => _localizationService.T("Tasks.FeaturedInsta.PriorityHeader");

    public string SearchPlaceholder => _localizationService.T("Tasks.FeaturedInsta.SearchPlaceholder");

    public string AddText => _localizationService.T("Tasks.FeaturedInsta.Add");

    public string ClearText => _localizationService.T("Tasks.FeaturedInsta.Clear");

    public string MoveTopTooltip => _localizationService.T("Tasks.FeaturedInsta.MoveTop");

    public string MoveUpTooltip => _localizationService.T("Tasks.FeaturedInsta.MoveUp");

    public string MoveDownTooltip => _localizationService.T("Tasks.FeaturedInsta.MoveDown");

    public string RemoveTooltip => _localizationService.T("Tasks.FeaturedInsta.Remove");

    public string SaveText => _localizationService.T("Tasks.CollectionBinding.Save");

    public string CancelText => _localizationService.T("Tasks.CollectionBinding.Discard");

    public string EmptyPriorityHint => _localizationService.T("Tasks.FeaturedInsta.EmptyHint");

    public bool IsPriorityEmpty => PriorityTowers.Count == 0;

    partial void OnSearchTextChanged(string value)
    {
        RefreshAvailableTowers();
    }

    private void LoadFromConfiguration()
    {
        _allTowers.Clear();
        foreach (var def in GameElementCatalog.MonkeyTowers)
        {
            _allTowers.Add(new FeaturedInstaTowerItem
            {
                TowerType = def.Type,
                Category = def.Category,
                DisplayName = GameElementCatalog.GetMonkeyTowerDisplayName(def.Type),
                CategoryDisplayName = GetCategoryDisplayName(def.Category)
            });
        }

        var cfg = _configurationService.Current;
        AutoSelectEnabled = cfg.CollectionFeaturedInstaAutoSelectEnabled;

        PriorityTowers.Clear();
        foreach (var raw in cfg.CollectionFeaturedInstaPriority ?? [])
        {
            if (Enum.TryParse<MonkeyTowerType>(raw, ignoreCase: true, out var towerType))
            {
                var found = _allTowers.FirstOrDefault(t => t.TowerType == towerType);
                if (found is not null && !PriorityTowers.Contains(found))
                {
                    PriorityTowers.Add(found);
                }
            }
        }

        UpdateRanks();
        RefreshAvailableTowers();
    }

    private void AddTower(FeaturedInstaTowerItem? item)
    {
        if (item is null || PriorityTowers.Contains(item))
        {
            return;
        }

        PriorityTowers.Add(item);
        if (!AutoSelectEnabled)
        {
            AutoSelectEnabled = true;
        }

        UpdateRanks();
        RefreshAvailableTowers();
    }

    private void RemoveTower(FeaturedInstaTowerItem? item)
    {
        if (item is null)
        {
            return;
        }

        if (PriorityTowers.Remove(item))
        {
            UpdateRanks();
            RefreshAvailableTowers();
        }
    }

    private void MoveUp(FeaturedInstaTowerItem? item)
    {
        if (item is null)
        {
            return;
        }

        var index = PriorityTowers.IndexOf(item);
        if (index > 0)
        {
            PriorityTowers.Move(index, index - 1);
            UpdateRanks();
        }
    }

    private void MoveDown(FeaturedInstaTowerItem? item)
    {
        if (item is null)
        {
            return;
        }

        var index = PriorityTowers.IndexOf(item);
        if (index >= 0 && index < PriorityTowers.Count - 1)
        {
            PriorityTowers.Move(index, index + 1);
            UpdateRanks();
        }
    }

    private void MoveTop(FeaturedInstaTowerItem? item)
    {
        if (item is null)
        {
            return;
        }

        var index = PriorityTowers.IndexOf(item);
        if (index > 0)
        {
            PriorityTowers.Move(index, 0);
            UpdateRanks();
        }
    }

    private void ClearPriority()
    {
        if (PriorityTowers.Count == 0)
        {
            return;
        }

        PriorityTowers.Clear();
        UpdateRanks();
        RefreshAvailableTowers();
    }

    private void Save()
    {
        _configurationService.SaveCollectionFeaturedInstaSettings(
            AutoSelectEnabled,
            PriorityTowers.Select(t => t.TowerType));
        _onSaved?.Invoke();
        _closeWindow();
    }

    private void UpdateRanks()
    {
        for (int i = 0; i < PriorityTowers.Count; i++)
        {
            PriorityTowers[i].Rank = i + 1;
        }

        OnPropertyChanged(nameof(IsPriorityEmpty));
    }

    private void RefreshAvailableTowers()
    {
        var selected = PriorityTowers.Select(t => t.TowerType).ToHashSet();
        var keyword = SearchText?.Trim() ?? string.Empty;

        AvailableTowers.Clear();
        foreach (var tower in _allTowers)
        {
            if (selected.Contains(tower.TowerType))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(keyword) &&
                !tower.DisplayName.Contains(keyword, StringComparison.OrdinalIgnoreCase) &&
                !tower.TowerType.ToString().Contains(keyword, StringComparison.OrdinalIgnoreCase) &&
                !tower.CategoryDisplayName.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            AvailableTowers.Add(tower);
        }
    }

    private string GetCategoryDisplayName(MonkeyTowerCategory category)
    {
        return _localizationService.T($"Tasks.FeaturedInsta.Category.{category}");
    }
}
