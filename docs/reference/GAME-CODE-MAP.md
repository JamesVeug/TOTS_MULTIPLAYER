# Game code map

A tour of *Tales of the Shire*'s own code, for someone patching it. Paths are relative to `Decompiled/Assembly-CSharp/`. Everything here comes from reading the decompiled source, not from running the game.

## Shape of the codebase

Game code lives in namespace `TotS` (about 2,900 files). The biggest areas: `UI` (304), `Scripts` (104), `Lorebook` (95), `Quests` (90), `Data` (82), `ConditionalActions` (81), `Items` (72), `Audio` (67), `Character` (55), `Tutorialisation` (52), `Cooking` (51), `SharedMeals` (50). Other roots: `Lab42` (platform and event utilities), `WW` (studio utilities), `Articy` (dialogue), and third-party packages.

Patterns used everywhere:

- **`Singleton<T>`** (`Singleton.cs`) — most managers. `Singleton<X>.Instance`, `Singleton<X>.Exists`.
- **Managers are prefabs.** `TotS/SystemManager.cs` instantiates the boot-level ones once (`SaveGameManager`, `StreamingManager`, `TotsSystemGameStates`, `UnlockManager`, …). `TotS/GameManager.cs` (`InstantiateManagers`) lives in the world scene and instantiates the gameplay ones (`PlayerManager`, `InventoryManager`, `ItemManager`, `QuestManager`, …) on every world load; they are destroyed when the world unloads.
- **`WDebug<T>`** — each manager declares a nested `WDebug` logger class.
- **protobuf-net** for most persistent data (`[ProtoContract]` classes, `Serializer.SerializeWithLengthPrefix`).
- **UniTask** for async.
- **Empty `catch` blocks** around many cross-system calls.

## Boot and game states

| Piece | File | Role |
|---|---|---|
| `BootStrap` | `TotS/BootStrap.cs` | First scene; brings up managers. |
| `GameManager` | `TotS/GameManager.cs` | Instantiates manager prefabs. |
| `GameStateManager` | `TotS/` | Generic hierarchical state machine. |
| `TotsSystemGameStates` | `TotS/TotsSystemGameStates.cs` | The top-level states: Legal, FrontEnd, InWorld, Quitting. `LoadWorld()`, `LoadFrontEnd()`, `BootFrontEnd()`. `Current` returns FrontEnd / InWorld / Loading. |
| `InWorldGameState` | `TotS/InWorldGameState.cs` | On enter, asks `StreamingManager` for the world scene and enables `LoadingWorldGameState`. On exit, unloads and raises `ExitInWorldGameEvent`. |
| `LoadingWorldGameState` | `TotS/` | Loading screen; waits for streaming and for every registered `IWorldLoadingScreenHoldable`; then `LoadComplete()` raises `LoadingWorldCompletedEvent`. |
| `FrontEndMainMenuPage` | `TotS/UI/FrontEndMainMenuPage.cs` | Main menu. `OnNewGame`, `OnContinue`, `OnLoadGame`. |
| `TotsGameStates` | `TotS/` | `ExitGame`, `RestartGame`. |

The world is streamed: `TotS/Streaming/` loads and unloads scene chunks and owns the placed objects inside them.

## Events

`TotS/Events/GameEvents.cs` — `GameEvents<T> where T : GameEvent`:

- `Listen(Action<T>)` / `Ignore(Action<T>)` / `Raise(T)`.
- A second listener form `Action<T, bool>` also receives "reset" notifications; the bool is `true` for a real raise.
- An event type can register a callback that immediately replays the current value to new listeners (the clock uses this).
- `Ignore(Action<T, bool>)` throws if the listener was not registered; `Ignore(Action<T>)` silently does nothing.

Events useful to multiplayer: `LoadingWorldCompletedEvent`, `ExitInWorldGameEvent`, `DayTransitionEvent`, `SaveGameLoadedEvent`, and the date/time tick, period, season and weather events raised by `DateTimeManager`.

There is also an older `Lab42.Lab42Events.GameEvents` static class used for character activation events.

## Save systems

The mechanics of `SaveGameManager` are described in `docs/systems/09-world-sync-and-save-data.md`. This section is the inventory of **what state exists**, because every row is something multiplayer must eventually share, keep per player, or ignore.

