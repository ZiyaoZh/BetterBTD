# BTD6 AutoVision

In-process frame recognition, controls, navigation, and versioned model data.

[Back to BetterBTD Source Index](../source-index.md)

## Related Indexes

- [BetterBTD Models](./betterbtd-models.md)
- [BetterBTD Services](./betterbtd-services.md)
- [BetterBTD Tests](./betterbtd-tests.md)

## Directory Summary

| Directory | Files |
| --- | ---: |
| `Btd6.AutoVision` | 4 |
| `Btd6.AutoVision/data` | 4 |
| `Btd6.AutoVision/src/Navigation` | 2 |
| `Btd6.AutoVision/src/Pages` | 12 |
| `Btd6.AutoVision/src/Recognition` | 13 |

## File Inventory

Paths are relative to the repository root. Open the linked file and verify current behavior before editing.

### `Btd6.AutoVision`

| File | Description |
| --- | --- |
| [Btd6.AutoVision.Core.csproj](../../../../../Btd6.AutoVision/Btd6.AutoVision.Core.csproj) | MSBuild project definition |
| [README.md](../../../../../Btd6.AutoVision/README.md) | Application source code |
| [VisionNavigator.cs](../../../../../Btd6.AutoVision/VisionNavigator.cs) | Application source code; primary symbols: VisionDecision, VisionNavigator |
| [VisionReader.cs](../../../../../Btd6.AutoVision/VisionReader.cs) | Application source code; primary symbols: VisionControl, VisionSnapshot, VisionReader |

### `Btd6.AutoVision/data`

| File | Description |
| --- | --- |
| [coop.json](../../../../../Btd6.AutoVision/data/coop.json) | Versioned recognition data and catalogs |
| [hero-titles.json](../../../../../Btd6.AutoVision/data/hero-titles.json) | Versioned recognition data and catalogs |
| [map-catalog.json](../../../../../Btd6.AutoVision/data/map-catalog.json) | Versioned recognition data and catalogs |
| [recognition.json](../../../../../Btd6.AutoVision/data/recognition.json) | Versioned recognition data and catalogs |

### `Btd6.AutoVision/src/Navigation`

| File | Description |
| --- | --- |
| [NavigationGraph.cs](../../../../../Btd6.AutoVision/src/Navigation/NavigationGraph.cs) | Single-player navigation graph and planner; primary symbols: EdgeUse, PageEdge, PageEvent, NavigationGraph |
| [NavigationPlanner.cs](../../../../../Btd6.AutoVision/src/Navigation/NavigationPlanner.cs) | Single-player navigation graph and planner; primary symbols: NavigationDestination, NavigationGoal, NavigationStep, NavigationDecision, NavigationPlanner |

### `Btd6.AutoVision/src/Pages`

| File | Description |
| --- | --- |
| [BasicPage.cs](../../../../../Btd6.AutoVision/src/Pages/BasicPage.cs) | Page, popup, and observable control definitions; primary symbols: BasicPage, RewardPage |
| [BattleMenus.cs](../../../../../Btd6.AutoVision/src/Pages/BattleMenus.cs) | Page, popup, and observable control definitions; primary symbols: PausePage, VictoryStatsPage, VictoryRewardsPage, MapReviewPage, GameOverStatsPage |
| [BattlePage.cs](../../../../../Btd6.AutoVision/src/Pages/BattlePage.cs) | Page, popup, and observable control definitions; primary symbols: BattlePage, TeammateControl |
| [CoopPages.cs](../../../../../Btd6.AutoVision/src/Pages/CoopPages.cs) | Page, popup, and observable control definitions; primary symbols: CoopMapsPage, CoopMapInfo, CoopMapCard, CoopLobbyPage |
| [EntryPages.cs](../../../../../Btd6.AutoVision/src/Pages/EntryPages.cs) | Page, popup, and observable control definitions; primary symbols: HomePage |
| [GameControls.cs](../../../../../Btd6.AutoVision/src/Pages/GameControls.cs) | Page, popup, and observable control definitions; primary symbols: ControlAvailability, GameControl, ObservedControl, Button, CollectionCard |
| [GamePage.cs](../../../../../Btd6.AutoVision/src/Pages/GamePage.cs) | Page, popup, and observable control definitions; primary symbols: ControlContainer, NavigationRole, GamePage |
| [GamePages.cs](../../../../../Btd6.AutoVision/src/Pages/GamePages.cs) | Page, popup, and observable control definitions; primary symbols: GamePages |
| [GamePopup.cs](../../../../../Btd6.AutoVision/src/Pages/GamePopup.cs) | Page, popup, and observable control definitions; primary symbols: GamePopup, GamePopups |
| [HeroesPage.cs](../../../../../Btd6.AutoVision/src/Pages/HeroesPage.cs) | Page, popup, and observable control definitions; primary symbols: HeroesPage, HeroInfo, HeroCardState, HeroCard, SelectHeroButton |
| [MonkeyInventoryPage.cs](../../../../../Btd6.AutoVision/src/Pages/MonkeyInventoryPage.cs) | Page, popup, and observable control definitions; primary symbols: MonkeyUpgradesPage, MonkeySlot, MonkeyInventoryPage |
| [SelectionPages.cs](../../../../../Btd6.AutoVision/src/Pages/SelectionPages.cs) | Page, popup, and observable control definitions; primary symbols: MapTier, SelectionPage, MapsPage, Difficulty, DifficultyPage |

