using System.Collections.ObjectModel;
using BetterBTD.Core.Config;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterBTD.Models;

public partial class KeyBindingSettingItem : ObservableObject
{
    /// <summary>
    /// 按键绑定值
    /// </summary>
    [ObservableProperty]
    private HotkeyBinding _keyValue = new();

    [ObservableProperty]
    private ObservableCollection<KeyBindingSettingItem> _children = [];

    [ObservableProperty]
    private string _actionName = string.Empty;

    public string LocalizationKey { get; }

    public bool IsExpanded { get; set; } = true;

    /// <summary>
    /// 界面上显示是文件夹而不是按键绑定
    /// </summary>
    [ObservableProperty]
    private bool _isDirectory;

    public string ConfigPropertyName { get; }

    public KeyBindingSettingItem(string name, string localizationKey = "")
    {
        IsDirectory = true;
        ActionName = name;
        LocalizationKey = localizationKey;
        ConfigPropertyName = string.Empty;
    }

    public KeyBindingSettingItem(string actionName, string configPropertyName, HotkeyBinding keyValue, string localizationKey = "")
    {
        ActionName = actionName;
        LocalizationKey = localizationKey;
        ConfigPropertyName = configPropertyName;
        KeyValue = keyValue;
        IsDirectory = false;
    }
}
