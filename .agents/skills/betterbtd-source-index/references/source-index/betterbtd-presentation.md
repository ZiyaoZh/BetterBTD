# BetterBTD Presentation

WPF pages, windows, controls, ViewModels, and presentation support.

[Back to BetterBTD Source Index](../source-index.md)

## Related Indexes

- [BetterBTD Application and Assets](./betterbtd-application.md)
- [BetterBTD Models](./betterbtd-models.md)
- [BetterBTD Services](./betterbtd-services.md)

## Directory Summary

| Directory | Files |
| --- | ---: |
| `BetterBTD/ViewModels` | 22 |
| `BetterBTD/Views/Behavior` | 1 |
| `BetterBTD/Views/Controls` | 5 |
| `BetterBTD/Views/Controls/ChildSession` | 1 |
| `BetterBTD/Views/Controls/Draggable` | 7 |
| `BetterBTD/Views/Controls/Draggable/Adorners` | 5 |
| `BetterBTD/Views/Controls/Drawer` | 3 |
| `BetterBTD/Views/Controls/HotKey` | 1 |
| `BetterBTD/Views/Controls/KeyBindings` | 1 |
| `BetterBTD/Views/Controls/Overlay` | 3 |
| `BetterBTD/Views/Controls/ScriptEditor` | 9 |
| `BetterBTD/Views/Controls/Style` | 1 |
| `BetterBTD/Views/Controls/WpfUi` | 1 |
| `BetterBTD/Views/Converters` | 11 |
| `BetterBTD/Views/Pages` | 12 |
| `BetterBTD/Views/Theming` | 2 |
| `BetterBTD/Views/Windows` | 36 |
| `BetterBTD/Views/Windows/Overlay` | 7 |

## File Inventory

Paths are relative to the repository root. Open the linked file and verify current behavior before editing.

### `BetterBTD/ViewModels`

