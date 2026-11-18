# Authority and areas

**Status:** decided 2026-11-19. Implemented: the join rule (G-02, in the handoff table below) and each player owning their hobbit's position (G-05). Nothing else yet. This page is the rule every world-sync task in `BACKLOG.md` follows. The facts about the game come from the decompiled source (`Decompiled/Assembly-CSharp/TotS/`) and from the two-instance run of 2026-11-19 (`TEST-RUNS.md`); where something is a guess it says so.

## The decision

1. **The host is the authority.** It holds the canonical world and is the only one that writes the save.
2. **When the host does not have an area loaded, the first player who loaded it is that area's authority** ("owner"). The owner runs the area with its own game and sends the area's state to the host, which keeps it and relays it.
3. **An "area" is one streamed scene** (a `StreamingScene`, named by its scene path). Global systems are never owned by anyone but the host.

## What an area is in this game (verified against game code)

### One streamed world

There is one continuous world. Interiors are not separate levels: walking into the General Store, the Green Dragon or the player's home has no loading screen (harness runs, 2026-11-18). The `TotS.Areas` `Area`s are logical regions used for location names, barks and quest checks ("being in the GeneralStore is being in the MarketPlace", in `Area.cs`); they decide nothing about loading.

Loading is done by `TotS.Streaming`:

| Piece | Role |
|---|---|
| `StreamingWorld` (scene `StreamingWorld`) | Holds every `StreamingWorldScene`: `Grid` scenes on a tile grid (`World_<x>_<y>`) and `Overlay` scenes (for example `HouseInterior`). |
| `StreamingZone` + `StreamingTrigger` | Trigger colliders, `Entry` or `Exit`. A trigger counts colliders whose `GameCollider.StreamingAgent` is set; a zone with an entry count raises the `LoadCount` of its scenes (and of `StreamingWorldSceneLoadIfUnlocked` scenes whose unlock key is set). |
| Streaming agents | The player's `PlayerCollider` and the camera's `CameraCollider`. Nothing else. |
| `StreamingManager` | Loads and unloads one scene at a time, by priority, from the `LoadCount`s (`ScriptUpdate`, `UpdateLoadQueues`). Rebuilds the NavMesh for scenes marked `BakeToNavMesh`. |

Scenes loaded on both instances in the 2026-11-19 run, with the two hobbits about 50 m apart near the pond and the Ivy Bush: `StreamingWorld`, `GameManager`, `World_HighDetail`, `Clouds`, `Background`, `Audio`, `World_Additive_Foraging`, `Tales`, `World_Additive_MapLocations`, the grid tiles `World_2_1` to `World_3_3`, and `HouseInterior`. The grid tiles and `HouseInterior` are what streams; whether the additive scenes ever unload has not been checked.

### What an area holds

Each streamed scene is a `StreamingScene` in `StreamingManager.m_Scenes`, keyed by its lower-cased scene path.

