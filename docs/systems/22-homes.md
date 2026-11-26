# 22 — A home for each player (investigation, BACKLOG A-18)

**State:** an investigation, done 2026-11-27: these findings and two spikes, both test aids (`HomeSpike.cs`, `MailboxPeopleTab.cs`, `Patches/MailboxUIScreen_Patches.cs`, the forced unload in `Patches/StreamingScene_Patches.cs`, the tool `multiplayer_test_home`). **Not a feature:** nothing here keeps a second home in a save, and a player never sees the spikes (the tab appears only after a test asks for it). Seen in game on 2026-11-27 (`TEST-RUNS.md`, A-18): one game switched its home for another and back several times, from the tool and from a People tab on the letterbox screen. The questions are A-18's (`BACKLOG.md`); each answer says what was seen and what was only read. The decisions already taken are the user's (2026-11-26, in A-18): a home is chosen at the letterbox on a tab of people, switching takes the player to the letterbox, the letterbox shows the player's own letters and the tales' letters, anyone may visit any home at any time (so the host's world keeps every home), and each home's owner sets who may edit it, the host's default for new saves being "only the owner".

**The idea:** one village, but each player has a home of their own in the same place, laid over the game's one home. A player chooses whose home to see at the letterbox; each game shows one home at a time.

## Summary

- **It can be done, and the switch itself is cheap:** a home is two halves the game already keeps apart from everything else, and both can be swapped on one game while it runs. Seen: 0.6-0.7 s per switch, the furniture (98 placed items) and the styling (173 surfaces) going and coming back exactly (every item at its place, the styling's fingerprint as before), with no exception from the swap, while the player stood outside or inside the home.
- **The furniture is not in the home's scene.** The game files a placed item under the world tile beneath it (`Kinetic.GetStreamingScene`: by position, on the grid only), so the home's furniture and bed are in `World_2_2` with the garden path and the outdoor chairs. A home's furniture has to be kept by this mod as a list per home (item ID and place), not as a scene buffer. The interior scene `HouseInterior` holds only the styling: its 173 static items are the styled surfaces, the home's outside walls and frames included.
- **What makes it more than a switch:** the host decides by its live objects, but it shows one home. A change in a home the host does not show (a player decorating their own home while the host is in another) needs that home to be an area of its own in G-11's sense: decided by the first player showing it, who sends the host snapshots. The night (G-23's beds), the kitchen (A-06's one cook per kitchen), a shared meal at home (A-08) and a new player's first home (the game's starting furniture is in the world tile, so a home with no buffer is empty: no bed) each need a rule.
- **Recommendation (decided by Claude, review):** worth doing, as five tasks (about seven sessions): the tales' letters to everyone first (small, independent), then homes kept and visited with editing in a home only while the host shows it, then editing in any home (a home as an area), then who may edit, then beds, kitchens and meals per home. Follow-up tasks A-18a to A-18e in `BACKLOG.md`. Six decisions for the user, below.

## The spikes' test aids

- **`multiplayer_test_home {to}`** (offline or hosting alone): this game shows another home, kept in memory under any name (`own` is the home the world loaded with; a name not seen before is a home with no buffer). In order: (1) every placed item whose bottom-most item stands inside a room of the home (a `DecorationAreaContents` polygon, with a home interior floor under it) is taken out of the world with G-18's `DecorSync.Hide` (stacked items first), its place kept; (2) `HouseInterior` is unloaded (a prefix on `StreamingSceneLoaderRuntime.Update` passes `forceUnload` for its loader), the buffer its unload writes kept as the old home's, the other home's buffer (or none) put in its place, and the scene let load again; (3) the other home's items shown with `DecorSync.Show` (what others stand on first). `keepFurniture` swaps the styling only. Nothing of it is saved: switch back before saving.
- **`multiplayer_test_home {tab: true}`**: from the letterbox's next opening, a third tab, **People**, after New Post and Letter Archive (RB from the archive, LB back): a copy of the Letter Archive tab added to the screen's `ModeSelectorUI` (so its look and LB / RB are the game's), and a row per home, a copy of the screen's own small button: "Your home", then every other player's record ("Balbo Smallburrow's home (away)"), the one shown marked. Choosing a row runs the switch above with the screen open. While the tab shows, the letters' list, the letter and the screen's archive / trash input are off.

## 1. What a home is in the game's data

Read in the code and seen in the running game (`multiplayer_styling`, `world_streaming`, `decorate_status`):

| Part | Where the game keeps it | Each home's? |
|---|---|---|
| **Styling** of walls, floors, ceilings, panelling, frames, windows, the fireplace, and the outside walls of the home | `HouseInterior`'s buffer: its static items are the 173 `StylingFeatureValueSwapper`s (`HouseInterior#13` ... `#542`), room by room (`House_UnlockArea_01` to `_05`). 75 KB (47 KB used) | **Yes**: swapped with the scene's buffer (seen) |
| **Furniture and decorations inside**, the **bed** among them | Dynamic items of the world tile under them (`World_2_2`: 179 dynamic items, 98 of them inside the home in the test save), in the tile's buffer with the outdoor items | **Yes**: kept by this mod as a list per home (seen) |
| The "apply everywhere" styles | `StylingManager`'s own save block, one per style category, no scene | Recommended: yes, with the home (not seen) |
| `HouseInterior_Room03` | A second overlay scene, loaded once its room is unlocked; no buffer in the test save | Yes, as `HouseInterior` (not seen: the room was locked) |
| The rooms (renovations) | Unlock keys `DECORATION_AREA_House_UnlockArea_01..05` in `UnlockManager`, bought at a `HomeProgressionWall` for coins or given by a quest (`QuestUnlockHomeArea`); `DecorationAreaManager` applies them when `HouseInterior` loads | **Decision 3** |
| Storage (the furniture's store), pantry, tools, chicken trough | `InventoryManager`'s household inventories, no scene (G-15) | **Decision 2** |
| Kitchen, pantry shelf, letter desk, wardrobe, mailbox, fireplace | Fixed objects of the scenes; the same in every home. The kitchen is one `CookingController` (`CookingManager.m_CurrentCookingController`) | Fixed; the kitchen needs a rule (section 3) |
| The garden, the homestead outside, the chickens | World tiles' items and global unlocks (`GARDEN_AREA_*`); one `HomesteadBoundary` | Recommended: stay the household's (the village everyone shares) |
| Mail | Each game's `MailManager` is its player's (A-05) | Already each player's |

Nothing in the game reads `HouseInterior`'s buffer by name; only `DecorationAreaManager` (it re-applies the rooms' unlocks and provisional surfaces when the scene loads, which the switch relies on) and `ExteriorHomeFacade` (a stand-in outside shown while the interior is not loaded) name the scene.

## 2. Keeping several

- **A home is** its owner's user ID, the interior buffers (`HouseInterior`, and `HouseInterior_Room03` once unlocked), the list of its placed items (item ID, place, what it stands on, display state: G-18's `DecorWhere`, about 40 bytes an item, about 4 KB for 98 items), the "apply everywhere" styles, its edit setting (section 5) and, per decision 2, its storage. About 80 KB a home, most of it the interior buffer (75 KB, of which the game's writer leaves the last 28 KB unused).
- **Where:** in the owner's record on the host (`NetworkPlayerData`, a new part with a save block version), which already survives the owner's absence, the host playing alone and the mod's removal (G-21, 4.11). The items of a home's furniture stay in the host's `ItemManager` with no context while the home is not shown; the game never clears them (4.11 showed it keeps items nothing refers to), so a save loaded without the mod keeps them.
- **The host's own home is the game's:** the host's save always writes the host's home into the game's own blocks (`HouseInterior`'s buffer, the tile), exactly as an unmodded save would, so a save loaded offline or without the mod shows the host's home as it was. A host visiting another home when it saves shows its own for the write and goes back (0.6 s, behind the save screen); every other home is in its owner's record.
- **A new player's home** (one with no record of a home): the spike's home with no buffer is the game's default styling and **no furniture at all**, not even a bed: the game's starting furniture comes from the world tile's initial items, which load only in a tile with no buffer (a new game). **Decision 1.**
- **Item IDs:** a home's furniture made by its owner's game is in its owner's range (G-09); nothing new.

## 3. Showing one

- **The switch** (seen): about 0.6 s, the interior's unload 0.05-0.08 s and its load 0.5 s, the furniture's hide and show within the same frames. Each game shows one home, chosen by its player; it tells the room which (a small Host-sequenced packet, in the join snapshot). A joiner shows its own home once loaded (set before the interior's first load, as G-12 sets an area's buffer).
- **Serving a home** the host does not show: a game about to show a home asks the host for it (interior buffers, the furniture list, the item records it refers to), as G-12's area copies do, and holds the interior's load until it is in.
- **Players in different homes** must not meet inside: a remote hobbit inside the home (the rooms' polygons with a floor under it, the spike's test) showing another home than this game's is hidden (its renderers, as A-09 hides hobbits in a cutscene, its name tag and chat bubble, its colliders); outside, everyone sees everyone. A-16's map marker of a player inside a home says whose ("at Balbo's home"). At the door a hobbit going into another home vanishes as it steps in.
- **Changes need an authority per home.** Today the host decides decorating (G-18) and styling (A-12) against its live objects and tables; it can do that only in the home it shows. A home the host does not show is like an area it has not loaded, and the user's rule (`14-authority-and-areas.md`) already answers it: the first player showing it decides it and sends the host snapshots (its interior buffer and furniture list), handed on as G-11's areas are. That is A-18c; until then (A-18b) a home is editable only while the host shows it, and view-only otherwise.
- **What the game expects of one home** (read; the night, the kitchen and meals not seen):
  - **The night (G-23, A-13):** the game wakes the player beside a bed among the placed items of the home it shows (`PlayerSleepController.GetWakeUpLocation`: a `DayTransitionTrigger` in `HomeDecorSceneLayout.Areas`, else the spawn place). G-23 warps the others beside the host's bed, which is in the host's home only. Recommended: each player sleeps and wakes beside their own home's bed (their game shows their home for the night), and a player whose home has no bed passes out where they stand.
  - **The kitchen (A-06):** one cook per kitchen; with several homes the kitchen is one per home: the rule becomes one cook per home's kitchen (the host keys it by home).
  - **Shared meals at home (A-08):** the household's one meal, its venue's chairs fixed transforms (`SharedMealLocation.m_ChairNPCPairs`); at home the guests' table is in the runner's home. Recommended: a meal at home takes place in the home of the player who planned it, and players there see it; others see it when they show that home.
  - **Quests and cutscenes:** no quest places or counts items in the home (`QuestBehaviourPlaceDecoration` counts placements anywhere); the welcome quest's letterbox steps are outside. No code ties a cutscene to the home (whether a quest cutscene's scene data is set inside it was not looked at). Nothing to change found.

## 4. The switch, at the letterbox

- **Seen:** the People tab works as a tab of the game's own screen (the user's choice, A-18), with LB / RB and the game's tab look; choosing a row switched the home with the screen open, and the rows said which home is shown. A real tab would also say who is in the room, and keep the game's controller navigation (the spike's rows are selectable but the game's grid scrolling is not used).
- **The teleport to the letterbox** (the user's decision): every home's letterbox is the same letterbox, where the player already stands when choosing, so the switch moves nobody; the rule matters only if a home is ever chosen elsewhere.
- **The letters:** the letterbox already shows each game's own player's letters (A-05), whichever home it shows. The tales' letters (a quest step's `QuestBehaviourSendMail`) go today only to the player whose action moved the story (A-01's acting player, BUG-78); sending them to every player's letterbox does not depend on homes at all, so it can come first (A-18a, **decision 5**). Not checked: a claimed letter's personal items are the claimer's (A-05) and its household items the household's, told once; a copy for every player would presumably give each player the personal items and must not repeat the household's. That is the point to check when it is done.

## 5. Who may change a home

The user's decisions (2026-11-26): the owner sets who may edit their home, in the letterbox's mail tab; the host has a default for new saves; off by default. Worked out:

- **Editing** is decorate mode inside the home (G-18's take, place, stash), the styling screen (A-12), and the home's storage if decision 2 makes it the home's. A visitor who may not edit sees the home as it is: decorate mode and the styling screen do not open inside it (the game's own refusal sound, and a toast saying whose home it is).
- **The choices:** "Only me" and "Everyone" (**decision 6**: also "chosen players", which needs a picker of players).
- **Where it is kept:** with the home in the owner's record. **The host's default** is a `Multiplayer` setting beside `Everyone Goes To Bed` (a host's rule carried to every game, as A-13's is), applied when a home is made: the homes of a new save, and the home of a player new to an older world.
- **Who decides:** the host (or, from A-18c, the home's deciding game) checks the home's setting in every decorating and styling action and refuses a player who may not edit, whose game puts the item back (G-18's refusal).

## 6. Size, and a smaller first step

| Task | What | Sessions |
|---|---|---|
| A-18a | The tales' letters in every player's letterbox (independent of homes) | 1 |
| A-18b | Several homes in the host's save, each game showing the one its player chose at the letterbox's People tab: records, saving the host's own home in the game's blocks, a new player's first home, serving a home, which home each player shows, hobbits hidden inside other homes, the map marker. Editing only in a home the host shows | 2-3 |
| A-18c | Editing in any home: a home as an area, decided by the first player showing it, snapshots to the host, decorating and styling keyed by home | 2 |
| A-18d | Who may edit: the owner's setting in the mail tab, the host's default, refusals | 1 |
| A-18e | The night (each beside their own home's bed), one cook per home's kitchen, a shared meal at home in its planner's home, the storage per home if decided | 1-2 |

**The smaller step the task asked about** (several homes kept, switched only by the host, everyone in the same one) is not worth doing on its own: it would build the records and the switch (most of A-18b) but none of what makes a home a player's own, and everyone would see the host's choice. A-18b with view-only homes the host does not show is the smaller step instead.

**Risks:** the night and meals are the parts most tied to one home (A-18e); a save with many homes grows by about 80 KB a home before compression; `HouseInterior_Room03` not seen; the furniture test (a room's polygon with a home floor under it) counted a washing sink and a plant pot 12 m in from the letterbox as outside (whether they stand inside the home was not checked); the spike's switch while another player stands inside was not tried (two players were not used).

## Decisions for the user

1. **A new player's first home:** (a) the game's starting furniture, new items of the same kinds at the same places as a new game's home (recommended: a bed and the basics, as a new game starts), (b) empty with the default styling (the player furnishes it from storage), (c) a copy of the host's home as it is when they join.
2. **The storage:** (a) the furniture's Storage is each home's, the pantry, tools and chicken trough stay the household's (recommended: furniture put away stays with its home; food stays shared as A-06 made it), (b) all household inventories stay shared (simplest; any player can furnish their home from the shared storage), (c) every household inventory per home.
3. **The rooms (renovations):** (a) the household's: a room unlocked by anyone opens in every home (recommended for A-18b; the story's rooms are the household's anyway), (b) each home's own (bought by its owner).
4. **The outside walls:** the game keeps the home's outside walls and frames with its inside styling, so each game shows the outside of the home it shows (two players at the door may see different front walls). (a) keep it so (recommended, as the game stores it), (b) the outside is the household's (left out of each home's styling).
5. **The tales' letters:** (a) first, as A-18a, before the homes (recommended), (b) with the homes.
6. **Who may edit, the choices:** (a) "Only me" and "Everyone" (recommended first), (b) also chosen players.

Also recommended, not asked: only the home's inside is each player's (the garden and homestead outside stay the household's); each player sleeps in their own home's bed.

## Notes: the read-through's references

- `Kinetic.GetStreamingScene`, `Kinetic.Start`, `SweepDirty` → `StreamingManager.GetStreamingScene(position)` → `StreamingWorld.GetScene` (grid only): where a placed item is filed.
- `StreamingScene.LoadEnd` (a null buffer: initial items and `ReadEmpty`), `UnloadStart` (the buffer written), `StreamingSceneLoaderRuntime.Update(forceUnload)`: the switch's reload.
- `DecorationAreaContents` (`Boundary`, `ContainsWorldPoint`, `PlaceablesInArea`), `DecorationAreaManager.OnStreamingSceneLoaded`, `DecorationAreaUnlockHandler` (`DECORATION_AREA_`), `HomeProgressionWall`, `QuestUnlockHomeArea`.
- `PlayerSleepController.GetWakeUpLocation`, `BedSpawnPointProvider`, `DayTransitionTrigger`: the bed.
- `MailboxUIScreen` (`DisplayState`, `OnCycleCategoryLeft/Right`, `m_ModeSelectorUI`), `ModeSelectorUI.m_ModeButtons`, `ModeSelectorButton`: the tab.
- `CookingManager.m_CurrentCookingController`, `SharedMealLocation.m_ChairNPCPairs`, `QuestCostsManager.m_PlayerHomeLocationConfig`: the kitchen and meals.
