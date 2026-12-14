using System.Collections.Specialized;
using System.IO;
using System.Windows.Input;
using BetterBTD.Core.Config;
using BetterBTD.Services;
using BetterBTD.Services.Settings;
using BetterBTD.ViewModels;
using Xunit;

namespace BetterBTD.Tests.ViewModels;

public sealed class KeyBindingsSettingsPageViewModelTests
{
    [Fact]
    public void ResetDefaultKeyBindings_UpdatesLeafItemsInPlaceWithoutClearingCollectionAndSavesOnce()
    {
        var tempDirectory = Path.Combine(Path.GetTempPath(), $"BetterBTD-KeyBindingsTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDirectory);
        try
        {
            var configurationService = new ConfigurationService(Path.Combine(tempDirectory, "appsettings.json"));
            using var viewModel = new KeyBindingsSettingsPageViewModel(configurationService, LocalizationService.Instance);

            var dartMonkeyItem = Assert.IsAssignableFrom<Models.KeyBindingSettingItem>(
                viewModel.FindItem("TowerPlacement.DartMonkey"));
            var sellItem = Assert.IsAssignableFrom<Models.KeyBindingSettingItem>(
                viewModel.FindItem("General.Sell"));
            var originalGroups = viewModel.KeyBindingSettingModels.ToList();

            dartMonkeyItem.KeyValue = new HotkeyBinding { Modifiers = ModifierKeys.Control, Key = KeyId.F9 };
            sellItem.KeyValue = new HotkeyBinding { Modifiers = ModifierKeys.Shift, Key = KeyId.Delete };
            Assert.Equal(KeyId.F9, configurationService.Current.KeyBindings.TowerPlacement.DartMonkey.Key);
            Assert.Equal(KeyId.Delete, configurationService.Current.KeyBindings.General.Sell.Key);

            var collectionChangedCount = 0;
            NotifyCollectionChangedEventHandler onCollectionChanged = (_, _) => collectionChangedCount++;
            viewModel.KeyBindingSettingModels.CollectionChanged += onCollectionChanged;

            var saveCount = 0;
            EventHandler<Models.AppConfiguration> onSaved = (_, _) => saveCount++;
            configurationService.ConfigurationSaved += onSaved;

            try
            {
                viewModel.ResetDefaultKeyBindingsCommand.Execute(null);
            }
            finally
            {
                viewModel.KeyBindingSettingModels.CollectionChanged -= onCollectionChanged;
                configurationService.ConfigurationSaved -= onSaved;
            }

            Assert.Equal(0, collectionChangedCount);
            Assert.Equal(1, saveCount);
            Assert.Equal(originalGroups.Count, viewModel.KeyBindingSettingModels.Count);
            for (var index = 0; index < originalGroups.Count; index++)
            {
                Assert.Same(originalGroups[index], viewModel.KeyBindingSettingModels[index]);
            }

            Assert.Same(dartMonkeyItem, viewModel.FindItem("TowerPlacement.DartMonkey"));
            Assert.Same(sellItem, viewModel.FindItem("General.Sell"));
            Assert.Equal(KeyId.Q, dartMonkeyItem.KeyValue.Key);
            Assert.Equal(ModifierKeys.None, dartMonkeyItem.KeyValue.Modifiers);
            Assert.Equal(KeyId.Backspace, sellItem.KeyValue.Key);
            Assert.Equal(ModifierKeys.None, sellItem.KeyValue.Modifiers);
            Assert.Equal(KeyId.Q, configurationService.Current.KeyBindings.TowerPlacement.DartMonkey.Key);
            Assert.Equal(KeyId.Backspace, configurationService.Current.KeyBindings.General.Sell.Key);
        }
        finally
        {
            if (Directory.Exists(tempDirectory))
            {
                Directory.Delete(tempDirectory, recursive: true);
            }
        }
    }

    [Fact]
    public void LanguageChanged_UpdatesActionNamesInPlaceWithoutClearingCollection()
    {
        var tempDirectory = Path.Combine(Path.GetTempPath(), $"BetterBTD-KeyBindingsTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDirectory);
        var originalLanguage = LocalizationService.Instance.LanguageCode;
        try
        {
            LocalizationService.Instance.SetLanguage("zh-CN");
            var configurationService = new ConfigurationService(Path.Combine(tempDirectory, "appsettings.json"));
            using var viewModel = new KeyBindingsSettingsPageViewModel(configurationService, LocalizationService.Instance);

            var firstGroup = viewModel.KeyBindingSettingModels[0];
            var dartMonkeyItem = Assert.IsAssignableFrom<Models.KeyBindingSettingItem>(
                viewModel.FindItem("TowerPlacement.DartMonkey"));
            var zhGroupName = firstGroup.ActionName;
            var zhItemName = dartMonkeyItem.ActionName;

            var collectionChangedCount = 0;
            NotifyCollectionChangedEventHandler onCollectionChanged = (_, _) => collectionChangedCount++;
            viewModel.KeyBindingSettingModels.CollectionChanged += onCollectionChanged;
            try
            {
                LocalizationService.Instance.SetLanguage("en-US");
            }
            finally
            {
                viewModel.KeyBindingSettingModels.CollectionChanged -= onCollectionChanged;
            }

            Assert.Equal(0, collectionChangedCount);
            Assert.Same(firstGroup, viewModel.KeyBindingSettingModels[0]);
            Assert.Same(dartMonkeyItem, viewModel.FindItem("TowerPlacement.DartMonkey"));
            Assert.NotEqual(zhGroupName, firstGroup.ActionName);
            Assert.NotEqual(zhItemName, dartMonkeyItem.ActionName);
            Assert.Equal(LocalizationService.Instance.T("Settings.KeyBindings.Group.TowerPlacement"), firstGroup.ActionName);
            Assert.Equal(LocalizationService.Instance.T("Settings.KeyBindings.Item.DartMonkey"), dartMonkeyItem.ActionName);
        }
        finally
        {
            LocalizationService.Instance.SetLanguage(originalLanguage);
            if (Directory.Exists(tempDirectory))
            {
                Directory.Delete(tempDirectory, recursive: true);
            }
        }
    }
}