All 33 keys below were checked against the source. The "Persists" summaries come from one read-through of each class; open the file before relying on a detail. The "Scope" column is a first proposal, not a decision.

### World state (one shared copy)

| Key | Class (file under `TotS/`) | Ver | Persists | Format |
|---|---|---|---|---|
| `DateTime` | `DateTime/DateTimeManager.cs` | 1 | Year, month, day, hour, minute, period, times the player has fallen asleep. Weather is not saved here. | protobuf |
| `StreamingManager` | `Streaming/StreamingManager.cs` | 1 | Per streamed scene: dynamic items (ItemID, context, position, rotation, per-item data) and static items. This is where placed objects, plants and world props live. | binary blobs |
| `ItemManager` | `Items/ItemManager.cs` | 1 | Every item instance: type ID, ItemID, aspect data. The global item table that inventories refer to. | binary |
| `NPCManager` | `Character/NPCCharacter/NPCManager.cs` | 1 | Per NPC: position, rotation, cravings, mood, last meal, config index. | protobuf |
| `ShopStockHandler` | `BuySell/ShopStockHandler.cs` | 1 | Per shop: last refresh, days active, stocked items and quantities. | binary |
| `QuestManager` | `Quests/QuestManager.cs` | 2 | Active quests and their state, condition results, **all Articy global variables**. | protobuf |
| `SharedMealManager` | `SharedMeals/SharedMealManager.cs` | 1 | The queued shared meal: attendees, location, date. | protobuf |
| `SharedMealReferenceDataLookup` | `SharedMealReferenceDataLookup.cs` | 2 | History of completed shared meals. | binary |
| `ClubManager` | `Clubs/ClubManager.cs` | 1 | Per club: XP and level. | protobuf |
| `ClubMissionController` | `Clubs/Missions/ClubMissionController.cs` | 2 | Claimed and available club missions, last refresh. | binary |
| `StylingManager` | `Styling/StylingManager.cs` | 1 | Home styling choices. | protobuf |
| `UnlockManager` | `Unlock/UnlockManager.cs` | 1 | Unlocked feature/area strings and pending unlock requests. | protobuf |
| `GardenManager` | `Garden/GardenManager.cs` | 1 | Nothing (empty read/write). Garden contents are in `StreamingManager`. | — |

### Per-player state

| Key | Class | Ver | Persists | Format |
|---|---|---|---|---|
| `Player` | `PlayerManager.cs` | 2 | Position, facing, appearance (DNA / wardrobe / colour JSON), name, personality, equipped tool. | protobuf |
| `PlayerHands` | `PlayerHandManager.cs` | 1 | Unlocked tool slots, equipped tool index, stashed flag. | mixed |
| `InventoryManager` | `Inventory/InventoryManager.cs` | 2 | **Currency**, and every named inventory as a list of ItemIDs. Mixes personal (backpack, wardrobe) and household (storage, pantry) inventories in one block. | binary |
| `CharacterCustomisationManager` | `Customisation/CharacterCustomisationManager.cs` | 1 | Saved outfits. | protobuf |
| `Emotes` | `EmoteManager.cs` | 1 | Emote wheel loadout. | protobuf |
| `MailManager` | `Mail/MailManager.cs` | 2 | Active, queued and archived mail. | binary |
| `RelationshipManager` | `RelationshipManager.cs` | 2 | Per NPC friendship XP and flags; village points. | protobuf |
| `RewardsManager` | `RewardsManager.cs` | 1 | Unclaimed rewards. | protobuf |
| `NPCKnownInfoLookup` | `NPCKnownInfoLookup.cs` | 1 | What the player has learned about each NPC's tastes. | binary |
| `ItemReceivedLookup` | `ItemReferenceDataLookup.cs` | 1 | Encyclopedia progress: per item type counts and bests. | binary |
| `LookUpManager` | `Data/LookUpManager.cs` | 1 | Counts of items ever stored. | binary |
| `MiscReferenceDataLookup` | `MiscReferenceDataLookup.cs` | 2 | Emotes played, photos taken, play time. | binary |
| `FishingController` | `Fishing/FishingManager.cs` | 2 | Per fish bad-luck counters. | protobuf |
| `ButtonHuntingController` | `Foraging/Buttons/ButtonHuntController.cs` | 1 | Buttons found. | binary |
| `PlayerDailyActivityTracker` | `PlayerDailyActivityTracker.cs` | 1 | Day-start baselines for the daily recap. | protobuf |