| File | Description |
| --- | --- |
| [AutoTasksPageViewModel.cs](../../../../../BetterBTD/ViewModels/AutoTasksPageViewModel.cs) | Page, window, and tool binding state and commands; primary symbols: AutoTasksPageViewModel |
| [BlackBorderScriptBindingWindowViewModel.cs](../../../../../BetterBTD/ViewModels/BlackBorderScriptBindingWindowViewModel.cs) | Page, window, and tool binding state and commands; primary symbols: BlackBorderScriptBindingWindowViewModel, BlackBorderSlotDescriptor, BlackBorderCategoryTabViewModel, BlackBorderPageOptionViewModel, BlackBorderScriptBindingRowViewModel |
| [Btd6SaveJsonNodeViewModel.cs](../../../../../BetterBTD/ViewModels/Btd6SaveJsonNodeViewModel.cs) | Page, window, and tool binding state and commands; primary symbols: Btd6SaveJsonNodeViewModel, Btd6SaveSearchResultViewModel |
| [Btd6SaveViewerWindowViewModel.cs](../../../../../BetterBTD/ViewModels/Btd6SaveViewerWindowViewModel.cs) | Page, window, and tool binding state and commands; primary symbols: Btd6SaveViewerWindowViewModel |
| [ChildSessionDiagnosticsWindowViewModel.cs](../../../../../BetterBTD/ViewModels/ChildSessionDiagnosticsWindowViewModel.cs) | Page, window, and tool binding state and commands; primary symbols: ChildSessionDiagnosticItemViewModel, ChildSessionDiagnosticsWindowViewModel |
| [ChildSessionWindowViewModel.cs](../../../../../BetterBTD/ViewModels/ChildSessionWindowViewModel.cs) | Page, window, and tool binding state and commands; primary symbols: ChildSessionWindowViewModel |
| [CollectionScriptBindingWindowViewModel.cs](../../../../../BetterBTD/ViewModels/CollectionScriptBindingWindowViewModel.cs) | Page, window, and tool binding state and commands; primary symbols: CollectionScriptBindingWindowViewModel, CollectionScriptBindingModeViewModel, CollectionScriptBindingRowViewModel, CollectionScriptChoiceViewModel |
| [FailureArtifactLink.cs](../../../../../BetterBTD/ViewModels/FailureArtifactLink.cs) | Page, window, and tool binding state and commands; primary symbols: FailureArtifactLink |
| [GoldBalloonScriptBindingWindowViewModel.cs](../../../../../BetterBTD/ViewModels/GoldBalloonScriptBindingWindowViewModel.cs) | Page, window, and tool binding state and commands; primary symbols: GoldBalloonScriptBindingWindowViewModel, GoldBalloonScriptBindingRowViewModel |
| [KeyBindingsPageViewModel.cs](../../../../../BetterBTD/ViewModels/KeyBindingsPageViewModel.cs) | Page, window, and tool binding state and commands; primary symbols: KeyBindingsSettingsPageViewModel, KeyBindingsPageViewModel |
| [MainWindowViewModel.cs](../../../../../BetterBTD/ViewModels/MainWindowViewModel.cs) | Page, window, and tool binding state and commands; primary symbols: MainWindowViewModel |
| [MyScriptsPageViewModel.cs](../../../../../BetterBTD/ViewModels/MyScriptsPageViewModel.cs) | Page, window, and tool binding state and commands; primary symbols: MyScriptsPageViewModel, ManagedScriptListItemViewModel |
| [RuntimeHudField.cs](../../../../../BetterBTD/ViewModels/RuntimeHudField.cs) | Page, window, and tool binding state and commands; primary symbols: RuntimeHudField |
| [ScriptEditorPageViewModel.cs](../../../../../BetterBTD/ViewModels/ScriptEditorPageViewModel.cs) | Page, window, and tool binding state and commands; primary symbols: ScriptEditorPageViewModel, CoordinateSelectionTarget |
| [ScriptExecutionWindowViewModel.cs](../../../../../BetterBTD/ViewModels/ScriptExecutionWindowViewModel.cs) | Page, window, and tool binding state and commands; primary symbols: ScriptExecutionWindowViewModel, struct, ScriptExecutionStepItem, ScriptExecutionOperationIntervalStrategyItem, ScriptExecutionHumanizationProfileItem |
| [ScriptExperienceDialogs.cs](../../../../../BetterBTD/ViewModels/ScriptExperienceDialogs.cs) | Page, window, and tool binding state and commands; primary symbols: ScriptExperienceDialogs |
| [SettingsPageViewModel.cs](../../../../../BetterBTD/ViewModels/SettingsPageViewModel.cs) | Page, window, and tool binding state and commands; primary symbols: SettingsPageViewModel, ScriptExperienceOption, RuntimeLogListItem |
| [StartPageViewModel.cs](../../../../../BetterBTD/ViewModels/StartPageViewModel.cs) | Page, window, and tool binding state and commands; primary symbols: StartPageViewModel |
| [TaskRuntimeWindowViewModel.cs](../../../../../BetterBTD/ViewModels/TaskRuntimeWindowViewModel.cs) | Page, window, and tool binding state and commands; primary symbols: RuntimeNavigationNode, TaskRuntimeWindowViewModel |
| [TaskScriptBindingSupport.cs](../../../../../BetterBTD/ViewModels/TaskScriptBindingSupport.cs) | Page, window, and tool binding state and commands; primary symbols: TaskScriptChoiceViewModel, TaskScriptBindingHelper |
| [TextFileEditorWindowViewModel.cs](../../../../../BetterBTD/ViewModels/TextFileEditorWindowViewModel.cs) | Page, window, and tool binding state and commands; primary symbols: TextFileEditorWindowViewModel |
| [ToolsPageViewModel.cs](../../../../../BetterBTD/ViewModels/ToolsPageViewModel.cs) | Page, window, and tool binding state and commands; primary symbols: ToolsPageViewModel |

### `BetterBTD/Views/Behavior`

| File | Description |
| --- | --- |
| [ClipboardInterceptor.cs](../../../../../BetterBTD/Views/Behavior/ClipboardInterceptor.cs) | WPF views and interface components; primary symbols: ClipboardInterceptor |

### `BetterBTD/Views/Controls`

| File | Description |
| --- | --- |
| [CascadeSelector.xaml](../../../../../BetterBTD/Views/Controls/CascadeSelector.xaml) | Reusable WPF controls, behaviors, converters, and styles; primary symbols: BetterBTD.Views.Controls.CascadeSelector, UserControl |
| [CascadeSelector.xaml.cs](../../../../../BetterBTD/Views/Controls/CascadeSelector.xaml.cs) | Reusable WPF controls, behaviors, converters, and styles; primary symbols: CascadeSelector |
| [MarkdownFlowDocumentBuilder.cs](../../../../../BetterBTD/Views/Controls/MarkdownFlowDocumentBuilder.cs) | Reusable WPF controls, behaviors, converters, and styles; primary symbols: MarkdownFlowDocumentBuilder |
| [TwoStateButton.cs](../../../../../BetterBTD/Views/Controls/TwoStateButton.cs) | Reusable WPF controls, behaviors, converters, and styles; primary symbols: TwoStateButton |
| [WpfUiWindow.cs](../../../../../BetterBTD/Views/Controls/WpfUiWindow.cs) | Reusable WPF controls, behaviors, converters, and styles; primary symbols: WpfUiWindow |