- **While loaded**, its state is live objects: `DynamicStreamedItem`s (objects that are items: placed decorations and furniture, plants in beds, items dropped in the world; each wraps an `Item` from `ItemManager`) and `StaticStreamedItem`s (objects authored into the scene, whose `StreamedBehaviour`s persist data, for example the forage spawners `ItemSpawnerLocation`).
- **When it unloads** (`StreamingScene.UnloadStart`) it serialises itself into `m_Buffer`. **When it loads** (`LoadEnd`) it reads that buffer back; on the very first load (no buffer) it instantiates the scene's initial items, which creates new `Item`s.
- **A buffer stores items by `ItemID`** (plus context, position, rotation and the item's streamed data, in `StreamingScene.Write`). The item's type and aspects live in `ItemManager`. A copy of an area's state is therefore its buffer **plus the `ItemManager` records of the items it references**.
- **The save's `StreamingManager` block is these buffers**, one per scene path, re-serialised from the live objects for scenes that are loaded.

### Unloaded areas do not simulate

Nothing runs in an unloaded scene. Things that change with time catch up from the date when the scene loads:

- plants: `GardenableAspect.UpdatePlantGrowth` grows one day for each day since `m_DayLastUpdated`;
- soil water: `GrowthMediumAspect` (`m_DayLastUpdated`, rain and snow add water);
- forage spawners: `ItemSpawnerLocation` refreshes after a number of days drawn with `UnityEngine.Random` from the spawner's database entry (`RefreshRateDaysMin` to `Max`).

Because of the random draws, two games loading the same scene from the same buffer can disagree. That is why every area needs exactly one authority at a time.

### Global state (always the host)

Not tied to any scene, so never owned by a client:

- the clock and calendar (`DateTimeManager`); weather is a function of the date (`WeatherController.GetWeatherConditionForDate`, a pattern table) unless overridden (festivals, the debug panel);
- the item table (`ItemManager`: every item instance, IDs from a plain counter `m_NextItemId`);
- the household inventories in `InventoryManager` (`Storage`, `Pantry`, `Tools`, `Recipes`, `Mailbox`, `Quest`, `ChickenTrough`);
- quests and every Articy global (`QuestManager`), unlocks (`UnlockManager`), relationships, mail, shops, clubs, shared meals, home styling (`StylingManager`);
- NPCs: `NPCManager` spawns and schedules every villager itself; they are not scene objects.

Per-player state (each player's backpack, wardrobe, seed bag, currency, hobbit) belongs to that player and is kept by the host for saving (`09-world-sync-and-save-data.md`, `ALTERNATIVES.md` §6).

### Two things that matter for the design

- **Item IDs collide.** `ItemManager.NextItemId` is a counter. After a join both games continue from the same number, so the first item each creates (a forage refresh, a caught fish, a cooked meal, a scene's initial items) gets the same ID. Every game must allocate from its own range before any item-creating action is synced (backlog G-09).
- **A remote hobbit may stream areas on the host.** It is a copy of the player prefab, whose `PlayerCollider` has a `StreamingAgent`. Once remote hobbits move, the host may start loading scenes around them. Seen on 2026-11-19 (G-05): B warped to Day Dreamer's Orchard, 165 m from A, and within 8 s A had loaded six more grid tiles around B's hobbit (`World_0_2` to `World_1_4`), still loaded 10 s later. Backlog G-06 measures the cost and decides (see "Option not taken" below); until then the host streams for every remote hobbit.

## Rules

### Who decides what

| State | Authority |
|---|---|
| Global systems (list above), item IDs, the save | Host |
| An area the host has loaded | Host |
| An area the host has not loaded | Its owner: the first player who loaded it, as recorded by the host |
| A player's hobbit (position, animation, held tool) | That player (owner-authoritative, unreliable packets) |
| A player's personal inventories and currency | That player acts on them; the host keeps the canonical copy for saving and checks transfers between players |

An action that touches an area and global state together (taking furniture out of the shared storage and placing it; harvesting into a backpack) runs on the area's authority. If that is not the host, the owner first asks the host for the global half (reserve or move the item), and applies the area half only once the host agrees.

### How a player acts on an area it does not own

Request, apply, broadcast: the acting player sends a request; the authority checks it against its live objects, applies it with the game's own code, and broadcasts the result; everyone with the area loaded applies the result. The acting player does not change the world first (no prediction) unless a task finds the delay unbearable. Requests to a client-owned area go through the host, which forwards them.

### Keeping the host's copy current

The host keeps a buffer (plus referenced item records) for every area it does not have loaded. An owner sends a fresh snapshot of its area (`StreamingScene.Write` and the `ItemManager` entries):

- when it stops owning it (unload or handoff);
- when the host asks (another player is about to load the area; the host is about to save or send a join snapshot);
- after a change, at most every few seconds while the area keeps changing, so a crash loses little.

The host stores it as that scene's `m_Buffer` (and merges the item records) and versions it. A player about to load an area (its `LoadCount` goes above zero) must have the latest version before `LoadEnd` reads the buffer; it asks the host and holds the load until the answer arrives.

### Handoffs

| Situation | What happens |
|---|---|
| A player loads an area nobody owns and the host has not loaded | It sends `ClaimArea`. The host grants the first claim it receives and records the owner. Until the grant arrives the area is read-only for that player. |
| **Two players enter at once** | Both claim; the host's order decides, the second claimant gets "owned by X" and becomes a replica. |
| **The host arrives in an area another player owns** | The host asks the owner for a final snapshot and holds its own `LoadEnd` until it arrives. The owner freezes the area (rejects requests, and its own player's changes go through the request path) from sending the snapshot until it hears the new owner. The host loads from the snapshot, announces itself as authority, and the old owner becomes a replica. |
| **The owner leaves the area** | It unloads the scene, sends the snapshot with `ReleaseArea`. If other players still have the area loaded, the host hands it to the one who loaded it earliest; otherwise the area is unowned and the host keeps the buffer. |
| **The owner leaves the room or drops** | No final snapshot: the host keeps the last one it received (hence the periodic snapshots) and hands the area on as above. Changes since the last snapshot are lost. |
| **The host leaves the area** | It unloads the scene; its own `UnloadStart` writes the buffer, which it keeps. Players still in the area: the earliest becomes owner, and loads nothing (it already has the scene; it just starts deciding). |
| **A player joins mid-session** | Before the host saves the join snapshot it asks every owner for a fresh snapshot (with a time limit) and installs them, so the snapshot is the whole current world. The joiner also receives the owner table. It claims areas as it loads them like anyone else. Nothing that happens after the snapshot is lost: the joiner parks every packet from its join and, once the world has loaded, replays them in arrival order, skipping those the snapshot contains (done in G-02; `06-network-services.md`, Join handshake). A world event therefore has to be a sequenced packet (`Host` or `Sender`) and its service has to write its state in `GetSyncPacketData`. |
| **The host leaves the room** | The session ends (host migration is `BACKLOG.md` 4.3). |

### Time

The host's `DateTimeManager` is the clock. Clients follow it and never advance the date themselves; the day changes only through the night the host runs (backlog G-19). Each game stops its own clock in some states (`OnTimeStateChanged` from the game-state machine, and quest overrides through `OverrideEnableTiming`); in a session only the host's states and story-wide stops (`QuestStopGameTimeWhileQuestPlaying`) count. Seen in the 2026-11-19 run: the client's clock started 21 game minutes behind the host's (the save's time plus the transfer and load) and both then ran on their own.

## Option not taken: the host streams for everyone

If remote hobbits keep their `StreamingAgent`, the host loads the scenes around every player, so the host would have every occupied area loaded and the owner rules above would almost never apply. That removes claims, snapshots and handoffs, at the cost of the host loading and running several players' surroundings (memory, NPCs, NavMesh rebuilds) on a game built for one. In the 2026-11-19 run the two instances used 5.1 GB and 4.3 GB; the machine had 1.3 GB free. The decision above follows what was asked; G-06 measures what a moving remote hobbit does to the host, and if the cost turns out small this option is worth revisiting before G-11 and G-12 are built.