### Local / presentation (probably never synced)

| Key | Class | Persists |
|---|---|---|
| `CameraManager` | `CameraManager.cs` | Camera pitch, yaw, zoom. |
| `TutorialManager` | `Tutorialisation/TutorialManager.cs` | Tutorial progress. |
| `TaskTrackerManager` | `TaskTrackerManager.cs` | Quest tracker pin. |
| `NewBadgeHandler` | `UI/NewBadgeHandler.cs` | "New" badges in the UI. |
| `ProgressionManager` | `Progression/ProgressionManager.cs` | Appears unused. |

### What this means for multiplayer

- **No save system stores a player identity.** Every system assumes one player. Per-player state for a second hobbit has to be stored somewhere new; that is what `NetworkPlayerSaveDataManager` is for.
- **`InventoryManager` is the hard one.** Currency plus personal and household inventories share one block and one manager. The vanilla manager reads and writes all of them, so the plugin leaves the household inventories entirely to it; only additional players' personal inventories are stored by the plugin.
- **Items are global.** Inventories hold `ItemID`s that point into `ItemManager`. Moving an item between players means agreeing on the item table, not just the inventory list.
- **Item IDs come from one counter that is not saved.** `ItemManager.m_NextItemId` (a `ulong`, through the private `NextItemId()`) numbers every item `CreateItem` and `CreateItemAndAttach` make; `ReadSaveGame` rebuilds it as the highest ID in the save plus one, `ReadEmptySaveGame` leaves it. This mod gives each player a range of it (G-09, `systems/09-world-sync-and-save-data.md` section 3).
- **Story state is Articy globals.** `QuestManager` saves every Articy variable; quests cannot be made per-player without splitting that.
- **The world's objects are in `StreamingManager`**, as opaque per-scene buffers. Live replication of placing, planting or harvesting needs hooks at the gameplay level, not at the save level.

### Read-time side effects

Loading is not passive. Notable effects when a system reads its data (relevant because the game replays a read whenever a system is added late, and because a join triggers a full load):

| System | Side effect |
|---|---|
| `PlayerManager` | Instantiates or re-registers the hobbit; applies appearance, outfits and unlocks in post-read. |
| `StreamingManager` | Unloads and reloads streamed scenes; instantiates and destroys placed objects. Queues async tasks. |
| `PlayerHandManager` | Attaches the equipped tool to the hobbit; needs `PlayerManager` and `ItemManager` loaded first. |
| `QuestManager` | Resets Articy globals, pumps the quest graph (can fire quest events). |
| `DateTimeManager` | Sets the clock and registers replay callbacks for time, season and weather events. The clock runs only while the active game state says `DateTimeRunning` (roaming, an encyclopedia page); every other state stops it, and the pause menu, pausing modals, saving and quitting also set `Time.timeScale` to 0 (`systems/15-clock-and-weather.md`). |
| `TutorialManager` | Stops and rebuilds the tutorial runner. |
| `SharedMealManager` | Queues the saved meal and may start it immediately. |
| `NPCManager` | On an empty read, rolls new-game NPC data. |
| `UnlockManager`, `MailManager`, `ClubMissionController`, `CharacterCustomisationManager` | Dispatch unlocks, add mail-related unlocks, activate missions, apply default outfits. |

Registration timing also varies: most systems add themselves in `OnEnable` and remove in `OnDisable`; a few use `Awake`/`Start`; `CameraManager` and `ButtonHuntController` never remove themselves.

## The player