### `BetterBTD/Views/Controls/ChildSession`

| File | Description |
| --- | --- |
| [RdpActiveXHost.cs](../../../../../BetterBTD/Views/Controls/ChildSession/RdpActiveXHost.cs) | Reusable WPF controls, behaviors, converters, and styles; primary symbols: RdpActiveXHost, IMsTscAxEvents, RdpEventSink, AutoReconnectContinueState, RemoteProgramResult |

### `BetterBTD/Views/Controls/Draggable`

| File | Description |
| --- | --- |
| [DesignerItemDecorator.cs](../../../../../BetterBTD/Views/Controls/Draggable/DesignerItemDecorator.cs) | Reusable WPF controls, behaviors, converters, and styles; primary symbols: DesignerItemDecorator |
| [DraggableResizableItem.xaml](../../../../../BetterBTD/Views/Controls/Draggable/DraggableResizableItem.xaml) | Reusable WPF controls, behaviors, converters, and styles; primary symbols: ResourceDictionary |
| [MoveThumb.cs](../../../../../BetterBTD/Views/Controls/Draggable/MoveThumb.cs) | Reusable WPF controls, behaviors, converters, and styles; primary symbols: MoveThumb |
| [ResizeRotateChrome.xaml](../../../../../BetterBTD/Views/Controls/Draggable/ResizeRotateChrome.xaml) | Reusable WPF controls, behaviors, converters, and styles; primary symbols: ResourceDictionary |
| [ResizeThumb.cs](../../../../../BetterBTD/Views/Controls/Draggable/ResizeThumb.cs) | Reusable WPF controls, behaviors, converters, and styles; primary symbols: ResizeThumb |
| [RotateThumb.cs](../../../../../BetterBTD/Views/Controls/Draggable/RotateThumb.cs) | Reusable WPF controls, behaviors, converters, and styles; primary symbols: RotateThumb |
| [SizeChrome.xaml](../../../../../BetterBTD/Views/Controls/Draggable/SizeChrome.xaml) | Reusable WPF controls, behaviors, converters, and styles; primary symbols: ResourceDictionary |

### `BetterBTD/Views/Controls/Draggable/Adorners`

| File | Description |
| --- | --- |
| [DoubleFormatConverter.cs](../../../../../BetterBTD/Views/Controls/Draggable/Adorners/DoubleFormatConverter.cs) | Reusable WPF controls, behaviors, converters, and styles; primary symbols: DoubleFormatConverter |
| [ResizeRotateAdorner.cs](../../../../../BetterBTD/Views/Controls/Draggable/Adorners/ResizeRotateAdorner.cs) | Reusable WPF controls, behaviors, converters, and styles; primary symbols: ResizeRotateAdorner |
| [ResizeRotateChrome.cs](../../../../../BetterBTD/Views/Controls/Draggable/Adorners/ResizeRotateChrome.cs) | Reusable WPF controls, behaviors, converters, and styles; primary symbols: ResizeRotateChrome |
| [SizeAdorner.cs](../../../../../BetterBTD/Views/Controls/Draggable/Adorners/SizeAdorner.cs) | Reusable WPF controls, behaviors, converters, and styles; primary symbols: SizeAdorner |
| [SizeChrome.cs](../../../../../BetterBTD/Views/Controls/Draggable/Adorners/SizeChrome.cs) | Reusable WPF controls, behaviors, converters, and styles; primary symbols: SizeChrome |

### `BetterBTD/Views/Controls/Drawer`

| File | Description |
| --- | --- |
| [CustomDrawer.cs](../../../../../BetterBTD/Views/Controls/Drawer/CustomDrawer.cs) | Reusable WPF controls, behaviors, converters, and styles; primary symbols: CustomDrawer, DrawerPosition |
| [DrawerStyles.xaml](../../../../../BetterBTD/Views/Controls/Drawer/DrawerStyles.xaml) | Reusable WPF controls, behaviors, converters, and styles; primary symbols: ResourceDictionary |
| [DrawerViewModel.cs](../../../../../BetterBTD/Views/Controls/Drawer/DrawerViewModel.cs) | Reusable WPF controls, behaviors, converters, and styles; primary symbols: DrawerViewModel |

