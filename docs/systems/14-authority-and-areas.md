# Authority and areas

**Status:** decided 2026-11-19; streaming decided and measured in G-06 the same day. Implemented: the join rule (G-02, in the handoff table below), each player owning their hobbit's position (G-05), the host loading the areas around every player's hobbit (G-06, seen in game), item IDs per player (G-09, seen in game), one clock, calendar and weather, the host's, with no menu pausing a session (G-10, seen in game; `15-clock-and-weather.md`), who decides each area: claims, owners, replicas and the handoffs of authority (G-11, seen in game; "Area claims" below), and areas' state moving between games: a player loads an area only from the host's latest copy, and owners keep the host's copy current (G-12, seen in game; "Area state transfer" below), and world actions: a player acts on an area through its authority, which applies the change and sends it to everyone with the area loaded, with the owner freezing an area the host takes over (G-13, picks, seen in game; `16-world-actions.md`), and what changes with the date following each area's authority (gardens G-17, forage spawners G-19, seen in game), and only the host writing saves, with every owner's latest snapshot (G-20, seen in game; `09-world-sync-and-save-data.md` section 5). This page is the rule every world-sync task in `BACKLOG.md` follows. The facts about the game come from the decompiled source (`Decompiled/Assembly-CSharp/TotS/`) and from the two-instance run of 2026-11-19 (`TEST-RUNS.md`); where something is a guess it says so.

## The decision

1. **The host is the authority.** It holds the canonical world and is the only one that writes the save.
2. **When the host does not have an area loaded, the first player who loaded it is that area's authority** ("owner"). The owner runs the area with its own game and sends the area's state to the host, which keeps it and relays it.
3. **An "area" is one streamed scene** (a `StreamingScene`, named by its scene path). Global systems are never owned by anyone but the host.
4. **The host loads the areas around every player's hobbit** (G-06): a remote hobbit keeps its streaming agent on the host. So the host has nearly every area a player stands in loaded, and rule 2 applies only in the few cases listed under "Streaming" below. Clients load only their own surroundings.

## What an area is in this game (verified against game code)

### One streamed world

There is one continuous world. Interiors are not separate levels: walking into the General Store, the Green Dragon or the player's home has no loading screen (harness runs, 2026-11-18). The `TotS.Areas` `Area`s are logical regions used for location names, barks and quest checks ("being in the GeneralStore is being in the MarketPlace", in `Area.cs`); they decide nothing about loading.

Loading is done by `TotS.Streaming`:

| Piece | Role |
|---|---|
| `StreamingWorld` (scene `StreamingWorld`) | Holds every `StreamingWorldScene`: `Grid` scenes on a tile grid (`World_<x>_<y>`) and `Overlay` scenes (for example `HouseInterior`). |
| `StreamingZone` + `StreamingTrigger` | Trigger colliders, `Entry` or `Exit`. A trigger counts colliders whose `GameCollider.StreamingAgent` is set; a zone with an entry count raises the `LoadCount` of its scenes (and of `StreamingWorldSceneLoadIfUnlocked` scenes whose unlock key is set). |
| Streaming agents | The player's `PlayerCollider` and the camera's `CameraCollider`; with this mod, on the host, every remote hobbit's `PlayerCollider` too (G-06). Zones are also held by `StreamingTriggerAlways` (while enabled) and by `StreamingTriggerCutscene`, which the `CutsceneManager` switches on for a cutscene's location. |
| `StreamingManager` | Loads and unloads one scene at a time, by priority, from the `LoadCount`s (`ScriptUpdate`, `UpdateLoadQueues`). Rebuilds the NavMesh for scenes marked `BakeToNavMesh`. |