### `Btd6.AutoVision/src/Recognition`

| File | Description |
| --- | --- |
| [BattleHud.cs](../../../../../Btd6.AutoVision/src/Recognition/BattleHud.cs) | Visual feature matching, HUD values, cards, and frame stabilization; primary symbols: BattleHud |
| [BattleMapConfirmation.cs](../../../../../Btd6.AutoVision/src/Recognition/BattleMapConfirmation.cs) | Visual feature matching, HUD values, cards, and frame stabilization; primary symbols: BattleMapConfirmationPopup, DialogMessage, MapConfirmButton, BattleMapConfirmation |
| [BattleNumbers.cs](../../../../../Btd6.AutoVision/src/Recognition/BattleNumbers.cs) | Visual feature matching, HUD values, cards, and frame stabilization; primary symbols: BattleNumbers |
| [CardLock.cs](../../../../../Btd6.AutoVision/src/Recognition/CardLock.cs) | Visual feature matching, HUD values, cards, and frame stabilization; primary symbols: CardLock |
| [CollectionEvent.cs](../../../../../Btd6.AutoVision/src/Recognition/CollectionEvent.cs) | Visual feature matching, HUD values, cards, and frame stabilization; primary symbols: CollectionEvent |
| [CoopRecognition.cs](../../../../../Btd6.AutoVision/src/Recognition/CoopRecognition.cs) | Visual feature matching, HUD values, cards, and frame stabilization; primary symbols: CoopRecognition, Patch |
| [HeroSelection.cs](../../../../../Btd6.AutoVision/src/Recognition/HeroSelection.cs) | Visual feature matching, HUD values, cards, and frame stabilization; primary symbols: HeroSelection, struct, Pixels |
| [MapSelection.cs](../../../../../Btd6.AutoVision/src/Recognition/MapSelection.cs) | Visual feature matching, HUD values, cards, and frame stabilization; primary symbols: MapBorder, MapProgress, MapSelection, MapTemplate, Frame |
| [ModeSelection.cs](../../../../../Btd6.AutoVision/src/Recognition/ModeSelection.cs) | Visual feature matching, HUD values, cards, and frame stabilization; primary symbols: ModeIndicators, ModeSelection |
| [PauseSettings.cs](../../../../../Btd6.AutoVision/src/Recognition/PauseSettings.cs) | Visual feature matching, HUD values, cards, and frame stabilization; primary symbols: PauseSettings |
| [RaceTimes.cs](../../../../../Btd6.AutoVision/src/Recognition/RaceTimes.cs) | Visual feature matching, HUD values, cards, and frame stabilization; primary symbols: RaceTimes |
| [RecognitionState.cs](../../../../../Btd6.AutoVision/src/Recognition/RecognitionState.cs) | Visual feature matching, HUD values, cards, and frame stabilization; primary symbols: RecognitionState |
| [Recognizer.cs](../../../../../Btd6.AutoVision/src/Recognition/Recognizer.cs) | Visual feature matching, HUD values, cards, and frame stabilization; primary symbols: Area, VisualControl, ProfileDefinition, Detection, FrameFeatures |