### `BetterBTD/Views/Controls/HotKey`

| File | Description |
| --- | --- |
| [HotKeyTextBox.cs](../../../../../BetterBTD/Views/Controls/HotKey/HotKeyTextBox.cs) | Reusable WPF controls, behaviors, converters, and styles; primary symbols: HotKeyTextBox |

### `BetterBTD/Views/Controls/KeyBindings`

| File | Description |
| --- | --- |
| [KeyBindingTextBox.cs](../../../../../BetterBTD/Views/Controls/KeyBindings/KeyBindingTextBox.cs) | Reusable WPF controls, behaviors, converters, and styles; primary symbols: KeyBindingTextBox |

### `BetterBTD/Views/Controls/Overlay`

| File | Description |
| --- | --- |
| [AdjustableOverlayItem.cs](../../../../../BetterBTD/Views/Controls/Overlay/AdjustableOverlayItem.cs) | Reusable WPF controls, behaviors, converters, and styles; primary symbols: AdjustableOverlayItem, ResizeDirection |
| [AdjustableOverlayItemStyles.xaml](../../../../../BetterBTD/Views/Controls/Overlay/AdjustableOverlayItemStyles.xaml) | Reusable WPF controls, behaviors, converters, and styles; primary symbols: ResourceDictionary |
| [OverlayLayoutCommittedEventArgs.cs](../../../../../BetterBTD/Views/Controls/Overlay/OverlayLayoutCommittedEventArgs.cs) | Reusable WPF controls, behaviors, converters, and styles; primary symbols: OverlayLayoutCommittedEventArgs |

### `BetterBTD/Views/Controls/ScriptEditor`

| File | Description |
| --- | --- |
| [ScriptEditorMetadataPanel.xaml](../../../../../BetterBTD/Views/Controls/ScriptEditor/ScriptEditorMetadataPanel.xaml) | Reusable WPF controls, behaviors, converters, and styles; primary symbols: BetterBTD.Views.Controls.ScriptEditor.ScriptEditorMetadataPanel, UserControl |
| [ScriptEditorMetadataPanel.xaml.cs](../../../../../BetterBTD/Views/Controls/ScriptEditor/ScriptEditorMetadataPanel.xaml.cs) | Reusable WPF controls, behaviors, converters, and styles; primary symbols: ScriptEditorMetadataPanel |
| [ScriptEditorToolbar.xaml](../../../../../BetterBTD/Views/Controls/ScriptEditor/ScriptEditorToolbar.xaml) | Reusable WPF controls, behaviors, converters, and styles; primary symbols: BetterBTD.Views.Controls.ScriptEditor.ScriptEditorToolbar, UserControl |
| [ScriptEditorToolbar.xaml.cs](../../../../../BetterBTD/Views/Controls/ScriptEditor/ScriptEditorToolbar.xaml.cs) | Reusable WPF controls, behaviors, converters, and styles; primary symbols: ScriptEditorToolbar |
| [ScriptEditorWorkspace.xaml](../../../../../BetterBTD/Views/Controls/ScriptEditor/ScriptEditorWorkspace.xaml) | Reusable WPF controls, behaviors, converters, and styles; primary symbols: BetterBTD.Views.Controls.ScriptEditor.ScriptEditorWorkspace, UserControl |
| [ScriptEditorWorkspace.xaml.cs](../../../../../BetterBTD/Views/Controls/ScriptEditor/ScriptEditorWorkspace.xaml.cs) | Reusable WPF controls, behaviors, converters, and styles; primary symbols: ScriptEditorWorkspace, DragAutoScrollDirection |
| [ScriptInstructionEditorTemplateSelector.cs](../../../../../BetterBTD/Views/Controls/ScriptEditor/ScriptInstructionEditorTemplateSelector.cs) | Reusable WPF controls, behaviors, converters, and styles; primary symbols: ScriptInstructionEditorTemplateSelector |
| [ScriptInstructionPropertiesPanel.xaml](../../../../../BetterBTD/Views/Controls/ScriptEditor/ScriptInstructionPropertiesPanel.xaml) | Reusable WPF controls, behaviors, converters, and styles; primary symbols: BetterBTD.Views.Controls.ScriptEditor.ScriptInstructionPropertiesPanel, UserControl |
| [ScriptInstructionPropertiesPanel.xaml.cs](../../../../../BetterBTD/Views/Controls/ScriptEditor/ScriptInstructionPropertiesPanel.xaml.cs) | Reusable WPF controls, behaviors, converters, and styles; primary symbols: ScriptInstructionPropertiesPanel |