Scenes loaded on both instances in the 2026-11-19 run, with the two hobbits about 50 m apart near the pond and the Ivy Bush: `StreamingWorld`, `GameManager`, `World_HighDetail`, `Clouds`, `Background`, `Audio`, `World_Additive_Foraging`, `Tales`, `World_Additive_MapLocations`, the grid tiles `World_2_1` to `World_3_3`, and `HouseInterior`. The grid tiles and `HouseInterior` are what streams. The others that hold world state (`Audio`, `Background`, `Clouds`, `Tales`, `World_Additive_Foraging`, `World_Additive_MapLocations`, `World_HighDetail`) had a `LoadCount` of 1 on both games wherever the hobbits were in G-11 (the Ivy Bush, home, the orchard): always loaded. `StreamingWorld` holds state too but is no `StreamingWorldScene` (no `LoadCount`). `World_Additive_Foraging` holds no state at all (no static or dynamic items; looked at in G-12): **forage state is per tile**. Each forage spawner (`ItemSpawnerLocation` with its `ItemSpawner`) is a static item of a `World_x_y` tile (a tile has 90-120 static items), its shown forageables are that tile's dynamic items, and the spawner keeps the IDs of its items, shown or hidden.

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
- forage spawners: `ItemSpawnerLocation` refreshes after a number of days drawn with `UnityEngine.Random` from the spawner's database entry (`RefreshRateDaysMin` to `Max`). Some are also switched on and off by the game's conditional actions (Butterfly Cups at night, quest packages), which each game evaluates by its own clock and state; only the authority's switch shows or hides (BUG-70, `16-world-actions.md`, Forage refresh).

Because of the random draws, two games loading the same scene from the same buffer can disagree. That is why every area needs exactly one authority at a time.

### Global state (always the host)

Not tied to any scene, so never owned by a client:

- the clock and calendar (`DateTimeManager`); weather is a function of the date (`WeatherController.GetWeatherConditionForDate`, a pattern table) unless overridden (festivals, the debug panel; a festival is the host's for everyone since A-10, `15-clock-and-weather.md`, Festivals);
- the item table (`ItemManager`: every item instance, IDs from a plain counter `m_NextItemId`);
- the household inventories in `InventoryManager` (`Storage`, `Pantry`, `Tools`, `Recipes`, `Mailbox`, `Quest`, `ChickenTrough`);
- quests and every Articy global (`QuestManager`), unlocks (`UnlockManager`), relationships, mail, shops (the stock and every purchase since A-04, `16-world-actions.md`, Shops), clubs, shared meals (the household's one queued meal and who runs it since A-08, `16-world-actions.md`, Shared meals), home styling (`StylingManager`; every change ordered by the host since A-12, `16-world-actions.md`, Home styling: the surfaces' styles are in their scene, the universal styles in `StylingManager`'s save block);
- NPCs: `NPCManager` spawns and schedules every villager itself; they are not scene objects. Since A-02 the host runs every named villager and the others show it, except the villager a player talks to, which that player's game runs for the dialogue (`17-npcs.md`). A villager in an area only a client has loaded walks on ground the host does not have (no NavMesh, no operatables) unless the host streams around remote hobbits (G-06's setting, on by default).

Per-player state (each player's backpack, wardrobe, seed bag, currency, hobbit) belongs to that player and is kept by the host for saving (`09-world-sync-and-save-data.md`, `ALTERNATIVES.md` §6).

### Two things that matter for the design

- **Item IDs collided; each game now has its own range (G-09).** `ItemManager.NextItemId` is a counter, rebuilt at load from the highest ID in the save. After a join both games went on from the same number, so the first item each made (a forage refresh, a caught fish, a cooked meal, a scene's initial items) got the same ID. Now the host gives each joiner a slot at its join, and every game makes its IDs in its own range, `slot × 2^32 + number` (host and offline: slot 0), the items of a scene's first load included (`09-world-sync-and-save-data.md`, section 3). Seen in G-09: forage spawners in Day Dreamer's Orchard refreshed on both games when B first went there, two Wild Beef on A (slot 0) and one on B (slot 1): different IDs, and different outcomes of the same refresh, which is why an area needs one authority (G-12).
- **A remote hobbit streams areas on the host.** It is a copy of the player prefab, whose `PlayerCollider` has a `StreamingAgent`. Seen on 2026-11-19 (G-05): B warped to Day Dreamer's Orchard, 165 m from A, and A loaded six more grid tiles around B's hobbit (`World_0_2` to `World_1_4`). G-06 kept this on the host and took it away on clients (next section).

## Streaming: the host loads every player's surroundings (G-06, decided 2026-11-19)

**Decision:** on the host a remote hobbit keeps its streaming agent, so the host loads the areas around every player as around its own and is the authority for all of them. On a client a remote hobbit has no agent: other players' surroundings would only cost the client memory and updates. Code: `RemoteHobbitStreaming` (`10-remote-players.md`). The user's rule holds unchanged: the host decides, and an area the host has not loaded is decided by the first player who loaded it; G-06 only makes that second case rare.

**Why:** it costs the host little, and it turns the owner rules from the common case (every time a client walks out of the host's range, with a handoff each time the host follows) into a fallback.

**Measured on 2026-11-19** (one machine, 32 GB; Photon US East; the runs are in `TEST-RUNS.md`). The world is a 6 × 6 grid of tiles, `World_0_0` to `World_5_5`; a hobbit keeps 4 to 6 of them loaded (2 × 2 or 2 × 3 around it), plus `HouseInterior` near home.

| Case (A hosts at the Ivy Bush) | A's tiles | A's frame rate | A's memory | A's CPU (process) |
|---|---|---|---|---|
| A alone | 4 (`World_2_2` to `World_3_3`) | 52 fps | working set 5.81 GB, private 10.6 GB | 3.5-3.9 cores |
| A test bot (H-02) taken to Day Dreamer's Orchard (172 m) | 10: six more, loaded within 4.3 s as it passed at 40 m/s | 52 fps before and after; lowest 0.25 s interval 47.8 fps | working set +10 to +20 MB | unchanged, 3.8-4.0 cores |
| Three bots warped from beside A to three far corners | 16: twelve more, all loaded within 1.85 s | 52.1 → 51.4 fps; lowest 2 s window 50, lowest 0.25 s interval 45 fps (during the loads) | working set +78 MB, private +188 MB | 4.4 → 4.3 cores (noise) |
| A real B warped to the orchard (both games running) | the six orchard tiles, within 1.8 s; unloaded within 0.7 s when B left the room there | 49 fps throughout (both games running), 46-48 during the loads | not readable: with both games the machine had 0.1-0.6 GB free and Windows trimmed A's working set | — |
| Read inside the game (`multiplayer_perf`, second run): A alone, then B beside A, B at the orchard, B back | 4, 4, 10, 4 | 60 fps every time (vsync at 60 Hz: a cap); GPU 9.0 ms alone, 9.0-12.7 near, 9.9-10.3 far | Unity allocated 4287, 4321, 4347, 4330 MB; private bytes 10,595, 10,921, 10,965, 10,956 MB | main thread 10.6, 12.8-14.1, 12.6 ms |

Unloading follows too: the bot warped back beside A and its six tiles unloaded within 0.75 s. The first runs' 52 fps was read from `/state`; the second run's in-game sampler shows 60 fps under vsync at 60 Hz, so the frame rate is capped and says little: GPU and CPU frame times do (`FrameTimingManager`, readable in this build on Direct3D 11 though its feature flag says off). B's six far tiles cost A about +27 MB of Unity allocation and +44 MB of private bytes (allocation given back when B returned; reserved and private memory are kept), and no GPU time that stands out: the two games share one GPU, and the spread between two readings with B beside A (9.0 and 12.7 ms) is larger than near against far. Memory is read inside the game because Windows trims working sets when memory is short (A's went from 3.7 to 2.4 GB with both games running); private bytes and Unity's own counters are not trimmed. Details: `TEST-RUNS.md`, G-06's open items. On a weaker host, or with more players spread out, the cost grows with the tiles: at most 36, the whole grid. `Debug` / `Host Streams For Remote Hobbits` switches it off for the host (a test aid, below).

**Found on the way, fixed (BUG-57):** Unity sends no `OnTriggerExit` for a destroyed collider, so a remote hobbit removed inside streaming zones (its player left, a bot was removed) kept those zones' scenes loaded for good: three bots removed in far corners left A with 12 extra tiles minutes later. A remote hobbit now leaves its zones as it goes (`10-remote-players.md`). Seen: a bot and a real B removed at the orchard, and the orchard tiles unloaded within 0.7 s.

**Where the owner rule still applies:** an area a client has loaded and the host has not. With G-06 that happens only in these cases:

1. **The host's game is paused** — since G-10 only while it saves or quits, briefly. The game sets `Time.timeScale` to 0 in its pause menu, pausing modal screens (tutorials, the shared-meal prompt), the save screen, quitting and the debug state (`GameStateManager`: `PauseGameState`, `ModalUIGameState`, `SaveGameState`, `QuittingGameState`, `DebugGameState`); physics stops and `StreamingTrigger.FixedUpdate` does nothing, so the host's scenes stop following remote hobbits until it resumes. **G-10 decided that in a room with another player the pause menu and pausing modals do not pause the game** (`15-clock-and-weather.md`): seen 2026-11-19, A in its pause menu loaded the six orchard tiles when B warped there. Left: the save screen, quitting, the debug state, and `StreamingManager` starting no load or unload while the host writes or reads a save (a join snapshot, an autosave), all brief. **Seen (2026-11-19, before G-10):** A opened its pause screen (the Lorebook) for about 70 s while B warped to the orchard and walked: B's hobbit moved on A at once (playback runs on real time), A kept sending its own position, but A's scenes stayed as they were (4 tiles; the hobbit still counted in the 8 zones it had left, since without a physics step no trigger exits or enters). Within 0.4 s of resuming the hobbit was in its new zones, and 1.6 s after A had the six orchard tiles. Nothing broke on either side. So a pause is a real window in which a client stands where the host has nothing loaded; the host's network keeps running through it.
2. **Scenes a client loads without its hobbit:** its camera (`CameraCollider` is an agent, and the host has no copy of a client's camera; it usually sits in the zones the hobbit is in), and cutscene locations its own `CutsceneManager` switches on (`StreamingTriggerCutscene`): A-09 decided these are ordinary loads (claimed, the host's copy taken, let go as they unload); no scene in this build has any (`18-cutscenes.md`).
3. **The moment after a client enters an area:** the host loads it one network delay plus the 0.15 s playback delay plus its load queue later (`StreamingManager` loads one scene at a time; 0.5 to 1.8 s seen after a warp). This must not make the client owner for a second: the host counts an area as loaded once its `StreamingWorldScene.LoadCount` is above zero (loaded or queued), and answers a claim only after giving its own load a short time to start (built in G-11: 1 s; in G-11's runs with streaming on, every one of 27 claims was refused at once, the host's `LoadCount` already above zero).
4. **The test aid:** `Debug` / `Host Streams For Remote Hobbits` off (`multiplayer_configure {hostStreamsForRemoteHobbits: false}`), the reliable way to make the fallback happen in a test.

**What still always applies:** the host's copy of an area is the canonical one, and a client that loads an area needs the host's latest state of it first: changes made while the client did not have it (by the host or another player) are not in the client's own buffer. That is the replica half of G-12, needed whatever streams (built: "Area state transfer" below).

## Rules

### Who decides what

| State | Authority |
|---|---|
| Global systems (list above), item IDs (which range each player makes them in, G-09), the save | Host |
| An area the host has loaded | Host |
| An area the host has not loaded | Its owner: the first player who loaded it, as recorded by the host. Since G-06 only in the cases listed under "Streaming" |
| A player's hobbit (position, animation, held tool) | That player (owner-authoritative, unreliable packets) |
| A player's personal inventories and currency (backpack, wardrobe, gardening, seed bag, coins) | That player acts on them in their own game; the host mirrors them, with the item records, as the copy its save writes and their next join starts from (G-14, `09-world-sync-and-save-data.md` section 4). Gifts between players are decided by the host: the giver must hold the items, the receiver must have room, and the host moves them between the two players' records (G-16, `16-world-actions.md`, Gifts) |
| The household's inventories (storage, pantry, chicken trough, tools, ...) | Host. A client's move into or out of them is a request the host checks against what is still there, the first wins (G-15: a global world action, `16-world-actions.md`, Storage); the host keeps the player's mirror in step |

An action that touches an area and global state together (taking furniture out of the shared storage and placing it; harvesting into a backpack) runs on the area's authority. If that is not the host, the owner first asks the host for the global half (reserve or move the item), and applies the area half only once the host agrees. Decorating (G-18) works that way: taking furniture out of the storage is the host's decision before the item is in the player's hand, and its placement is then the area authority's (`16-world-actions.md`, Decorating).

### How a player acts on an area it does not own

Request, apply, broadcast: the acting player sends a request; the authority checks it against its live objects, applies it with the game's own code, and broadcasts the result; everyone with the area loaded applies the result. The acting player does not change the world first (no prediction) unless a task finds the delay unbearable. Requests to a client-owned area go through the host, which forwards them. **Built in G-13** (`WorldActionService`, `16-world-actions.md`): the authority's own player acts with the game's code and announces it; a pick asked of the host was answered in 0.46-0.50 s over Photon, and the first request to reach the authority wins.

### Keeping the host's copy current

Since G-06 there is an owner only in the fallback cases under "Streaming"; the last paragraph here (a player loads an area only from the host's latest copy) applies to every load.

The host keeps a buffer (plus referenced item records) for every area it does not have loaded. An owner sends a fresh snapshot of its area (`StreamingScene.Write` and the `ItemManager` entries):

- when it stops owning it (unload or handoff);
- when the host asks (another player is about to load the area; the host is about to save or send a join snapshot);
- after a change, at most every few seconds while the area keeps changing, so a crash loses little.

The host stores it as that scene's `m_Buffer` (and merges the item records) and versions it. A player about to load an area (its `LoadCount` goes above zero) must have the latest version before `LoadEnd` reads the buffer; it asks the host and holds the load until the answer arrives. **Built in G-12** ("Area state transfer" below); asking owners before the host's saves since G-20.

### Handoffs

These apply to the fallback cases under "Streaming" (an owner exists only there) and to the join, which applies always.

| Situation | What happens |
|---|---|
| A player loads an area nobody owns and the host has not loaded | It sends `ClaimArea`. The host grants the first claim it receives and records the owner. Until the grant arrives the area is read-only for that player. **Built (G-11); the read-only part G-13:** until the grant a player's actions there are requests, which the host holds until it has granted the area, then passes on to the new owner (`16-world-actions.md`; not yet seen in a run). |
| **Two players enter at once** | Both claim; the host's order decides, the second claimant gets "owned by X" and becomes a replica. **Built (G-11)**, seen with two bots. |
| **The host arrives in an area another player owns** | **Built (G-12; the freeze G-13, seen):** the host asks the owner for a final snapshot and holds its own `LoadEnd` until it arrives. The owner freezes the area (rejects requests, and its own player's changes go through the request path) from sending the snapshot until it hears the new owner. The host loads from the snapshot, announces itself as authority, and the old owner becomes a replica. **G-11 built the last sentence** (the host decides from the moment its `LoadCount` rises, before its own load); the snapshot, the freeze and the held `LoadEnd` are G-12. |
| **The owner leaves the area** | **Built (G-12, seen).** It unloads the scene, sends the snapshot with `ReleaseArea`. If other players still have the area loaded, the host hands it to the one who loaded it earliest; otherwise the area is unowned and the host keeps the buffer. **G-11 built it without the snapshot** (`ReleaseArea` when the scene starts unloading; the hand-on seen with bots). |
| **The owner leaves the room or drops** | **Built (G-12, seen with a killed process).** No final snapshot: the host keeps the last one it received (hence the periodic snapshots) and hands the area on as above. Changes since the last snapshot are lost. **G-11 built the hand-on** (seen with a bot removed); the snapshots are G-12. **Seen again in G-21** with `multiplayer_leave` and with a killed process: six orchard areas unowned at once, the host keeping B's last periodic copy of each; the leaver's record, with where it stood, stays for its next join (`09-world-sync-and-save-data.md`, section 6). |
| **The host leaves the area** | It unloads the scene; its own `UnloadStart` writes the buffer, which it keeps. Players still in the area: the earliest becomes owner, and loads nothing (it already has the scene; it just starts deciding). **Built (G-11)**: 3 s after the host's `LoadCount` falls to zero, so a client walking out with the host's copy of its hobbit releases first. |
| **A player joins mid-session** | **Built (G-12, seen with test bots).** Before the host saves the join snapshot it asks every owner for a fresh snapshot (with a time limit) and installs them, so the snapshot is the whole current world. The joiner also receives the owner table (**built, G-11**: the area table is `AreaClaimService`'s snapshot part; the owners' snapshots are G-12). It claims areas as it loads them like anyone else. Nothing that happens after the snapshot is lost: the joiner parks every packet from its join and, once the world has loaded, replays them in arrival order, skipping those the snapshot contains (done in G-02; `06-network-services.md`, Join handshake). A world event therefore has to be a sequenced packet (`Host` or `Sender`) and its service has to write its state in `GetSyncPacketData`. |
| **The host leaves the room** | The session ends (host migration is `BACKLOG.md` 4.3): every client leaves the room and carries on offline in its copy of the world (on Photon since G-22, BUG-65). |

### Area claims (G-11, built and seen 2026-11-19)

Code: `AreaClaimService` (`06-network-services.md`), `AreaTable`, the status's `areas` (`13-control-tools.md`). The runs are in `TEST-RUNS.md`.

- **An area, in the code,** is a scene of the streamed world (it has a `StreamingWorldScene`, so a `LoadCount`) that holds world state (a `StreamedScene` once loaded), keyed by its lower-cased path as in `StreamingManager.m_Scenes`. A scene with state but no `LoadCount` here (`StreamingWorld`) is always the host's.
- **A client holds an area** from the moment the scene has read its state (`LoadEnd` has run: state `PostLoading`, `PostInitialLoad`, `Active`, or an unload still queued, which can be cancelled) until it starts unloading it (`PreUnloading`, just before `UnloadStart` writes the buffer). Its service looks at its `StreamingManager` five times a second and sends `ClaimArea` / `ReleaseArea` for the changes, to the host only, in order on one reliable channel. A joiner claims everything it has loaded as soon as it is synced. The host holds what its `LoadCount`s say; it claims nothing.
- **The host decides** five times a second and at every claim and release:
  - its own `LoadCount` for the scene above zero (loaded or queued): it decides the area; every client holding it is a replica, and a claim is refused at once;
  - otherwise a claim waits 1 s (`ClaimGraceSeconds`) for the host's own load to start, and the area waits 3 s (`HostLeftGraceSeconds`) from the last moment the host had it; then the first client still holding it, in the order the claims arrived, becomes its owner: "granted" for a new claim, "handed on" when it had been a replica (its owner let go, left the room, or the host left the area);
  - when the host's `LoadCount` rises in an area a client owns, the host decides it from then on and the owner becomes a replica.
- **Every game has the table:** the host sends it whole (`AreaTable`, with a counter) at the end of each frame in which it changed, and in the join snapshot. Each entry: the scene, whether the host has it (and its `LoadCount`), the owner, and the holders with their claim number and role (`owner`, `replica`, `pending`).
- **Seen:** with the host streaming for remote hobbits (the default), 27 claims over two warps and two walks of B, every one refused at once (A had the tiles: `LoadCount` 1 at the claim); B's camera never loaded a tile A lacked. With `Host Streams For Remote Hobbits` off: B's six orchard tiles granted to B 1.1-1.4 s after each claim; A warping there took all six over within one check (B a replica); A leaving them again handed them back to B 2.9 s later; B warping home released them, and the orchard left the table. Two bots claiming one tile in the same frame: claims 0-17 ms apart, the first to reach the host granted, the other a replica; once the bot that sent second arrived first and won, which is the rule (arrival order at the host).
- **State (G-12):** the claims decide who writes an area; its state moves as "Area state transfer" below says. The host still takes an area over the moment its `LoadCount` rises, before its own `LoadEnd`; G-12 holds that load until the owner's snapshot is in. A replica does not act on an area it does not decide: since G-13 its actions are requests to the authority (`16-world-actions.md`; picks only so far).

### Area state transfer (G-12, built and seen 2026-11-19)

Code: `AreaStateService` (`06-network-services.md`), `AreaState`, `Patches/StreamingScene_Patches.cs`; the status's `areas` (`version` per entry, and `state`; `13-control-tools.md`). The runs are in `TEST-RUNS.md`.

- **A copy of an area** (`AreaState`) is its buffer, as `StreamingScene.Write` makes it, plus the `ItemManager` records (`Item.WriteSaveGame`, the save's own item format) of the items it refers to: its dynamic items, the items its forage spawners keep (`ItemSpawner.m_CurrentItems`, hidden ones too), its item finders' targets (the only two streamed behaviours that store item IDs), and the bed of every planted plant among them. A game that lacks an item's record drops the item when it reads the buffer, so the records travel with it. The receiver makes the items it lacks (their IDs are in the sender's range, G-09, so they never clash with its own) and gives the others the sender's aspect data, except items shown in a scene loaded there. A copy travels compressed in 16 KB pieces, as a join snapshot does (`AreaStateChunk`), checked against its length and SHA-256.
- **A client loads an area only from the host's latest copy.** When one of its world scenes (one with a `LoadCount`) is queued to load, it asks the host (`AreaStateRequest`). Its runtime loader then goes on loading the scene with Unity, and holds after Unity has loaded it and before `StreamingScene.LoadEnd` reads the buffer (`StreamingSceneLoaderRuntime.UpdateLoadingState` is skipped for those frames) until the answer is in; the answer replaces the scene's buffer and brings the item records. At most 20 s (`ClientHoldSeconds`), then it loads its own buffer and logs a warning. The streaming manager loads one scene at a time, so a held scene holds the queue behind it. A scene the host says holds no state loads as it is from then on.
- **The host answers** from its live scene when it has the area loaded (written as an unload writes it: `PreWrite`, whose terrain read-back from the GPU takes a few frames, `Write`, `PostWrite`; never while a save is being written or read); after its own load when it is loading it; after `ClaimGraceSeconds` (1 s) when it has not loaded it, giving its copy of the client's hobbit time to enter the zone; then from its stored buffer, after a fresh snapshot from the owner if a client owns the area (at most `OwnerAnswerSeconds`, 5 s). With the host streaming for every hobbit (G-06) the answer is nearly always the live scene: the host loads the tile for the client's hobbit and answers when that load is done. Seen: 0 to 2.2 s from request to answer.
- **Owners keep the host's copy current.** An owner (the fallback) writes each area it owns every `PeriodicSeconds` (5 s) and sends the copy when its content changed; sends a final copy when it unloads the area (at `UnloadStart`, which can come before its release); and answers the host's `AreaSnapshotRequest` from its live scene, or from the buffer its unload wrote. The host asks when another player is about to load the area, when it is about to load it itself, and before a join snapshot (every owner, the snapshot waiting at most 5 s). The host takes a copy from the area's owner, or from the client that owned it until 10 s ago, while the host's own scene has not read its state (unloaded, queued or held); it stores it as the scene's buffer and merges the item records.
- **The host arriving** in an area a client owns asks the owner for its snapshot the moment its own load is queued, and its load holds before `LoadEnd` until the snapshot is in (at most `HostHoldSeconds`, 10 s). An owner that **leaves the room or drops** sends nothing: the host keeps the last copy it took (the periodic one), the area becomes unowned (G-11), and the changes since that copy are lost.
- **Versions:** the host counts a version per area: it goes up each time a copy it records (its own unload or live write, an owner's snapshot) differs in content from the last one (a hash of the buffer without the trailing zeros an unload's writer leaves). A tile written again without a player's change can differ (positions of moving things, the terrain), so a new version means "written again and different". A client shows the version of the copy it last received.
- **Since G-13** (`16-world-actions.md`): changes made while players share an area loaded travel live as world actions, so a replica's own pick is a request to the authority and the authority's picks reach every replica within a round trip; an owner freezes an area from the moment the host asks for its take-over snapshot. Only picks are world actions so far: other changes a replica makes to an area it does not decide (a pick-up, a spawner refresh at a date change) still stay local until its next load of the area replaces them.
- **Before the host's saves** (G-20, `09-world-sync-and-save-data.md` section 5): the save's pre-write step asks every owner for a fresh snapshot (`AreaStateService.RefreshOwnedAreas`, the join's refresh) and writes once each has answered, at most 5 s. Seen: four orchard tiles B owned, 0.52 s, and the save held B's latest World_1_3.
- **Not built:** a client keeps the records of items an area no longer refers to (harmless: a client writes no save, G-20).

### Time

Decided and built in G-10 (2026-11-19); details in `15-clock-and-weather.md`. The host's `DateTimeManager` is the clock, calendar and weather. Clients run theirs at the host's speed and follow the host's time, weather and season; they never change any of them themselves, start no night and never pass out: the day changes only through the night the host runs (backlog G-19).

**Which stops count:** the shared clock runs while at least one player's own game would run it (roaming, and no story stop of their own), and stops for a story-wide stop on the host (`OverrideEnableTiming(false)`: `QuestStopGameTimeWhileQuestPlaying`, festivals, falling asleep) and the host's night. A player's menus, shops, dialogue and cutscenes, host or client, take only their own vote away. In a room with another player no pause menu or pausing modal pauses the game (above, Streaming, case 1). Before G-10 the client's clock started 21 game minutes behind the host's and both ran on their own; since, they agree within half a game minute (`TEST-RUNS.md`).

## Homes (A-18b)

A client that shows another player's home (`22-homes.md` section 9) decides none of the homestead's areas (the tiles under the homestead and the interiors): its copy of the host's home there is not kept up to date, and an owner's snapshot would write it over the host's. It sends a last snapshot of each it owns before it switches; the host takes them back, never grants or hands them to it meanwhile, and refuses its snapshots of them (`AreaClaimService.MayOwn`, `AreaStateService.OnOwnerState`).

## Option not taken: the host streams only for its own player

Taking the streaming agent off remote hobbits on the host too (the backlog's default before G-06) would keep the host's memory at one player's surroundings. Every client walking out of the host's range would then claim the tiles it loads, snapshot them to the host, and hand them over each time the host followed: the owner rules would run all the time, at area borders that players cross often. G-06 measured the saving as about 0.1-0.2 GB and no frame rate for three players in far corners, so the host streams for everyone instead (above). `Debug` / `Host Streams For Remote Hobbits` keeps this option switchable, for tests and in case a host machine proves too small. NPCs are not part of the cost either way: `NPCManager` spawns and schedules every villager itself, not per scene.
