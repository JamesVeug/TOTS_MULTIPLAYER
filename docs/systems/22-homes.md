# 22 — A home for each player (investigation, BACKLOG A-18)

**State:** an investigation, done 2026-11-27, then A-18b's work. **A-18b done 2026-11-28** (seen with two and three copies, `TEST-RUNS.md`): the tools and recipes each player's own (section 6), homes kept and shown (section 8), and every game showing its player's home: served by the host, chosen at the letterbox's People tab with Make a new home, hidden hobbits, the edit rule (section 9). **A-18f done 2026-11-29** (seen with two copies, `TEST-RUNS.md`): Bring my home from a save (section 10). **A-18c done 2026-11-29** (seen with two and three copies, `TEST-RUNS.md`): a player's home the host does not show is decided by the first player showing it, who sends the host snapshots (section 11); since 2026-11-29 the host's own home too (the user: no special rule for it). **A-18d done 2026-11-29** (seen with two and three copies, `TEST-RUNS.md`): each owner chooses who may change their home, at the letterbox's People tab, with the host's default for new homes (section 12). **A-18e done 2026-11-29** (seen with two copies, `TEST-RUNS.md`): beds, kitchens and shared meals per home, then each home's eggs (section 13). **A-18 is complete.**

**The user's decisions:**
- **2026-11-26, in A-18:**
  - A home is chosen at the letterbox on a tab of people.
  - Switching takes the player to the letterbox.
  - The letterbox shows the player's own letters and the tales' letters.
  - Anyone may visit any home at any time, so the host's world keeps every home.
  - Each home's owner sets who may edit it. The host's default for new saves is "only the owner".
- **2026-11-27,** answering this page's decisions (Decisions, below):
  - A home is the whole homestead: the house inside and out, and the garden.
  - Every store in it is the home's.
  - A room unlocked opens in every home.
  - A player joining has no home until they make a new one, or bring one from a save of theirs, at the letterbox.
  - The edit choices are "Only me", "Everyone" and chosen players.
  - Then, "A" to decisions 5 and 7: the tales' letters reach every player first, before the homes; each player's tools and recipes are their own.
  - Taken as the user's "A" too, review: a letter's gift goes to every player who opens their copy.
- **2026-11-29,** reviewing A-18c: "the host's home shouldn't have any special behavior". The host's own home is decided as any other: by the host while the host shows it, else by the first client showing it (section 11).

**The idea:** one village, but each player has a homestead of their own in the same place, laid over the game's one: the house inside and out, the garden, and the stores. A player chooses whose home to see at the letterbox; each game shows one home at a time.

## Summary

- **It can be done, and the switch itself is cheap.** A home is two halves the game already keeps apart from everything else, and both can be swapped on one game while it runs. Seen:
  - 0.6-0.7 s per switch.
  - The furniture (98 placed items) and the styling (173 surfaces) went and came back exactly: every item at its place, the styling's fingerprint as before.
  - No exception from the swap, with the player standing outside or inside the home.
  - The spike switched the house's inside only. The garden's beds and plants and the outside's decorations are the same kind of item and were not tried.
- **The furniture is not in the home's scene.** The game files a placed item under the world tile beneath it (`Kinetic.GetStreamingScene`: by position, on the grid only). So the home's furniture and bed are in `World_2_2`, along with everything placed in the garden.
  - The game's polygon for where decorating and planting are allowed is `HomeDecorationHomesteadBoundary` (`DecorationManager.HomesteadBoundary`). Everything placed inside it is in the world tiles under it: furniture, garden beds, their plants, outdoor decorations.
  - So this mod has to keep a home's placed items as a list per home (item ID and place), not as a scene buffer.
  - The interior scene `HouseInterior` holds only the styling: its 173 static items are the styled surfaces, the home's outside walls and frames included.
- **What makes it more than a switch:**
  - **Authority:** the host decides by its live objects, but it shows one home. A change in a home the host does not show (a player decorating or gardening at their own home while the host is in another) needs that home to be an area of its own in G-11's sense: decided by the first player showing it, who sends the host snapshots.
  - **The garden:** a home's garden must grow while nobody shows it. The game grows a bed only while it is placed in the world. When a bed is taken out, the game empties its water and forgets its day (`GrowthMediumAspect.Instance.ContextChanged`), so hiding a garden with the game's calls would spoil it (section 3).
  - **Rules still needed:** the night (G-23's beds), the kitchen (A-06's one cook per kitchen), a shared meal at home (A-08), the eggs and a player's first home each need one.
- **Recommendation (decided by Claude, review):** worth doing, as six tasks (about ten sessions):
  1. The tales' letters (the user's decision 5: first).
  2. Homes kept and visited, with a new home made at the letterbox and editing only where the host shows.
  3. Bringing a home from a save.
  4. Editing in any home.
  5. Who may edit.
  6. Beds, kitchens, meals and eggs per home.

  These are A-18a to A-18f in `BACKLOG.md`.

## The test aids