### `BetterBTD/Views/Controls/Style`

| File | Description |
| --- | --- |
| [ListViewEx.xaml](../../../../../BetterBTD/Views/Controls/Style/ListViewEx.xaml) | Reusable WPF controls, behaviors, converters, and styles; primary symbols: ResourceDictionary |

### `BetterBTD/Views/Controls/WpfUi`

| File | Description |
| --- | --- |
| [FaFontIconStyle.xaml](../../../../../BetterBTD/Views/Controls/WpfUi/FaFontIconStyle.xaml) | Reusable WPF controls, behaviors, converters, and styles; primary symbols: ResourceDictionary |

### `BetterBTD/Views/Converters`

| File | Description |
| --- | --- |
| [AdaptiveUniformGridColumnsConverter.cs](../../../../../BetterBTD/Views/Converters/AdaptiveUniformGridColumnsConverter.cs) | WPF views and interface components; primary symbols: AdaptiveUniformGridColumnsConverter |
| [BooleanToEnableTextConverter.cs](../../../../../BetterBTD/Views/Converters/BooleanToEnableTextConverter.cs) | WPF views and interface components; primary symbols: BooleanToEnableTextConverter |
| [BooleanToVisibilityRevertConverter.cs](../../../../../BetterBTD/Views/Converters/BooleanToVisibilityRevertConverter.cs) | WPF views and interface components; primary symbols: BooleanToVisibilityRevertConverter |
| [EnumToKVPConverter.cs](../../../../../BetterBTD/Views/Converters/EnumToKVPConverter.cs) | WPF views and interface components; primary symbols: EnumToKVPConverter |
| [InverseBooleanConverter.cs](../../../../../BetterBTD/Views/Converters/InverseBooleanConverter.cs) | WPF views and interface components; primary symbols: InverseBooleanConverter |
| [MapTypeToCascadingItemConverter.cs](../../../../../BetterBTD/Views/Converters/MapTypeToCascadingItemConverter.cs) | WPF views and interface components; primary symbols: MapTypeToCascadingItemConverter |
| [MonkeyTowerTypeToCascadingItemConverter.cs](../../../../../BetterBTD/Views/Converters/MonkeyTowerTypeToCascadingItemConverter.cs) | WPF views and interface components; primary symbols: MonkeyTowerTypeToCascadingItemConverter |
| [NotNullConverter.cs](../../../../../BetterBTD/Views/Converters/NotNullConverter.cs) | WPF views and interface components; primary symbols: NotNullConverter |
| [OverlayRelativeOrAbsoluteConverter.cs](../../../../../BetterBTD/Views/Converters/OverlayRelativeOrAbsoluteConverter.cs) | WPF views and interface components; primary symbols: OverlayRelativeOrAbsoluteConverter |
| [StringToColorConverter.cs](../../../../../BetterBTD/Views/Converters/StringToColorConverter.cs) | WPF views and interface components; primary symbols: StringToColorConverter |
| [WindowHeightToMaxHeightConverter.cs](../../../../../BetterBTD/Views/Converters/WindowHeightToMaxHeightConverter.cs) | WPF views and interface components |

### `BetterBTD/Views/Pages`