| Type | File | Notes |
|---|---|---|
| `Player` | `TotS/Player.cs` | `CharacterBase` subclass. **Singleton by self-destruction**: `Awake` destroys the object if `Player.Instance` is already set. `Activate(fromSave)` wires animation events and, if not from a save, loads the default look. |
| `CharacterBase` | `TotS/Character/CharacterBase.cs` | State (`Awake` / `Activated` / `Deactivated`), `Hub`, `Art`. `OnEnable` resets state to `Awake`. `Awake` is empty. |
| `PlayerHub` | `TotS/Character/PlayerHub.cs` | Component hub: `Animator`, `PlayerMovement`, `DynamicCharacterArt`, … |
| `DynamicCharacterArt` | `TotS/DynamicCharacterArt.cs` | UMA avatar. `Get/SetDNAJSON`, `Get/SetWardrobeJSON`, `Get/SetColorJSON`, `Get/SetPersonalityName`, `LoadUmaRecipe`. |
| `PlayerMovement` | `TotS/PlayerMovement.cs` | Movement and pathfinding requests (`WarpToDestination`). |
| `PlayerCamera` | `TotS/PlayerCamera.cs` | The follow camera on the player prefab. |
| `PlayerManager` | `TotS/PlayerManager.cs` | `ActivePlayer`, `TryGetActivePlayer`, static `PlayerChanged` event, `m_PlayerPrefab`, `InitializePlayer` → `FindOrInstantiatePlayer` (reuses `Player.Instance`) → `RegisterPlayer` → `Activate`. `GetPlayerSpawnLocation` finds a `PlayerSpawnLocator` in the scene. |
| `PlayerHandManager` | `TotS/PlayerHandManager.cs` | The local player's tools and held items; a singleton. |

`PlayerManager.PlayerData` (a class) is the in-memory form of the saved hobbit: position, rotation, the three appearance JSON strings, unlocks, name, personality, tool index.

## Inventory and items

- `TotS/Inventory/InventoryManager.cs` creates the named inventories in `Awake` (`Backpack`, `Tools`, `Storage`, `Pantry`, `Recipes`, `Wardrobe`, `Quest`, `Mailbox`, `Gardening`, …) and exposes `GetInventory(id)`. It registers with the save manager in `OnEnable`.
- `TotS/Inventory/Inventory.cs` — a list of items with capacity; `ClearSaveGame()` empties it, `ReadSaveGame`/`WriteSaveGame` (de)serialize ItemIDs.
- `TotS/Items/ItemManager.cs` — owns item instances and item types; `GetItem(ItemID)`.

## Steam

`TotS/PublishingPlatforms/Steam/SteamManager.cs` initialises Facepunch.Steamworks (`SteamClient.Init`) and shuts it down on exit; `TotS/Input/InputManager.cs` listens for the Steam overlay. Nothing else in the game uses Steam networking, lobbies or identity, so those APIs are free for a mod to use. The shipped wrapper includes `SteamMatchmaking`, `SteamNetworkingSockets`, `SteamNetworking`, `SteamFriends` and `SteamUser` (`Decompiled/Facepunch.Steamworks.Win64/Steamworks/`).

## Where the plugin hooks in

| Game member | Patch (in `TOTS_Multiplayer/Patches/`) |
|---|---|
| `FrontEndMainMenuPage.Awake`, `.OnContinue`; `LoadGameButton.OnButtonClicked` | `FrontEndMainMenuPage_Patches.cs` — Multiplayer button, host on load |
| `TotsGameStates.ExitGame`, `.RestartGame` | `LorebookOptionsQuit_Patches.cs` — leave room |
| `PlayerManager.ReadSaveGame` (explicit interface impl) | `PlayerManager_Patches.cs` — transpiler, take over player creation |
| `Player.Awake`, `NPCPerformanceManager.OnCharacterActivationEvent` | `Player_Patches.cs` — allow remote hobbits |
| `InventoryManager.OnEnable`, `.OnDisable`, `.ReadEmptySaveGame` | `InventoryManager_Patches.cs` — register the multiplayer save system for the world, and remove it when the world goes |
| `SaveGameManager` and its nested `LoadOperation` / `SystemInfo` | `SaveGameManager_Patches.cs` — tracing; `SaveExceptionLogging_Patches.cs` — logs swallowed exceptions (trace mode only) |
| `LoadingWorldGameState.LoadComplete`, `GameManager.InstantiateManagers` | logging only |
| `LoadingWorldCompletedEvent` (listener, not a patch) | `Plugin.OnWorldLoaded` |