- **`multiplayer_test_home {make}`** (offline or hosting alone, at the home): makes a player record a new home (section 8).
- **`multiplayer_test_home {to}`** (offline or hosting alone, at the home): this game shows a record's home (`to`: its user ID), or the game's own (`own`), section 8. The 2026-11-27 spike's version (a home in memory under any name, G-18's `DecorSync.Hide` for the furniture, nothing saved) is gone.
- **`multiplayer_test_home {choose}`**: a People tab row's key (`own`, `make`, `home:<user ID>`), as a click on it.
- **`multiplayer_test_home {saves: true}`**: this disk's saves, newest first, as Bring my home from a save lists them (section 10).
- **`multiplayer_test_home {bring}`**: a save's name: a client brings its own home from it (as the tab's row); the host or offline, a record's (`owner`: its user ID).
- **`multiplayer_test_home`** (no arguments): its report's `eggs` (A-18e): the live egg spawners with their eggs' IDs, last refresh, days to the next and streak, the trough, the base's spawners kept while another home shows, and the swaps, catch-ups and base writes; each home's summary counts its egg spawners and eggs.
- **`multiplayer_test_home {placed: true}`**: the shown homestead's live placed items, by item type and place (0.1 m), with a fingerprint: to compare a home on two games, or a brought home with its save loaded on its own.
- **`multiplayer_test_home {tab: true}`**: the People tab even offline with no other player (it shows by itself in a room or with other players' records). A third tab after New Post and Letter Archive (RB from the archive, LB back).
  - It is a copy of the Letter Archive tab added to the screen's `ModeSelectorUI`, so its look and LB / RB are the game's.
  - It has a row per home, a copy of the screen's own small button: "The host's home", then every other player's record ("Balbo Smallburrow's home (away)", "(none yet)" without a home), the one shown marked.
  - Choosing a row shows that home with the screen open.
  - While the tab shows, the letters' list, the letter and the screen's archive / trash input are off.

## 1. What a home is in the game's data

Read in the code and seen in the running game (`multiplayer_styling`, `world_streaming`, `decorate_status`):

| Part | Where the game keeps it | Each home's? |
|---|---|---|
| **Styling** of walls, floors, ceilings, panelling, frames, windows, the fireplace, and the outside walls of the home | `HouseInterior`'s buffer. Its static items are the 173 `StylingFeatureValueSwapper`s (`HouseInterior#13` ... `#542`), room by room (`House_UnlockArea_01` to `_05`). 75 KB (47 KB used) | **Yes**: swapped with the scene's buffer (seen) |
| **Furniture and decorations inside**, the **bed** among them | Dynamic items of the world tile under them. `World_2_2` has 179 dynamic items; 98 of them were inside the home in the test save. They sit in the tile's buffer with the outdoor items | **Yes**: kept by this mod as a list per home (seen) |
| **The garden and the outside**: garden beds and the plants in them, outdoor decorations, everything placed inside the homestead | Dynamic items of the world tiles under them, as the furniture. The homestead is `HomeDecorationHomesteadBoundary`, a polygon | **Yes** (the user, 2026-11-27): kept as the furniture is (not tried) |
| The "apply everywhere" styles | `StylingManager`'s own save block, one per style category, no scene | Recommended: yes, with the home (not seen) |
| `HouseInterior_Room03` | A second overlay scene, loaded once its room is unlocked; no buffer in the test save | Yes, as `HouseInterior` (not seen: the room was locked) |
| The rooms (renovations) and the garden's parts | Unlock keys in `UnlockManager`:<br>• Rooms: `DECORATION_AREA_House_UnlockArea_01..05`, bought at a `HomeProgressionWall` for coins or given by a quest (`QuestUnlockHomeArea`). `DecorationAreaManager` applies them when `HouseInterior` loads.<br>• Garden parts: `GARDEN_AREA_starter`, `Unlock_Garden_Area_2..5` (`GardenAreaUnlockController`) | **No, the household's** (the user, 2026-11-27): a room or garden part unlocked by anyone opens in every home (A-11's unlocks, as now) |
| Storage (the furniture's store), pantry, chicken trough | `InventoryManager`'s household inventories, no scene (G-15) | **Yes, every one** (the user, 2026-11-27: everything per home) |
| Tools and Recipes | Household inventories today, used away from the home:<br>• Tools: the watering can, the fishing rod and the rest a hobbit holds (`PlayerHandManager` takes them from it; `ToolUpgrades` swaps an upgrade into it).<br>• Recipes: the recipes known (the cooking screen's list, the encyclopedia) | **Each player's own**, like the backpack (the user, 2026-11-27, decision 7). Upgrades stay the household's unlocks, repeated on every game, each upgrading its own player's tools |
| Quest items | The household's Quest inventory (A-01) | No: the story's |
| The chickens and their eggs | The chickens come with unlocks. An egg spawner makes one egg per unlocked chicken, each from an item of the chicken trough (`SpawnCountOverrideOnePerUnlockedChicken`) | The chickens in every home (unlocks); each home's eggs from its own trough (A-18e, done: section 13) |
| Kitchen, pantry shelf, letter desk, wardrobe, mailbox, fireplace | Fixed objects of the scenes, the same in every home. The kitchen is one `CookingController` (`CookingManager.m_CurrentCookingController`) | Fixed; the kitchen needs a rule (section 3) |
| Mail | Each game's `MailManager` is its player's (A-05) | Already each player's |

Nothing in the game reads `HouseInterior`'s buffer by name. Only two parts of the game name the scene:
- `DecorationAreaManager` re-applies the rooms' unlocks and provisional surfaces when the scene loads; the switch relies on it.
- `ExteriorHomeFacade` is a stand-in outside, shown while the interior is not loaded.

## 2. Keeping several

- **A home is:**
  - its owner's user ID;
  - the interior buffers: `HouseInterior`, and `HouseInterior_Room03` once unlocked;
  - the list of its placed items inside the homestead, the garden's included. Each entry is the item ID, place, what it stands on and display state (G-18's `DecorWhere`), about 40 bytes; about 4 KB for the 98 items inside;
  - the "apply everywhere" styles;
  - its stores' items (Storage, pantry, chicken trough);
  - its edit setting (section 5).

  That is about 80 KB a home plus its garden, most of it the interior buffer (75 KB, of which the game's writer leaves the last 28 KB unused).
- **Where:** in the owner's record on the host (`NetworkPlayerData`, a new part with a save block version). That record already survives the owner's absence, the host playing alone and the mod's removal (G-21, 4.11).
  - The items of a home that is not shown stay in the host's `ItemManager`. The game never clears them (4.11 showed it keeps items nothing refers to), so a save loaded without the mod keeps them.
  - Their context while hidden is a question for the garden (section 3).
- **The host's own home is the game's.** The host's save always writes the host's home into the game's own blocks (`HouseInterior`'s buffer, the tiles, the household inventories), exactly as an unmodded save would. So a save loaded offline or without the mod shows the host's home as it was.
  - A host visiting another home when it saves shows its own for the write and goes back (0.6 s, behind the save screen).
  - Every other home is in its owner's record.
- **A player with no home** (the user, 2026-11-27):
  - A player joining a world has no home of their own. Their game shows the host's home, and they use it as every joiner does today, until they choose at the letterbox.
  - While they have none, the People tab offers **Make a new home** and **Bring my home from a save**, beside the homes they can visit.
  - **Claude's choice, review:** one home per player, so a player who has one is offered neither. Replacing a home is a later decision.
  - An older world's records (joiners before A-18) have no home either.
- **A new home** (decision 1; Claude's reading, review: the game's starting homestead, as a new game starts, the default styling, a bed and the basics).
  - The game makes it only in a new game. A world tile with no buffer loads its initial items from a scene of its own (`StreamedScene.InitialItemsScenePath` / `InitialItemsSceneReference`). `StreamingScene.ProcessInitialItems` turns each object into an item with its `IInitialItem.InitializeInitialItem`.
  - A new home would load those initial-item scenes of the tiles under the homestead, and make items, in the player's range, only of the objects inside the homestead.
  - `HouseInterior` with no buffer is the default styling (seen in the spike).
  - The stores start as a new game's (`InitialInventory`).
  - Read, not tried.
- **A home brought from a save** (decision 1):
  - **Choosing:** the player picks one of their own saves, the list the game's Load Game shows, on their own disk. This mod reads it without loading it, as it already reads a joiner's look from a save (`SaveFileReader.ReadSystemBlock`).
  - **What it takes from the save:**
    - The interior buffers, as they are: the same game build has the same styled surfaces.
    - Every dynamic item of the homestead's tiles whose place is inside the homestead. The tile buffer's item headers give item ID, context, place and turn, as `AreaState.DynamicItemIds` reads them.
    - Each of those items' record from the save's `ItemManager` block, as G-12 moves records.
    - The plants in its beds.
    - The "apply everywhere" styles.
    - Its stores' items.
  - **New IDs:** every item is made anew with an ID in the player's range, because the save's IDs are another world's and clash with the host's. So references between items (a plant's bed, an item standing on another) are written with the new IDs.
  - **Locked parts:** an item in a room or garden part this world has not unlocked goes into the home's Storage.
  - Read, not tried. The biggest unknown is which items' data holds other items' IDs.
- **Item IDs:** a home's items made by its owner's game are in its owner's range (G-09); nothing new.

## 3. Showing one

- **The switch** (seen for the house's inside): about 0.6 s. The interior's unload takes 0.05-0.08 s and its load 0.5 s; the furniture's hide and show happen within the same frames.
  - The whole homestead's items hide and show the same way. How long the garden's add was not measured.
  - Each game shows one home, chosen by its player, and tells the room which: a small Host-sequenced packet, also in the join snapshot.
  - A joiner with a home shows it once loaded, set before the interior's first load as G-12 sets an area's buffer. A joiner without one shows the host's.
- **Serving a home** the host does not show: a game about to show a home asks the host for it (interior buffers, the item list, the item records it refers to), as G-12's area copies do, and holds the interior's load until it is in.
- **Players in different homes** must not meet.
  - Inside the homestead's polygon, garden included since it differs per home, a remote hobbit showing a different home from this game's is hidden. That means its renderers (as A-09 hides hobbits in a cutscene), its name tag, its chat bubble and its colliders.
  - Outside the homestead everyone sees everyone.
  - A-16's map marker of a player in a homestead says whose ("at Balbo's home").
  - At the boundary, a hobbit going into another home vanishes as it steps in.
  - Not checked: where the letterbox stands against that line.
- **A home's garden while nobody shows it** (read, not tried):
  - **How the game grows a bed:** only while the bed is placed in the world, at a date change (`GrowthMediumAspect.Instance.DateChanged`). It waters the bed on a rainy or snowy day, grows each plant (`UpdatePlantGrowth`) and dries the bed by a day.
  - **What taking it out does:** taking a bed out of the world (any other context, as `DecorSync.Hide` does) empties its water and forgets its last day (`ContextChanged`).
  - **The way through:** the growth itself is item data and needs no scene object. So the host can grow every home's garden with the game's code if a hidden bed is kept as placed: its context and its date listener kept while this mod hides it.
  - How a hidden item is kept, so that this holds and a save loaded without the mod is still sound, is A-18b's first question.
- **A-18b's first question, answered from the game's code (2026-11-28; not yet tried):** a hidden home's items are kept **as the game keeps the items of a world tile that is not loaded.**
  - **What a tile's unload does:** it writes its dynamic items into its buffer and destroys the scene's objects. Each `Item` stays in the `ItemManager` in its placed context with no object (`Item.ContextObjectPossiblyUnloaded`). No context change is raised, so a bed keeps `m_PlacedInWorld` and its date listener, and grows at every date change. That is how a garden grows today while its player is in the village.
  - **What its load does:** for each buffered item, `Item.SwitchContext(context, place)` with the same context makes the object again (`DeferredItemReadData.ToItemReadData`). The same-context event re-arms a bed without emptying it (`UpdateWaterForWeather`, not `RemoveAllWater`).
  - **So hiding a home's item** destroys only its object, as the unload does: the item keeps its placed (or a plant its gardenable) context; its `DynamicStreamedItem.OnDestroy` takes it out of its tile's dynamic items, so the tile's buffer and the save no longer hold it; `Item`'s handler for a destroyed object does nothing. Plants on a bed are children of its object and go with it.
  - **Showing it** is a load's step: `Item.SwitchContext` with its context and place, then G-18's placing steps (`DecorSync.Show`'s parent, stack and display state; a plant re-parented to its bed as G-17's `Plant` does), in the tile under it.
  - **Not G-18's `DecorSync.Hide`**, which leaves the placed context (as a stash) and so empties a bed's water and forgets its day; the spike used it for the house's inside only.
  - **A save loaded without the mod:** a hidden item is in no tile's buffer, so the game never makes its object; its `Item` stays in the `ItemManager` unseen (the game keeps items nothing refers to, 4.11), a hidden bed growing on. The host's own home is the one shown when it saves (section 2), so that save shows the host's home as an unmodded save would.
  - **Corrected in the game (2026-11-28):** the game's item save (`ItemManager`'s block) keeps no item's context; a tile's buffer gives it as the tile loads. So after a load a hidden item is in the null context, and a hidden bed does not grow, until this mod places it again (section 8). Without the mod such an item stays in the null context, unseen.
- **Changes need an authority per home.**
  - Today the host decides decorating (G-18), styling (A-12), gardening (G-17, by area) and the household's stores (G-15) against its live objects and tables. It can do that only in the home it shows.
  - A home the host does not show is like an area it has not loaded, and the user's rule (`14-authority-and-areas.md`) already answers it: the first player showing it decides it and sends the host snapshots of its interior buffer, item list and stores, handed on as G-11's areas are.
  - That is A-18c. Until then (A-18b) a home is editable only while the host shows it, and view-only otherwise.
- **What the game expects of one home** (read; the night, the kitchen and meals not seen):
  - **The night (G-23, A-13):** the game wakes the player beside a bed among the placed items of the home it shows (`PlayerSleepController.GetWakeUpLocation`: a `DayTransitionTrigger` in `HomeDecorSceneLayout.Areas`, else the spawn place). G-23 warps the others beside the host's bed, which is in the host's home only. Recommended: each player sleeps and wakes beside their own home's bed (their game shows their home for the night), and a player whose home has no bed, or who has no home, sleeps as now (beside the host's bed, or passing out where they stand).
  - **The kitchen (A-06):** one cook per kitchen. With several homes there is one kitchen per home, so the rule becomes one cook per home's kitchen, the host keying it by home; the pantry a cook uses is the home's (decision 2).
  - **Shared meals at home (A-08):** the household's one meal; its venue's chairs are fixed transforms (`SharedMealLocation.m_ChairNPCPairs`). At home the guests' table is in the runner's home. Recommended: a meal at home takes place in the home of the player who planned it, and players there see it; others see it when they show that home.
  - **The eggs:** the egg spawner is a static item of a world tile, so its state is one for all homes. Each home's eggs from its own trough need the spawner's state per home (A-18e).
  - **Quests and cutscenes:** no quest places or counts items in the home (`QuestBehaviourPlaceDecoration` counts placements anywhere); the welcome quest's letterbox steps are outside. No code ties a cutscene to the home; whether a quest cutscene's scene data is set inside it was not looked at. Nothing to change found.

## 4. The switch, at the letterbox

- **Seen:** the People tab works as a tab of the game's own screen (the user's choice, A-18), with LB / RB and the game's tab look. Choosing a row switched the home with the screen open, and the rows said which home is shown.
  - A real tab would also say who is in the room, offer a player with no home Make a new home and Bring my home from a save (a list of their saves), and keep the game's controller navigation.
  - The spike's rows are selectable, but the game's grid scrolling is not used.
- **The teleport to the letterbox** (the user's decision): every home's letterbox is the same letterbox, where the player already stands when choosing, so the switch moves nobody. The rule matters only if a home is ever chosen elsewhere.
- **The letters:** the letterbox already shows each game's own player's letters (A-05), whichever home it shows. The tales' letters reach every player, before the homes (decision 5, A-18a).

## 5. Who may change a home

The user's decisions (2026-11-26, 2026-11-27): the owner sets who may edit their home, in the letterbox's mail tab, with three choices; the host has a default for new saves; it is off by default. Worked out:

- **Editing** is everything that changes the home (Claude's reading, review):
  - decorate mode inside the homestead (G-18's take, place, stash);
  - the styling screen (A-12);
  - its stores (decision 2);
  - its garden: planting, watering, harvesting (G-17);
  - a meal's pantry ingredients at its kitchen (A-06).

  A visitor who may not edit sees the home as it is. Decorate mode and the styling screen do not open there, and a refused action plays the game's own refusal sound, with a toast saying whose home it is.
- **The choices** (the user, 2026-11-27): "Only me", "Everyone" and "Chosen players". The last is a list of the players this world knows (its records), ticked one by one.
- **Where it is kept:** with the home in the owner's record.
- **The host's default** is a `Multiplayer` setting beside `Everyone Goes To Bed`: a host's rule carried to every game, as A-13's is. It is applied when a home is made: the homes of a new save, and a home a player makes or brings later.
- **A player with no home lives in the host's.** The host's setting applies there, so with the default ("Only me") a joiner edits nothing until they make or bring a home of their own.
- **Who decides:** the host (or, from A-18c, the home's deciding game) checks the home's setting in every editing action and refuses a player who may not edit. That player's game puts the item back (G-18's refusal).
- **Built in A-18d** (2026-11-29): section 12.

## 6. Tools and recipes for a player new to a far-along world (decision 7)

The user asked (2026-11-27) how the game gives tools and recipes in single player, and whether a world the host has played far would stop a new player getting them once they are each player's own. This was read in the code, and the game's data was read in the running game (the test save, offline, with `multiplayer_acquisition` and `multiplayer_shops {database: true}`, read-only tools added for this).

**Tools come only through unlocks.**
- **The game has 10 tool unlocks** (`ToolUpgrades`, each a key and the tool it makes, replacing the one before):
  - the watering can at 3 levels;
  - the rod at 5 levels;
  - the shovel;
  - the lantern.
- **A new game's Tools inventory is empty.** Each tool comes from a reward that unlocks its key:

  | Tool | Reward | Whose |
  |---|---|---|
  | Small watering can, shovel, beginner rod | The opening tale's rewards (`Reward_MTV_Part_Of_Seeds`, `Reward_MTV_Completion_Gardening`, `Reward_MTV_Completion_Fishing`) | The story's |
  | Watering cans 2 and 3 | Nefi's friendship milestones (`Reward_RNE2`, `RNE3`) | The household's friendship (A-21) |
  | Rods 2 to 5 | Fishing club levels 2 to 5 | Each player's clubs |
  | Lantern | Foraging club level 2 | Each player's clubs |

- **No shop sells a tool**, and no reward gives one as an item.
- **The household's unlocks** (A-11): an unlock on any game is repeated on every game, and each game's `ToolUpgrades` makes the tool for its own player. So one player's upgrade gives every player's game the tool, a new player's included, once that game has the key.
- **The gap:** a player new to the world arrives with every key already in the world and an empty Tools inventory. The opening tale will not run again, so without help they would have no tools at all.
- **The fix:**
  - At a player's first join their game makes the tool of every tool key the world holds, as the game's `ToolUpgrades.DoUnlocked` does, in their range.
  - **Not blocked** after that.
  - The consequence: a new player starts with every upgrade the household has.
  - **Done** (A-18b, 2026-11-28, `OwnToolsAndRecipes.cs`): at every join, not only the first (a player away while a key was unlocked gets that tool too). The game's own `ToolUpgrades.Start` already runs every unlocked key again as a world loads, after the joiner's own tools went in; this mod's catch-up makes whatever is still missing.

**Recipes come from rewards; no shop sells one.** Of the game's 121 recipes, matched by item type (a recipe and its meal share a name):

| Recipes | Only from | Blocked for a new player? |
|---|---|---|
| 113 | Friendship level rewards (`Reward_<villager>_Level_<n>`, 15 villagers) | **Not while friendship is each player's** (A-03): a level's reward is queued whenever that player's friendship reaches the level (`RelationshipManager.QueueLevelRewards`), with no record of it being given before, so a new player earns each one again. **It would once friendship is the household's** (the user, 2026-11-27): a level is reached once for everyone, so a player who joins after it never reaches it. **Done in A-21 (2026-11-27, seen in game):** each level's reward goes to every player (its village point once), and a joiner gets those of every level the household has reached since its record (all of them for a new player) |
| 1 | The Foraging club | **No:** each player's own clubs |
| 5 | The story:<br>• the opening tale: Crispy Fish Pie, Tuckborough Pikelets, Cool Taters and Beans, Very Good Fish Cakes;<br>• the Bywater tale: The Bywater Dish | **Yes.** A story reward goes once, to the acting player (A-01). The other players never get it, and a player who joins later never does either. **Fix:** a story reward's recipe goes to every player, and to a new player at their first join for each step the world has done. This is the same rule as decision 5's gift for every player. **Done** (A-18b, 2026-11-28): shared live (`16-world-actions.md`, Story recipes) and given at every join from the host's Recipes |
| 2 | Nothing: Lembas Bread, Silky Porridge with Tangy Rhubarb (in the test save from its start) | **No:** a new game's own |

**Found on the way: the tailor (BUG-85, fixed 2026-11-27: the host now stocks a garment while any player lacks it, and each player's shop page leaves out what they own; its friendship range follows the household's friendship, the user's decision, A-21).**
- 85 of the 497 shop stock entries are offered only while not owned (`ShopStockHandler.CheckIfOwnedCondition`). All 85 are Nora Smallburrow's garments.
- The stock is the host's (A-04), so the check reads the host's Wardrobe. But the Wardrobe is each player's (G-14).
- So a garment the host owns is never offered to anyone, while another player's garments do not stop it.
- The same stock check gates items by the shopkeeper's friendship with the host (`CheckRelationshipRange`), not with the buyer. The user decided (2026-11-27) that friendship is the household's and the shops with it, so this is as it should be (A-21).

## 7. Size, and a smaller first step

| Task | What | Sessions |
|---|---|---|
| A-18a | The tales' letters in every player's letterbox, a gift to each player who opens their copy (independent of homes; decision 5; **done 2026-11-27**) | 1 |
| A-18b | Several homesteads in the host's save, each game showing the one its player chose at the letterbox's People tab:<br>• the Tools and Recipes each player's own (decision 7);<br>• records; saving the host's own home in the game's blocks;<br>• a player with no home, and Make a new home (the game's starting homestead);<br>• the stores per home;<br>• hidden homes' gardens growing;<br>• serving a home; which home each player shows;<br>• hobbits hidden inside other homesteads; the map marker.<br>Editing only in a home the host shows | 3 |
| A-18f | Bring my home from a save: read a save of the player's own, its homestead's items made anew in their range | 2 |
| A-18c | Editing in any home: a home as an area, decided by the first player showing it, snapshots to the host, decorating, styling, gardening and the stores keyed by home | 2 |
| A-18d | Who may edit: the three choices in the mail tab, the host's default, refusals | 1-2 |
| A-18e | The night (each beside their own home's bed), one cook per home's kitchen, a shared meal at home in its planner's home, each home's eggs | 1-2 |

**The smaller step the task asked about** is several homes kept, switched only by the host, with everyone in the same one. It is not worth doing on its own: it would build the records and the switch (most of A-18b) but none of what makes a home a player's own, and everyone would see the host's choice. A-18b, with view-only homes where the host is not, is the smaller step instead.

**Risks:**
- The garden while hidden (a bed's context) and the night and meals (A-18e) are the parts most tied to one home.
- Bringing a home from a save rewrites the references between its items.
- A save with many homes grows by 80 KB and more a home before compression.
- The homestead's switch time with the garden was not measured.
- `HouseInterior_Room03` was not seen.
- The spike's room test (a room's polygon with a home floor under it) counted a washing sink and a plant pot 12 m in from the letterbox as outside. That no longer matters with the homestead's polygon.
- A switch while another player stands inside was not tried (two players were not used).

## 8. A-18b's second slice: homes kept and shown (2026-11-28)

Seen on one game, offline (`TEST-RUNS.md` 2026-11-28, A-18b's second slice). Offline or hosting alone only for now: a client's game shows the host's home.

- **The base home is the game's.** Whatever a game shows, its own blocks hold the host's home: the world tiles' placed items, `HouseInterior`'s buffer, the Storage, Pantry and ChickenTrough, `StylingManager`'s universal styles. So the host's save, a join snapshot and an area copy (G-12) are the host's home, written as an unmodded game writes it, and a save loaded without the mod shows the host's home.
- **A home** (`HomeRecord`, in its owner's record, save block version 6): its placed items (item ID, context, place, what it stands on, display state), its interior buffers by scene key (none: the game's new-game styling), its three stores' item IDs, its universal styles (the `StylingManager` block).
  - Its placed items are every item in the placeable or gardenable context whose stack's bottom stands inside the homestead's polygon (`HomeDecorationHomesteadBoundary`).
  - The game's boundary object is switched off except while decorating, so it is found switched off too and its points kept.
- **Showing another home** (`HomeLayer.Show`, about 0.6 s):
  1. The base's placed items are switched off (`SetActive(false)`): still their tiles' items, so the tiles still write them. A shown home's items are taken into its record, then their objects destroyed, as a tile's unload destroys them.
  2. The interiors unload (a forced unload, as the spike's).
  3. The stores take the shown home's items through the game's own reader (`Inventory.ReadSaveGame`, then `DoChanged`), the universal styles through `StylingManager`'s own reader.
  4. The interiors load: `LoadEnd` reads the shown home's buffer, and the field holds the base's again straight after.
  5. The shown home's items are made with the game's `Item.SwitchContext` in the context they kept, placeables put in place with G-18's calls (`DecorSync.Show`).
- **The game's writes keep the base** (`Patches/Homes_Patches.cs`):
  - a tile's `StreamingScene.Write` leaves out the shown home's items, and anything placed in the homestead since it was shown (a new item there is the shown home's);
  - an interior's writes give the base's buffer (an unload's write first takes the live interior into the shown home's record);
  - a store's write (`Inventory.WriteSaveGame`) and `StylingManager`'s give the base's;
  - before the records are written, the shown home's live state goes into its record (`RefreshShown`).
- **A tile that loads while another home shows** has its base items in the homestead switched off, and the shown home's in it made a frame later, once the tile counts as live.
- **A hidden home** keeps its items in the `ItemManager` in their placed context with no object, so its beds grow at every date change with the game's code (seen: a tomato hidden overnight grew as a shown one does).
  - The game's item save keeps no context, so after a save's read every record's hidden home has its items placed again with no object, the context change raised as the game raises it (`HomeLayer.RestoreHiddenHomes`; only a garden bed listens: placed, it grows).
- **A new home** (`NewHome.Make`, about 0.4 s, at the home): the initial-item scene of every tile under the homestead is loaded additively. For each object inside the homestead the game's processing runs (`ItemManager.CreateItemAndAttach`, `IInitialItem.InitializeInitialItem`) without filing it into a tile. Its place is recorded and the scene's objects are switched off and destroyed before any can start. Items not in a home's context are destroyed.
  - Seen: 117 items (World_2_2 79, World_3_2 38; World_2_1 and World_3_1 have none inside).
  - Its stores get a new game's items (the forced initial inventories and the initial-inventory database for the Storage, Pantry and ChickenTrough; Pantry 8 in the test save); no interior buffer, no universal style.
- **Not yet:** the night's bed and the eggs stay the base home's (A-18e); a purchase's furniture and a reward's household items go into the stores shown (the household's rule today); a host showing another home while a player joins is refused (`Show` only outside a shared world).

## 9. A-18b's third slice: every game shows its player's home (2026-11-28)

Seen with two and three copies on Direct (`TEST-RUNS.md` 2026-11-28, A-18b's third slice). `HomeRules.cs`, `HomeActions.cs`, `HomeHobbits.cs`, `HomeLayer.cs`, `MailboxPeopleTab.cs`.

- **Which home each game shows** is a key: "" for the host's (the game's own), a player's user ID for theirs. Every game knows every player's (`HomeRules`): told with `WorldActionKind.Home` op Shown (in the world actions' one Host-sequence), in the join snapshot (`WorldActionService` sync layout 1), forgotten for a player who left. A client with a home of its own shows it once free after a join (`HomeRules.TickJoin`).
- **Serving a home** (op Copy, asked): a client about to show a home asks the host, whose answer is a `HomeCopy`: the home as the host keeps it (a record's, taken live first if the host shows it; for "" the host's base: its live homestead tiles' placed items, interiors, stores and universal styles) with the `ItemManager` records of its items and stores, deflated (about 8 KB for a starting home with its interior). The other games ignore the copy. A client's game applies only the changes of the home it shows, so it takes the host's copy whenever it shows a home, and again when a homestead tile or interior loads while it shows another player's home (`RefreshShownFromHost`; an interior loaded with an older buffer is loaded again).
- **A client back to the host's home** destroys its switched-off copies of the host's items in the tiles the copy covers and makes them from the copy (they are the base again, filed into the tiles); stores, styles and the interiors' buffers from the copy too.
- **A home's changes:** every action that changes a home carries it (`WorldAction.Home`, format 2): decorating (take, place in the homestead, stash), the garden (plant, water, harvest, a bed's day), styling, a home's stores (moves, trash, a reward's items), the kitchen's Use and the pantry's ingredients and meals. A game that shows another home does not apply the result (`WorldActionService.OnResult`); one switching to that home holds the results newer than its copy and applies them once the switch is done (`HomeLayer.Defers`); from the moment a switch takes the old home out of the world its results are not applied (`HomeLayer.Leaving`). A switched-off item of the host's home (its day still runs on the host) carries "".
- **The edit rule** (until A-18c): a home can be changed only while the host's game shows it, and another player's home only where the host decides the place and has it loaded (the host's live objects are its truth). The actor's game checks first (`HomeRules.EditRefusal`; decorate and planting mode do not open, watering and harvesting do nothing, the kitchen's Use plays the failed sound), the deciding game again (`HomeRules.RefusalForDecider`: the host refuses a change to a home it does not show, any change while it is switching, styling of another player's home without its interior loaded; an owner client refuses any but a change to the host's home while the host shows it), and a refusal shows the game's toast with the reason. A reward's items and the story's takings are told, not refused.
- **The homestead's areas** (the tiles under the polygon and the interiors, `HomeLayer.IsHomesteadArea`): a client that shows another player's home decides none of them, since its copy of the host's home there is not kept up to date. Before it leaves the host's home it sends a last snapshot of each it owns (`AreaStateService.GiveUpHomestead`) and tells the room; the host then takes them back (`AreaClaimService`: never granted or handed on to such a client) and refuses its snapshots of them. Since the host streams around every player (G-06), the host decides them almost always anyway.
- **Hidden hobbits** (`HomeHobbits`): inside the homestead a remote hobbit in another home is hidden (renderers, colliders, name tag, chat bubble), every frame, so it vanishes as it steps in. The letterbox stands just outside the homestead: players choosing a home there see each other. The map marker says whose home a player is in ("(at your home)", "(at Balbo Smallburrow's home)").
- **The People tab** shows on the letterbox in a room, or offline in a world with other players' records: the host's home, this player's own (or **Make a new home** for a client with none), every other player in the room (their home, or that they have none yet), the away players' homes; each with who is in it, the shown one marked ">". Make a new home (`NewHome.MakeOwn`): the client makes the starting homestead in its own ID range (every homestead tile loaded), gives it to the host (op Made, asked; the host keeps it in the record, `HomeLayer.KeepNewHome`, and tells everyone), and shows it.
- **The stores' other ways in:** a purchase's furniture and a reward's household items go into the buyer's or claimer's own home's Storage (the host's for a player with none), wherever their game is: moved out of the store shown into that home's (`HomeLayer.MoveIntoOwnHome`), the host putting them into a hidden home's list (`HomeLayer.AddToHiddenStore`; `ShopBuy.Home`, `StorageMove` Add with its home). The same when the host plays alone showing another home.
- **The second review** (2026-11-28, `TEST-RUNS.md`): a switch waits only for the interiors the game's streaming still wants (`HomeLayer.Wanted`: an interior left behind is not loaded again, so a switch far from the house took 30 s); a client's refresh from the host's copy only makes what is missing when the copy is the same as the last one (`s_HostCopyBytes`; compared with the host's last copy, not with this game's own captures of its interiors, so a walk back to a new home does not load its interior again), and waits while this player holds an item; the host does not switch while another player holds an item in decorate mode (it came from the home shown), and a save writes such an item into the shown home's record store as BUG-62 does for the base; a reward's items for a home the host does not show are not refused for the live store's room, and a refused one taken out of a hidden store goes to the backpack; a client's world reload in the room (a resync, a reconnect) keeps the table of who shows which home (only its own entry goes, and it says what it shows once free); a client back at the host's home claims none of the homestead tiles the host's copy did not cover until they unload (`HomeLayer.IsStaleTile`: its copy there may be behind); a hidden hobbit keeps its streaming collider on the host (G-06); a bed of a player's home a client shows while the host shows another grows on the client (the host announces no day for a home with no objects); a home's request waits at most 20 s and a switch or refresh started in one world stops in the next; the homestead's outline is searched for at most every 5 s.
- **Not yet** (the next tasks): changing a home the host does not show (A-18c, done 2026-11-29, section 11), who may change a home (A-18d, done 2026-11-29, section 12), beds, the kitchen per home, shared meals at home and eggs (A-18e: the night's bed and the kitchen are the host's home's), bringing a home from a save (A-18f, done). BUG-87 (the map after a refused decorate mode, fixed 2026-11-30).

## 10. A-18f: Bring my home from a save (2026-11-29)

Seen with two copies on Direct (`TEST-RUNS.md` 2026-11-29). `BroughtHome.cs`, `MailboxPeopleTab.cs`.

- **Choosing:** the People tab of a client with no home offers **Bring my home from a save** after Make a new home. It lists this disk's saves (the game's Load Game list), newest first, four at a time, as "From <hobbit name>, <date written>" ("(autosave)" for the game's autosaves), with Back to the homes and More saves (n of m). Choosing one brings its home and shows it, as Make a new home does; a toast says so once the player is back in the world. One home per player: a player with a home is offered neither.
- **Reading:** the save is read from disk without loading it (`SaveFileReader.ReadSystemBlocks`: the `StreamingManager`, `ItemManager`, `InventoryManager`, `StylingManager` and `UnlockManager` blocks in one read), so it never becomes the save Continue loads and is never changed.
- **The save's own homestead:** the game keeps one outline per garden part (`HomeDecorationHomesteadBoundaryController.m_Boundaries`) and uses the last whose part is unlocked (`GARDEN_AREA_` and the part's unlock ID among the unlock strings). The same choice is made from the save's `UnlockManager` block. Only what stands inside that outline is taken: the save's world items on land it had not opened (seen: 7 in the test save) are the world's, not the player's.
- **What comes:**
  - every dynamic item of the tiles under the save's homestead in a placeable or gardenable context whose stack's bottom stands inside it. It is read from the tile buffer's layout (`StreamingScene.Write`: size, save ID, item ID, then context, place and turn, then each behaviour by its ID, the hash of its type's full name). Of the behaviours: `Kinetic`'s parent (a save ID within the same tile), `PlaceableDisplayState`'s state and `Placeable`'s room (`homeDecorAreaAttributes`), read with protobuf as the game writes them;
  - the interiors' buffers as they are (a buffer's dynamic items, none in the game's saves, would name the save's IDs and are left out); their styled surfaces are the same in every copy of the game;
  - the Storage, Pantry and ChickenTrough; the universal styles (the `StylingManager` block without its version, if this game reads that version);
  - each item's record from the `ItemManager` block.
- **New IDs:** every item is made anew in this game's range: its record read as the game's own read does (`ManagerOwnedItem.Read`) with the new ID written over the record's first 8 bytes. Of the game's item data (every `AspectInstance.WriteSaveGame`), only a planted plant names another item: its bed (`GardenableAspect.Instance.m_GrowthMediumItemID`), set to the bed's new ID; a plant whose bed is not placed here is left behind. The game's post-read runs once every item is in, so a plant goes back into its bed. What an item stands on is in the home's list (`HomeItem.ParentId`), with the new IDs.
- **The garden's days:** a bed's and a plant's days are the save's calendar. They are moved by the days between the save's latest garden day and this world's today, so a plant carries on from the stage and progress it had (seen: rhubarb, lettuce and maize in five beds grew on overnight).
- **Locked parts:** an item inside the save's homestead but outside this world's (a garden part this world has not unlocked), or whose room (`Placeable`'s saved room name) is locked here, goes into the home's Storage, with what stands on it; a plant there is left behind.
- **The result** is a home like a new one (`NewHome`): placed items with no object in their context, kept by the host through op Made (`HomeHandler`, one home per player), the client keeping a copy. About 0.2 s for the test save (124 placed, 399 items with the stores).
- **Found on the way and fixed:**
  - `AreaState.ApplyItemRecords` ran each made item's post-read as it went, so a plant whose record came before its bed's found no bed (on the host keeping a home, and on every game given a copy of one). It now runs every post-read after all the records are in.
  - A plant shown from a home's list had no parent: the game's planting and a tile's read stand it in its bed's object (`Kinetic.SetParent`), so a bed moved in decorate mode left its plant behind. `HomeLayer.ShowItems` now sets it.
  - The People tab's rows are copies of the game's button, and each copy carried the template's tooltip image, whose tip the game sets at run time and does not copy: the first update after a rebuild threw a `NullReferenceException` in `ToolTipImage.Update` (twice at every switch from the tab since A-18b). The copies' images are now removed; the row's tooltip makes its own.
  - The "Making your home..." toast showed once the letterbox closed, after the work; the toasts now say it is done.
- **Not seen:** an item in a room locked here or in a garden part the save has and this world has not (the test save's homestead and rooms were those of the host's world); the host bringing a record's home offline (`BringFor`, a test aid); a save of another game build (a record whose item type this game lacks is left out and counted).

## 11. A-18c: Editing in any home (2026-11-29)

Seen with two and three copies on Direct (`TEST-RUNS.md` 2026-11-29, A-18c). `HomeDeciders.cs`, `HomeRules.cs`, `HomeActions.cs`, `HomeLayer.cs`, `WorldActionService.cs`.

- **Who decides a home** (`HomeDeciders`): the host decides the home its game shows (A-18b). Every other home that some client shows, the host's own ("") included since the user's review (below), is **decided by the first client showing it** (G-11's rule for an area the host has not loaded), handed on to the next client showing it when that one leaves it or the room, and **taken over by the host** when the host comes to show it. A home no game shows has no decider; the host's record is its truth.
  - The host keeps the table (who started showing which home, in order) and tells every game each change (`WorldActionKind.Home` op **Decider**, in the world actions' one Host-sequence); the join snapshot carries it (`HomeRules` snapshot layout 2). The table is kept with the host alone in the room too, so a joiner never reads a player who left.
- **Acting in a home** (`WorldActionService.IsAuthorityFor(areaKey, home)`): the decider's game acts with the game's own code and announces it, whatever the area (as an area's owner does): decorating's take, place and stash, gardening's plant, water, harvest and a bed's day, styling, and the stores' moves and trash. Any other game showing that home asks; the host passes the request on to the decider (`HomeDeciders.RoutedHome`, `TryRouteNow`), which decides it against its live objects (`DecideAsOwner`; a decider no longer showing the home sends it back). A copy of a home asked while a client decides it is passed on the same way: the decider's live home answers. The host applies none of these results (it does not show the home).
- **Snapshots to the host** (op **Snapshot**, asked by the decider, kept by the host in the owner's record, `HomeLayer.KeepSnapshot`): the home as the decider's game shows it, as a copy is made (placed items, interiors, stores, universal styles, the item records; another player's item in hand written back into its store as BUG-62 does). The host applies the records, places the placed ones again with no object (a bed keeps growing), takes stored ones and those that left the home out of any place, and keeps the home.
  - **When:** 2 s after a change applied on the decider's game (any home action's result; a store change no world action told, a purchase or a reward, is seen every 5 s), not while its player holds an item (it would be written mid-move); when the host asks (op **SnapshotAsk**: before every save the host writes, at the same time as the area owners' snapshots, at most 5 s); and a last one when the decider leaves the home (before its switch, which tells the room at once that it leaves) or loses it (the host takes it over).
  - **A decider who leaves the room** (or drops) leaves the host its last snapshot: at most the last 2 s, and never an item mid-move (seen: B left holding its table; the host kept it where it was last placed).
  - About 8.5 KB packed for a home of 121 placed items with its interior; each snapshot is the whole home.
- **The host taking a home over** (`HomeDeciders.TakeOver`, in `HomeLayer.Show`): before its switch to a home a client decides, the host names itself the decider (told to everyone; the client sends its last snapshot), waits for that snapshot (at most 5 s), then shows the home from its record. When the host leaves the home again, the first client still showing it decides it.
- **A decider's own loads:** a homestead tile or interior that loads on the decider's game shows its own home's items (it does not take the host's copy, which may be behind); a tile that unloads keeps its shown items' places in the shown home's record (before, a move made before a walk away was lost when the tile loaded again, on the host showing another home too).
- **Garden days:** the decider grows its home's beds with the game's code at its date change and announces each bed's day; the other games showing that home take it. The host's hidden copy grows on its own too, and the decider's next snapshot replaces it.
- **The edit rule now** (`HomeRules.EditRefusal`, `RefusalForDecider`): a home the host does not show is changed through its decider; a player's home the host shows but has not loaded where the change is, only while the host is close by (A-18b); while the host shows its own home, its tiles keep G-11's rule (a client owning a tile decides there). **The kitchen** stays the host's shown home's until A-18e (`HomeRules.BlocksKitchen`): its Use is refused in another home, so a meal's pantry ingredients are never taken there.
- **The host's own home, decided by a client** (the user's review, 2026-11-29: "the host's home shouldn't have any special behavior"; seen 2026-11-29, `TEST-RUNS.md` A-18d): while the host shows another home, the first client showing the host's home decides it and sends snapshots like any decider. The host's own home is the game's own blocks, switched off on the host meanwhile, so the host keeps a snapshot there (`HomeLayer.KeepBaseSnapshot`): the stores and universal styles it holds for the base, the interiors the decider had loaded (an interior's buffer field holds the base's), and the placed items of the tiles both games have loaded made again from it, a frame later, and switched off (only those whose place, parent or display changed: the others keep their objects); in the decider's other tiles the items are placed with no object, those tiles' buffers coming from their area owner (G-12, a client showing the host's home may own them; an interior's copy stored by the host also becomes the base's). A client's copy of the host's home holds only what it has loaded (a tile its copy may be behind in, an interior it has not loaded, may be older than the host's). The host taking its home back waits for the decider's last snapshot as for any other home. A host's switched-off bed of its own home grows on the host only while nobody decides that home; its decider grows it otherwise.
- **A clean leave** sends a last snapshot of a changed home before the quit (BUG-95, 2026-12-01, `08-session-flow.md`, Quitting). **Not done:** a snapshot of only what changed; a drop sends nothing. (Eggs per home: A-18e, done, section 13; a snapshot carries the home's eggs and egg spawners.)

## 12. A-18d: Who may change a home (2026-11-29)

Seen with two and three copies on Direct (`TEST-RUNS.md` 2026-11-29, A-18d). `HomeAccess.cs`, `HomeRules.cs`, `HomeActions.cs` (op Access), `MailboxPeopleTab.cs`, `NetworkPlayerData.cs`, `Configs.cs`.

- **The choice** (`HomeAccess`): "Only you", "Everyone" or "Chosen players" with the players ticked. **Kept** with the home: a player's in their record (`NetworkPlayerData.HomeAccess`, save block version 7), the host's own home's in the mod's block after the records (the host's home is the save's, not its player's). A change is asked of the host by the owner's game (`WorldActionKind.Home` op **Access**; only the owner, a player's home only once it exists), kept, and told to every game; the join snapshot carries them in the host's world save. A client keeps a told setting for a home whose owner has no record on its game.
- **The host's default** (`Multiplayer` / `Everyone May Change New Homes`, off, bound after `Everyone Goes To Bed`): applied by the host when a home is made, so it does not travel: the host's own home in a world new to this mod (no multiplayer block), every player's new or brought home (`HomeAccess.ForNewHome`, told), and a home from before A-18d the first time the host reads it.
- **The People tab:** the host's row and a client's own home's row are followed by "Who may change your home: …". It opens a page: Back to the homes, the choice (each press the next one: Only you, Everyone, Chosen players), and with Chosen players the players this world knows (its records and the room's) three at a time, each "Name: may change it" or "Name: may not", a press changing it, with More players (n of m). A client with no home has no such row: they live in the host's home and the host's choice counts for them.
- **Checks:** editing is decorating, styling (part of decorate mode), planting, watering, harvesting, the home's stores (moves and the screen's trash) and a meal's pantry ingredients and seasonings; not the kitchen's Use, nor the told changes (a reward's items, the story's takings). The game that acts checks first (`HomeRules.EditRefusal`, `BlocksAccess`): decorate and planting mode do not open inside the homestead or the house, a store move or a pantry ingredient is refused with the failed sound, and the toast says whose home it is ("Only MrPlayer Tunnelly may change this home. They can let others at the letterbox, on its People page.", or "… has not chosen you …"). The game that decides a request checks it again (`HomeRules.RefusalForDecider`, refusal code `access`): a setting changed while a player is in decorate mode refuses their next placement there, which goes back as any refused placement. The host is checked as everyone else in another player's home. Nothing is checked for the owner, or outside a shared world.
- **Not seen:** a styling commit or harvest refused (the same checks as decorate mode and watering); a Steam room.

## 13. A-18e: beds, kitchens, shared meals and eggs per home (2026-11-29)

Seen with two copies on Direct (`TEST-RUNS.md` 2026-11-29, A-18e, and A-18e's eggs). `HomeBeds.cs`, `SharedMealHome.cs`, `ClockService.Night.cs`, `CookingActions.cs`, `SharedMealActions.cs`, `HomeRules.BlocksKitchen`; the eggs `HomeEggs.cs`, `ForageRefresh.cs`, `Patches/ItemSpawner_Patches.cs`, `Patches/ForageableItem_Patches.cs`, `HomeLayer.cs`.

- **The night** (G-23's host's bed): a client whose game shows another home than the host's sleeps beside a bed of the home it shows, not beside the host's bed in a home it does not see (`HomeBeds`). At its own home that is its own bed. **Decided by Claude, review:** the home the player is in, not always their own home (the backlog said "their own home's bed"): a visitor stays the night where they are, as the host does with its bed, and no home switch happens in the night.
  - The bed: the one inside the homestead nearest the player's hobbit (the game itself picks one of a home's beds at random), the beds of other homes being switched off on that game. The clients showing the same home share out its bedside spots, by actor (`ClockService.SpotsBeside`, G-23's own spot rule).
  - Found as the night starts, and the player warped there at once. A bed not loaded then (the player far from the house): beside the host's bed for the night, in the same house, and looked for again as the night wakes the player (`DayTransitionController.TeleportPlayer`, the day summary's opening), the house loaded around them by then. With no bed of the home found: beside the host's bed, as before.
  - Under A-13's rule (everyone to bed) and passing out, every game already used its own bed: nothing changed.
- **The kitchen:** every home has its own kitchen (the same `CookingController`, at the same place). The kitchen's key starts with the home the cook's game shows, so a cook in one home does not hold another's; the host keeps the table of who cooks where (global `Start` / `End`, applied by every game), and a meal's pantry half goes to the home's decider (A-18c), which takes from its live pantry (`IsAuthorityFor("", home)`). The Use is refused only while a home has no decider for a moment; who may change a home (A-18d) is checked on the pantry's ingredients, not on the Use (`HomeRules.BlocksKitchen` checked it before, against section 12's rule).
- **A shared meal at home** (`SharedMealHome`): a meal whose venue's table stands inside the homestead (the game's one home venue, `SharedMealLocation_PlayerHome`) takes place in the home its planner's game showed at the letter desk. **Decided by Claude, review:** the home it was planned in (the desk used is that home's), not always the planner's own; the two are the same when a player plans at home.
  - Only a game showing that home rings its bell (another is refused with a toast: "This meal is at Balbo Smallburrow's home. Choose that home at the letterbox, on its People page, to go to it."), and the host refuses a start asked by a player whose game shows another home.
  - The runner's table is shown, and players at the table seated, only on games showing the meal's home; a game that comes to show it during the meal shows the table then. On the other games the guests are hidden (the game's visibility request) while they are inside the homestead.
  - Told with the invitation (`MealAction` format 2), in the host's save (the mod's block, version 8: the queued meal's UUID and home) and so in the join snapshot. A meal from an older save has no home: as before, anywhere.
- **The eggs** (`HomeEggs`, done 2026-11-29). The game's egg spawners are four static items of `World_3_2` at the coop (one per chicken unlock, `Unlock_Chicken_1` to `_4`, `SpawnCountOverrideOnePerUnlockedChicken`): each refreshes every day, taking one feed of the live chicken trough for one egg (a feed is taken even when the last egg is still there, the game's rule), with a laying streak for better eggs. Before, every home saw the same eggs, laid from the trough of the home the deciding game showed.
  - **A home's eggs are its items:** an egg in the world (the forageable context, its item type what an egg spawner grows) is one of the home's placed items for `HomeLayer` (`IsHomeItem`, `IsKept`): hidden and shown with the home, in its record's list, its snapshots and copies; the base's switched off while another home shows and still written by their tile; the shown home's left out of the tile's writes. A home's list holds no other forageable.
  - **The spawners' state is each home's:** `EggSpawnerState` (the location's last refresh and days to the next, its state; the spawner's eggs by ID, its counts; the streak), in `HomeRecord.Eggs` (the record's own layout 2; null for a home that never had it kept: its spawners start as the game's with no saved data, a refresh due at once). A switch takes the old home's state out of the live spawners (the base's kept by `HomeEggs` while another home shows; a record's into the record) and puts the new home's in, once its eggs are made; it first waits (at most 3 s) for a refresh under way to finish. A tile that loads while another home shows has its spawners' just-read state kept as the base's, then the shown home's put in; one that unloads keeps the shown home's state in its record. While another home shows, a spawner's three behaviours write the base's state (prefixes on their `GetPersistentData`), so a save, an unload or an area copy (G-12) holds the host's home's eggs, as an unmodded game would write them.
  - **Laying:** the shown home's decider refreshes (`IsAuthorityFor(area, home)`: the host for the home it shows, else the first client showing it, A-18c; while the host shows its own home, the coop's tile's area rule, G-11). Its refresh is the game's own, from the trough its game shows (that home's), and is announced as a `ForageRefresh` with the home, carrying the streak and the feed eaten (format 2); only the games showing that home take it, each taking the feed out of its own copy of the trough. The others skip their own refresh at a date or season change, and as the coop's tile loads under another home (`HomeEggs.SkipLoadRefresh`).
  - **A home nobody shows lays nothing**, as a place no player is near (the game refreshes a spawner only while its tile is loaded). When its decider comes to show it (a switch, a tile's load under it, or being named its decider), the game's own `TryRefresh` catches up, once (`HomeEggs.CatchUp`): one egg per fed chicken, however many days it was hidden, as the game does for a coop left unloaded. **Decided by Claude, review:** this, not the recommendation's laying of every hidden home at every date change: it is the game's own rule for a place nobody is at, needs no run of the spawners' code per home, and gives at most what one day's laying gives.
  - **A pick of an egg** is a home action (`ForagePick` with the home), decided by the home's decider; the actor's game checks who may change the home first (`HomeRules.Blocks`, A-18d), as for a harvest. **Decided by Claude, review:** picking a home's eggs counts as changing it, so with the host's default a joiner with no home cannot pick the host's eggs (before A-18e anyone could). An egg a decider's snapshot no longer has was picked there: destroyed on the host too (`HomeLayer.LeftHome`).
  - **Known, left:** the feed a client's game eats while deciding the host's own home (the host showing another) stays in the host's item manager, in no inventory, until the world is loaded again (harmless: the game keeps items nothing refers to, 4.11).
- **Not seen:** the late bed (a player far from the house when the night starts: the homestead tiles stay loaded from everywhere the test could warp to); several clients sharing one home's bed; a meal whose runner is not its home's decider; a player in another home at the start of a meal coming to its home mid-meal; for the eggs, a client deciding the host's own home through a night (its snapshot carrying the base's eggs, `KeepBaseStates`), the coop's tile unloading and loading under another home, and a home from before A-18e shown with eggs lying in the base's coop.

## Decisions

**Answered by the user, 2026-11-27:**

1. **A player's first home:** a player joining the host's world has no home of their own until they choose at the letterbox. There they make a new home or bring one from one of their saves. Claude's reading, review: a new home is the game's starting homestead, as a new game starts.
2. **The stores:** everything per home. The Storage, the pantry and the chicken trough are each home's.
3. **The rooms:** a room, or a part of the garden, unlocked by anyone opens in every home.
4. **The outside:** the outside walls, the inside, the garden and the rest are each home's: the whole homestead.
5. **The tales' letters:** "A", after the explanation below: first, on their own (A-18a). Taken as the same answer, review: a letter's gift goes to every player who opens their copy (i).
6. **Who may edit:** "Only me", "Everyone" and chosen players.
7. **The tools and the recipes:** "A", after the explanation below: each player's own, like the backpack. The user then asked whether a far-along world would stop a new player getting them: section 6.
   - Tools: not blocked once a new player's game makes the tools of the world's unlocks.
   - 5 story recipes: blocked unless a story reward's recipe goes to every player.
   - The tailor: was blocked (BUG-85); fixed 2026-11-27.
   - Friendship recipes: the user then made friendship the household's (2026-11-27), so they come through A-21 (done 2026-11-27): each level's reward to every player, and the levels already reached to a new player.

**The explanations the user asked for (decision 5) or that decision 2 raised (decision 7):**

5. **The tales' letters.**
   - **What they are:** some story steps send the player a letter (a quest step's `QuestBehaviourSendMail`). Seen: `Mail_HHI_Intro_Hobs_1`, which opens a tale after a day's wait. The story sends each once for the household (its "sent" count is a step counter, the household's, A-01).
   - **Before A-18a:** it reached only the player whose action moved the story (A-01's acting player, BUG-78). If B finished the step, A never got the letter, though A's quest log showed the tale. **Since A-18a (done 2026-11-27)** every player gets a copy, an away player in their record (`16-world-actions.md`, Tale letters). Of the 76 letter steps three have a gift, each one personal item.
   - **Already decided** (2026-11-26): every letterbox shows the tales' letters.
   - **Left to decide:**
     - (a) do it first, on its own (recommended: one session, it needs nothing of the homes, and players notice it today), or (b) do it with the homes.
     - With it, for a tale letter that has a gift (which ones do was not checked): (i) every player who opens their copy gets the gift (recommended: with every store per home, each player's lands in their own backpack or home), or (ii) only the first player to claim it.
7. **The tools and the recipes** (raised by decision 2). Two of the game's household inventories are used away from the home: the Tools (the watering can, the fishing rod and the rest a hobbit holds) and the Recipes (the recipes known). Per home, a player's tools and recipes would change as they switch homes, and a player with no home would use the host's.
   - (a) each player's own, like the backpack (recommended). Upgrades stay the household's unlocks, repeated on every game, each upgrading its own player's tools.
   - (b) per home, as everything else.
   - (c) the household's, as today.

Also recommended, not asked: each player sleeps in their own home's bed.

## Notes: the read-through's references

- Where a placed item is filed: `Kinetic.GetStreamingScene`, `Kinetic.Start`, `SweepDirty` → `StreamingManager.GetStreamingScene(position)` → `StreamingWorld.GetScene` (grid only).
- The switch's reload: `StreamingScene.LoadEnd` (a null buffer: initial items and `ReadEmpty`), `UnloadStart` (the buffer written), `StreamingSceneLoaderRuntime.Update(forceUnload)`.
- A new home: `StreamingScene.ProcessInitialItems`, `LoadInitialItemsByPathTask`, `IInitialItem`, `InitialInventory`.
- Reading a home from a save: `StreamingScene.Write` (a dynamic item: size, save ID, item ID, context, position, rotation, its data), `StreamedItem.Write` (each behaviour: ID, size, sentinels), `StreamWriter.GetReference` (a parent by save ID, same tile only), `Kinetic` / `PlaceableDisplayState` / `Placeable` `PersistentData`, `Item.WriteSaveGame` (ID, then each aspect sized), `GardenableAspect.Instance` (`m_GrowthMediumItemID`, `PostReadSaveGame`), `HomeDecorationHomesteadBoundaryController.RefreshBoundaries`, `GardenAreaData.IsUnlocked`, `UnlockManager.PersistentDataUnprocesed`, `SaveFileReader`.
- The homestead and its unlocks: `HomeDecorationHomesteadBoundary` (`DecorationManager.HomesteadBoundary`), `GardenAreaUnlockController`.
- The garden's growth: `GrowthMediumAspect.Instance` (`ContextChanged`, `DateChanged`).
- The rooms: `DecorationAreaContents` (`Boundary`, `ContainsWorldPoint`, `PlaceablesInArea`), `DecorationAreaManager.OnStreamingSceneLoaded`, `DecorationAreaUnlockHandler` (`DECORATION_AREA_`), `HomeProgressionWall`, `QuestUnlockHomeArea`.
- The bed: `PlayerSleepController.GetWakeUpLocation`, `BedSpawnPointProvider`, `DayTransitionTrigger`.
- The tab: `MailboxUIScreen` (`DisplayState`, `OnCycleCategoryLeft/Right`, `m_ModeSelectorUI`), `ModeSelectorUI.m_ModeButtons`, `ModeSelectorButton`.
- The kitchen and meals: `CookingManager.m_CurrentCookingController`, `SharedMealLocation.m_ChairNPCPairs`, `QuestCostsManager.m_PlayerHomeLocationConfig`.
- The eggs, tools and recipes: `SpawnCountOverrideOnePerUnlockedChicken`, `PlayerHandManager`, `ToolUpgrades` (`DoUnlocked`, `CheckAllUnlocked`), `RewardsDatabase.RewardsLevel` (`m_UnlockIDs`, `RewardItems`), `RelationshipManager.QueueLevelRewards`, `RewardsManager.QueueReward`, `ShopStockHandler` (`CheckIfOwnedCondition`, `CheckRelationshipRange`).