| File | Description |
| --- | --- |
| [AutoTasksPageView.xaml](../../../../../BetterBTD/Views/Pages/AutoTasksPageView.xaml) | WPF pages and page-level code-behind; primary symbols: BetterBTD.Views.Pages.AutoTasksPageView, Page |
| [AutoTasksPageView.xaml.cs](../../../../../BetterBTD/Views/Pages/AutoTasksPageView.xaml.cs) | WPF pages and page-level code-behind; primary symbols: AutoTasksPageView |
| [MyScriptsPageView.xaml](../../../../../BetterBTD/Views/Pages/MyScriptsPageView.xaml) | WPF pages and page-level code-behind; primary symbols: BetterBTD.Views.Pages.MyScriptsPageView, Page |
| [MyScriptsPageView.xaml.cs](../../../../../BetterBTD/Views/Pages/MyScriptsPageView.xaml.cs) | WPF pages and page-level code-behind; primary symbols: MyScriptsPageView |
| [ScriptEditorPageView.xaml](../../../../../BetterBTD/Views/Pages/ScriptEditorPageView.xaml) | WPF pages and page-level code-behind; primary symbols: BetterBTD.Views.Pages.ScriptEditorPageView, Page |
| [ScriptEditorPageView.xaml.cs](../../../../../BetterBTD/Views/Pages/ScriptEditorPageView.xaml.cs) | WPF pages and page-level code-behind; primary symbols: ScriptEditorPageView |
| [SettingsPageView.xaml](../../../../../BetterBTD/Views/Pages/SettingsPageView.xaml) | WPF pages and page-level code-behind; primary symbols: BetterBTD.Views.Pages.SettingsPageView, Page |
| [SettingsPageView.xaml.cs](../../../../../BetterBTD/Views/Pages/SettingsPageView.xaml.cs) | WPF pages and page-level code-behind; primary symbols: SettingsPageView |
| [StartPageView.xaml](../../../../../BetterBTD/Views/Pages/StartPageView.xaml) | WPF pages and page-level code-behind; primary symbols: BetterBTD.Views.Pages.StartPageView, Page |
| [StartPageView.xaml.cs](../../../../../BetterBTD/Views/Pages/StartPageView.xaml.cs) | WPF pages and page-level code-behind; primary symbols: StartPageView |
| [ToolsPageView.xaml](../../../../../BetterBTD/Views/Pages/ToolsPageView.xaml) | WPF pages and page-level code-behind; primary symbols: BetterBTD.Views.Pages.ToolsPageView, Page |
| [ToolsPageView.xaml.cs](../../../../../BetterBTD/Views/Pages/ToolsPageView.xaml.cs) | WPF pages and page-level code-behind; primary symbols: ToolsPageView |

### `BetterBTD/Views/Theming`

| File | Description |
| --- | --- |
| [ApplicationStyles.xaml](../../../../../BetterBTD/Views/Theming/ApplicationStyles.xaml) | WPF views and interface components; primary symbols: ResourceDictionary |
| [RuntimeWindowStyles.xaml](../../../../../BetterBTD/Views/Theming/RuntimeWindowStyles.xaml) | WPF views and interface components; primary symbols: ResourceDictionary |

### `BetterBTD/Views/Windows`

| File | Description |
| --- | --- |
| [AppDialogWindow.xaml](../../../../../BetterBTD/Views/Windows/AppDialogWindow.xaml) | WPF windows, dialogs, and overlays; primary symbols: BetterBTD.Views.Windows.AppDialogWindow, FluentWindow |
| [AppDialogWindow.xaml.cs](../../../../../BetterBTD/Views/Windows/AppDialogWindow.xaml.cs) | WPF windows, dialogs, and overlays; primary symbols: AppDialogWindow |
| [BlackBorderScriptBindingWindow.xaml](../../../../../BetterBTD/Views/Windows/BlackBorderScriptBindingWindow.xaml) | WPF windows, dialogs, and overlays; primary symbols: BetterBTD.Views.Windows.BlackBorderScriptBindingWindow, FluentWindow |
| [BlackBorderScriptBindingWindow.xaml.cs](../../../../../BetterBTD/Views/Windows/BlackBorderScriptBindingWindow.xaml.cs) | WPF windows, dialogs, and overlays; primary symbols: BlackBorderScriptBindingWindow |
| [Btd6SaveViewerWindow.xaml](../../../../../BetterBTD/Views/Windows/Btd6SaveViewerWindow.xaml) | WPF windows, dialogs, and overlays; primary symbols: BetterBTD.Views.Windows.Btd6SaveViewerWindow, FluentWindow |
| [Btd6SaveViewerWindow.xaml.cs](../../../../../BetterBTD/Views/Windows/Btd6SaveViewerWindow.xaml.cs) | WPF windows, dialogs, and overlays; primary symbols: Btd6SaveViewerWindow |
| [CaptureTestWindow.xaml](../../../../../BetterBTD/Views/Windows/CaptureTestWindow.xaml) | WPF windows, dialogs, and overlays; primary symbols: BetterBTD.Views.Windows.CaptureTestWindow, FluentWindow |
| [CaptureTestWindow.xaml.cs](../../../../../BetterBTD/Views/Windows/CaptureTestWindow.xaml.cs) | WPF windows, dialogs, and overlays; primary symbols: CaptureTestWindow |
| [ChildSessionDiagnosticsWindow.xaml](../../../../../BetterBTD/Views/Windows/ChildSessionDiagnosticsWindow.xaml) | WPF windows, dialogs, and overlays; primary symbols: BetterBTD.Views.Windows.ChildSessionDiagnosticsWindow, FluentWindow |
| [ChildSessionDiagnosticsWindow.xaml.cs](../../../../../BetterBTD/Views/Windows/ChildSessionDiagnosticsWindow.xaml.cs) | WPF windows, dialogs, and overlays; primary symbols: ChildSessionDiagnosticsWindow |
| [ChildSessionWindow.xaml](../../../../../BetterBTD/Views/Windows/ChildSessionWindow.xaml) | WPF windows, dialogs, and overlays; primary symbols: BetterBTD.Views.Windows.ChildSessionWindow, Window |
| [ChildSessionWindow.xaml.cs](../../../../../BetterBTD/Views/Windows/ChildSessionWindow.xaml.cs) | WPF windows, dialogs, and overlays; primary symbols: ChildSessionWindow, NativeRect |
| [CollectionScriptBindingWindow.xaml](../../../../../BetterBTD/Views/Windows/CollectionScriptBindingWindow.xaml) | WPF windows, dialogs, and overlays; primary symbols: BetterBTD.Views.Windows.CollectionScriptBindingWindow, FluentWindow |
| [CollectionScriptBindingWindow.xaml.cs](../../../../../BetterBTD/Views/Windows/CollectionScriptBindingWindow.xaml.cs) | WPF windows, dialogs, and overlays; primary symbols: CollectionScriptBindingWindow |
| [GoldBalloonScriptBindingWindow.xaml](../../../../../BetterBTD/Views/Windows/GoldBalloonScriptBindingWindow.xaml) | WPF windows, dialogs, and overlays; primary symbols: BetterBTD.Views.Windows.GoldBalloonScriptBindingWindow, FluentWindow |
| [GoldBalloonScriptBindingWindow.xaml.cs](../../../../../BetterBTD/Views/Windows/GoldBalloonScriptBindingWindow.xaml.cs) | WPF windows, dialogs, and overlays; primary symbols: GoldBalloonScriptBindingWindow |
| [ImportProgressWindow.xaml](../../../../../BetterBTD/Views/Windows/ImportProgressWindow.xaml) | WPF windows, dialogs, and overlays; primary symbols: BetterBTD.Views.Windows.ImportProgressWindow, FluentWindow |
| [ImportProgressWindow.xaml.cs](../../../../../BetterBTD/Views/Windows/ImportProgressWindow.xaml.cs) | WPF windows, dialogs, and overlays; primary symbols: ImportProgressWindow |
| [KeyBindingsWindow.xaml](../../../../../BetterBTD/Views/Windows/KeyBindingsWindow.xaml) | WPF windows, dialogs, and overlays; primary symbols: BetterBTD.Views.Windows.KeyBindingsWindow, FluentWindow |
| [KeyBindingsWindow.xaml.cs](../../../../../BetterBTD/Views/Windows/KeyBindingsWindow.xaml.cs) | WPF windows, dialogs, and overlays; primary symbols: KeyBindingsWindow |
| [MaskWindow.xaml](../../../../../BetterBTD/Views/Windows/MaskWindow.xaml) | WPF windows, dialogs, and overlays; primary symbols: BetterBTD.Views.Windows.MaskWindow, Window |
| [MaskWindow.xaml.cs](../../../../../BetterBTD/Views/Windows/MaskWindow.xaml.cs) | WPF windows, dialogs, and overlays; primary symbols: MaskWindow |
| [MitchellScriptImportWindow.xaml](../../../../../BetterBTD/Views/Windows/MitchellScriptImportWindow.xaml) | WPF windows, dialogs, and overlays; primary symbols: BetterBTD.Views.Windows.MitchellScriptImportWindow, FluentWindow |
| [MitchellScriptImportWindow.xaml.cs](../../../../../BetterBTD/Views/Windows/MitchellScriptImportWindow.xaml.cs) | WPF windows, dialogs, and overlays; primary symbols: MitchellScriptImportWindow |
| [PickerWindow.xaml](../../../../../BetterBTD/Views/Windows/PickerWindow.xaml) | WPF windows, dialogs, and overlays; primary symbols: BetterBTD.Views.Windows.PickerWindow, FluentWindow |
| [PickerWindow.xaml.cs](../../../../../BetterBTD/Views/Windows/PickerWindow.xaml.cs) | WPF windows, dialogs, and overlays; primary symbols: CapturableWindow, PickerWindow, bool |
| [ScriptExecutionWindow.xaml](../../../../../BetterBTD/Views/Windows/ScriptExecutionWindow.xaml) | WPF windows, dialogs, and overlays; primary symbols: BetterBTD.Views.Windows.ScriptExecutionWindow, FluentWindow |
| [ScriptExecutionWindow.xaml.cs](../../../../../BetterBTD/Views/Windows/ScriptExecutionWindow.xaml.cs) | WPF windows, dialogs, and overlays; primary symbols: ScriptExecutionWindow |
| [ScriptNamePromptWindow.xaml](../../../../../BetterBTD/Views/Windows/ScriptNamePromptWindow.xaml) | WPF windows, dialogs, and overlays; primary symbols: BetterBTD.Views.Windows.ScriptNamePromptWindow, FluentWindow |
| [ScriptNamePromptWindow.xaml.cs](../../../../../BetterBTD/Views/Windows/ScriptNamePromptWindow.xaml.cs) | WPF windows, dialogs, and overlays; primary symbols: ScriptNamePromptWindow |
| [ScriptTagEditorWindow.xaml](../../../../../BetterBTD/Views/Windows/ScriptTagEditorWindow.xaml) | WPF windows, dialogs, and overlays; primary symbols: BetterBTD.Views.Windows.ScriptTagEditorWindow, FluentWindow |
| [ScriptTagEditorWindow.xaml.cs](../../../../../BetterBTD/Views/Windows/ScriptTagEditorWindow.xaml.cs) | WPF windows, dialogs, and overlays; primary symbols: ScriptTagEditorWindow |
| [TaskRuntimeWindow.xaml](../../../../../BetterBTD/Views/Windows/TaskRuntimeWindow.xaml) | WPF windows, dialogs, and overlays; primary symbols: BetterBTD.Views.Windows.TaskRuntimeWindow, FluentWindow |
| [TaskRuntimeWindow.xaml.cs](../../../../../BetterBTD/Views/Windows/TaskRuntimeWindow.xaml.cs) | WPF windows, dialogs, and overlays; primary symbols: TaskRuntimeWindow |
| [TextFileEditorWindow.xaml](../../../../../BetterBTD/Views/Windows/TextFileEditorWindow.xaml) | WPF windows, dialogs, and overlays; primary symbols: BetterBTD.Views.Windows.TextFileEditorWindow, FluentWindow |
| [TextFileEditorWindow.xaml.cs](../../../../../BetterBTD/Views/Windows/TextFileEditorWindow.xaml.cs) | WPF windows, dialogs, and overlays; primary symbols: TextFileEditorWindow |

### `BetterBTD/Views/Windows/Overlay`

| File | Description |
| --- | --- |
| [DeploymentOverlayElement.cs](../../../../../BetterBTD/Views/Windows/Overlay/DeploymentOverlayElement.cs) | WPF windows, dialogs, and overlays; primary symbols: DeploymentMarker, DeploymentOverlayElement |
| [MaskOverlayAnchorElement.cs](../../../../../BetterBTD/Views/Windows/Overlay/MaskOverlayAnchorElement.cs) | WPF windows, dialogs, and overlays; primary symbols: MaskOverlayAnchorElement |
| [MaskOverlayElement.cs](../../../../../BetterBTD/Views/Windows/Overlay/MaskOverlayElement.cs) | WPF windows, dialogs, and overlays; primary symbols: MaskOverlayElement |
| [MaskOverlayLineElement.cs](../../../../../BetterBTD/Views/Windows/Overlay/MaskOverlayLineElement.cs) | WPF windows, dialogs, and overlays; primary symbols: MaskOverlayLineElement |
| [MaskOverlayRectangleElement.cs](../../../../../BetterBTD/Views/Windows/Overlay/MaskOverlayRectangleElement.cs) | WPF windows, dialogs, and overlays; primary symbols: MaskOverlayRectangleElement |
| [MaskOverlaySurface.cs](../../../../../BetterBTD/Views/Windows/Overlay/MaskOverlaySurface.cs) | WPF windows, dialogs, and overlays; primary symbols: MaskOverlaySurface |
| [MaskOverlayTextElement.cs](../../../../../BetterBTD/Views/Windows/Overlay/MaskOverlayTextElement.cs) | WPF windows, dialogs, and overlays; primary symbols: MaskOverlayTextElement |
