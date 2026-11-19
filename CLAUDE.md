# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is

A BepInEx 5 plugin (`Multiplayer.dll`, GUID `TOTS.Multiplayer`) that adds online multiplayer to the Unity game *Tales of the Shire*, over Photon Realtime or Steam networking (a config choice). It is an early work-in-progress prototype: many Harmony patches only log, and the noisy ones are silent unless the `Debug` / `Trace Logging` config entry is on.

## Build

```
dotnet build TOTS_Multiplayer\TOTS_Multiplayer.csproj -t:Compile   # compile everything, no deploy
dotnet build TOTS_Multiplayer.sln                                  # build AND deploy into the game
```

- **A full build of `TOTS_Multiplayer` deploys.** Its `Deploy` target (AfterTargets=Build) packages the DLLs into `bin\<Config>\net48\NexusMods\` and then copies them into the game's `BepInEx\plugins\Multiplayer\` folder. Use the `-t:Compile` form to check that code compiles; it builds the four library projects and compiles the plugin but never reaches `Deploy`. Only deploy when the user wants to test in game.
- The build needs the game installed. `Directory.Path.props` (git-ignored, imported by `Directory.Build.props`) sets `TOTSPath`; game assemblies are referenced from `$(TOTSPath)\TotS_Data\Managed\`. The deploy destination `BepInExPath` is `$(TOTSPath)\BepInEx\`.
- The **ModdingTools** mod must be installed in the game (`$(TOTSPath)\BepInEx\plugins\ModdingTools\ModdingTools.dll`) — it is a compile-time and runtime dependency (`TOTS_ModdingTools` namespace, e.g. `ModdedSaveManager.AddCustomSaveSystem`).
- `Assembly-CSharp.dll` and `ArticyRuntime.dll` are referenced with `Publicize="true"` (BepInEx.AssemblyPublicizer), so private/internal game members are directly accessible from plugin code and patches.
- There are no tests and no linter. Verification means running the game and reading `$(TOTSPath)\BepInEx\LogOutput.log`. Claude cannot run the game: say plainly when a change is compiled but untested in game.
- The plugin's version is `<Version>` in `TOTS_Multiplayer.csproj`; `Plugin.PLUGIN_VERSION` reads it through the generated `TOTS_Multiplayer.PluginInfo` class. `manifest.json` and `CHANGELOG.md` are updated by hand.

### Language versions

`TOTS_Multiplayer` compiles with `LangVersion=latest` (file-scoped namespaces, collection expressions, target-typed `new` are used). `Photon`, `PhotonServiceLayer`, `SteamServiceLayer` and `RealtimeService` are **C# 7.3** — don't use newer syntax there. All target `net48`.

## Other files

The root `README.md` is the repository overview. `TOTS_Multiplayer/README.md`, `CHANGELOG.md`, `manifest.json` and `icon.png` are copied into the release package by the `Deploy` target, so they are player-facing. `TOTS_Multiplayer/LICENSE` and `icon.png` came from other projects and have not been reviewed. `TOTS_Multiplayer/Scripts/` is empty.

## Decompiled reference code

`Decompiled/` (git-ignored) holds ILSpy output for the game and its dependencies. **Read the game's implementation before writing or changing a Harmony patch** — several bugs in this repo came from guessing.

| Folder | Contents |
|---|---|
| `Decompiled/Assembly-CSharp/` | The game (~3,500 files; game code under `TotS/`) |
| `Decompiled/ModdingTools/` | The ModdingTools mod this plugin depends on |
| `Decompiled/Facepunch.Steamworks.Win64/` | Steam wrapper the game ships |
| `Decompiled/Assembly-CSharp-firstpass/`, `WW.Core.Runtime/`, `WDebugCore/` | Supporting game/studio code |

- Not part of the solution, never compiled. Do not edit it, and do not copy game code into the plugin.
- Copyrighted: never commit it or include it in a release package.
- One file per type: find a class with `Glob` (`Decompiled/**/PlayerManager.cs`).
- The game swallows exceptions in every save-system callback (empty `catch`), so failures there are silent. This mod's own save system logs what it throws before the game discards it; with `Debug` / `Trace Logging` on, `SaveExceptionLogging_Patches` logs the game systems' swallowed exceptions too.
- For a transpiler, check real IL, not decompiled C#: `ilspycmd -il "<Managed>\Assembly-CSharp.dll"` and search the output.

`docs/reference/DECOMPILED.md` has the regenerate commands; `docs/reference/GAME-CODE-MAP.md` is a guided tour of the game code (states, events, save systems, player); `docs/reference/MODDINGTOOLS.md` covers the ModdingTools APIs this plugin uses.

## Further documentation

`docs/README.md` indexes one page per system (`docs/systems/`), plus `docs/BUGS.md` (known defects by `BUG-nn` ID), `docs/BACKLOG.md` (the ordered tasks toward the goal — two players playing a day together — one session each, with a check to run in the game), `docs/FEATURES.md` and `docs/ALTERNATIVES.md` (design options), `docs/TESTING.md` (two copies of the game on one machine as host and client) and `docs/TEST-RUNS.md` (what has been seen working in the running game). Every world-sync change follows `docs/systems/14-authority-and-areas.md`: the host decides, and an area (a streamed scene) the host has not loaded is decided by the first player there. Check `BUGS.md` before debugging a system. The 41 bugs of the first code review were fixed without running the game. The first in-game run (2026-11-15, host and one bot on Photon) showed hosting, the bot joining, a remote hobbit spawning and the host's half of the world sync working; on 2026-11-19 a second game instance joined as a real client and loaded the host's world. Per-player save data round trips and the whole Steam transport are still unverified, and nothing but chat, hobbits (movement G-05, animation and the tool in hand G-07, looks G-08) the clock (G-10) and areas' state as a player loads them (G-12: from the host's latest copy; G-11 records who decides each area) is replicated after the join yet, and picks of forageables (G-13: world actions, decided by the area's authority) are replicated after the join, and each player's own inventories and coins (G-14) are mirrored on the host, and moves to and from the household's inventories through the storage screen (G-15: a global world action the host decides) are shared; no other world action (a planting, a pick-up, a decoration) is shared yet, so expect to find more when they first run. Keep these pages in step with code changes, and add a section to `TEST-RUNS.md` when the user reports a run.

## Architecture

Five projects, layered bottom-up:

| Project | Role |
|---|---|
| `Photon` | Vendored Photon Realtime SDK source (`LoadBalancingClient` etc.) plus prebuilt `Photon3Unity3D.dll`. Third-party; avoid editing. |
| `RealtimeService` | Transport-agnostic contracts: `IRealtimeLayer`, `IPlayer`, `IRoom`, listener interfaces, `Packet`, `PacketCodes`, `Authority`, `Result`, and an in-memory `MockRealtimeService`. `Attributes_Fascade/` stubs out Unity-editor attributes (`ShowInInspector`, `ReadOnly`) so ported code compiles. |
| `PhotonServiceLayer` | `PhotonService` — the `IRealtimeLayer` implementation over Photon. |
| `SteamServiceLayer` | `SteamService` — the `IRealtimeLayer` implementation over Steam (lobby to find the room, relayed connections to the host), using the `Facepunch.Steamworks.Win64.dll` the game ships. Written, never run. |
| `TOTS_Multiplayer` | The plugin: game integration (`Multiplayer` namespace) **plus** the high-level networking framework under `Example/` (`RealtimeService.*` namespaces). |

`TOTS_Multiplayer/Example/` is a port of a standalone Unity networking sample. Despite the folder name, it is the live framework (`RealtimeManager`, `NetworkEventDispatcher`, services, `PlayerManager`, `RoomManager`). The `Example*UI`/`ExampleScene` scripts in it are leftovers from the sample.

### Name collisions to watch

- `RealtimeService.PlayerManager` / `RoomManager` / `Player` vs the game's `TotS.PlayerManager` / `TotS.Player` vs `Photon.Realtime.Player`. Files resolve these with `using` aliases or full qualification.
- `Bot/` (namespace `Multiplayer`) and `Example/Bot/` (namespace `RealtimeService`) contain same-named `Simulated*` classes. The plugin uses the `Multiplayer` versions, except `SimulatedNetworkEventDispatcher` which only exists in `Example/Bot/`.

### Component wiring (`Plugin.CreateRealtimeManager`)

Everything is built in code at plugin `Awake`, not from prefabs:

```
Plugin GameObject
├─ NetworkManager, LocalSimulatedPlayerManager, (later) NetworkPlayerSaveDataManager
├─ NetworkMetre
└─ RealtimeManager   ← RealtimeConnectionController, PlayerManager, RoomManager,
   │                   NetworkObjectCollection, RealtimeManager, NetworkEventDispatcher,
   │                   + ANetworkService components
   └─ PhotonService  ← ConnectionHandler, PhotonService (IRealtimeLayer), PhotonPingServer
      or SteamService ← SteamService (IRealtimeLayer)
```

Which child is built depends on the `Multiplayer` / `Transport` config entry, read once in `CreateRealtimeManager` and kept in `Plugin.ActiveTransport`. Changing the entry takes effect at the next game start. Nothing above the child object knows which transport it has.

Components find each other with `GetComponent<>()` on the same object and `GetComponentInChildren<IRealtimeLayer>()` in their own `Awake`, which runs immediately on `AddComponent`. **The `AddComponent` order in `Plugin.cs` is therefore load-bearing** — a component must be added after everything its `Awake` looks up. `LocalSimulatedPlayerManager.Create` works around this for bots by building the object inactive and activating it at the end.

### Packet / event pipeline

- A network message is an `INetworkEvent` struct (in `Example/NetworkEvents/`) with a `PacketCodes` value, a `(Packet, BinaryReader)` deserializing constructor, a `(Packet, args…)` constructor, and `Serialize()`.
- Sending: `XNetworkEvent.Broadcast(args)` → `BroadcastNetworkEvent` → `NetworkEventDispatcher.OnLocalPlayerRequestSendingPacket`. Receiving: `IRealtimeLayer` → `NetworkEventDispatcher.OnReceivePacketFromLayer`.
- Both paths look up the code in `PacketDatabase` (authority + sequencing; populated in `Plugin.cs`). The send path then looks for an `ANetworkService` that registered `OnPreSendPacket<T>` for that code: **if no service has a pre-send callback, the outgoing packet is silently dropped**; if the callback returns `true`, every service with `OnReceivedPacket<T>` for that code gets it via `ANetworkService.OnReceivePacket`. The receive path never runs pre-send callbacks; it hands the packet straight to every service with `OnReceivedPacket<T>` for the code.
- Hobbit movement (`HobbitMove`, about 10 a second per player) skips the send path: `HobbitMovementService` sends it itself with `IRealtimeLayer.SendUnreliablePacket` (unreliable, unsequenced; the host relays a client's), and codes listed in `FrequentPackets` log nothing per packet unless trace logging is on. A joiner drops (does not park) them until its world has loaded (`ANetworkService.KeepUntilSynced`).
- `ANetworkService.OnReceivePacket` applies sequencing (`SequencedType`): `Host` = non-hosts send to the host, the host stamps a sequence ID and rebroadcasts, everyone processes on receipt from the host (a client skips an ID it has already applied); `Sender` = per-sender sequence IDs with out-of-order packets queued and old ones skipped; `None` = process immediately. Outgoing packets are queued and drained in `Update` (`m_PacketsToSendPerFrame`).
- After a service processes an event it calls `NetworkEventDispatcher.ProcessNetworkEvent`, which raises `NetworkEvents<T>` for app-level subscribers (`NetworkEvents<T>.Listen/Ignore`, as in `NetworkManager.cs`).
- **Join handshake** (`SyncPacketService`, the rule every world-sync service relies on): the host is synced on room join. A client parks every incoming packet from its join, sends `RequestSyncServices` at once, and the host captures every service (sequence table + `GetSyncPacketData`) in one call inside the game's save write step (`SaveGameManagerService.SnapshotWorld`), packs every service's part into one block, deflates it and sends it in 16 KB `SnapshotChunk` pieces (`SnapshotTransfer`). Once every piece is in and the block matches its length and SHA-256, the client applies each part (`SyncUsingPacketDataFromHost`; the world last, which starts the load); a lost or late piece fails the join before anything is applied. It then waits for the world to load, and `ANetworkService.FinishSync` replays the parked packets in arrival order, skipping those below the snapshot's next sequence ID for their sender. A world event must therefore be a sequenced packet (`Host`/`Sender`); `None` packets are always replayed. See `docs/systems/06-network-services.md`.

Adding a new packet type touches: `PacketCodes` (in the `RealtimeService` project), a new `INetworkEvent` struct, a `PacketDatabase` entry in `Plugin.cs`, and a service registering both `OnPreSendPacket` and `OnReceivedPacket`. Adding a new service also needs a `ANetworkService.ServiceTypes` entry and an `AddComponent` in both `Plugin.CreateRealtimeManager` and `LocalSimulatedPlayerManager.Create`. None of this touches the transports: both carry any packet code.

`Plugin.Awake` calls `NetworkEventDispatcher.RegisterNetworkEvents`, which scans the plugin assembly for `INetworkEvent` structs and fills `NetworkEventDispatcher.AllNetworkEvents` before the dispatcher is created; a new event struct is picked up automatically. The `[RuntimeInitializeOnLoadMethod]` `Init` methods on the event structs are leftovers from the Unity sample: Unity only runs that attribute for assemblies baked into the player build, so they never run here.

### Game integration (`Multiplayer` namespace)

- **Session flow** (`Patches/FrontEndMainMenuPage_Patches.cs`): `NetworkManager` connects at startup (to Photon, or on Steam waits for the game to start Steam). Continue / Load Game are intercepted to `CreateRoom` first (player becomes host of a room named after the `Photon` / `Room Name` config entry), then run the original load, which goes ahead offline if no room is created within 10 seconds. A cloned "Multiplayer" main-menu button joins the room with that name. Rooms are unlisted; the name is how players find each other. Quitting leaves the room (`LorebookOptionsQuit_Patches.cs`).
- **World sync** (`SaveGameManagerService` + `SyncFile`): the host serializes the entire save through the game's `SaveGameManager.SaveOperation` into an in-memory `ISaveFile`, ships it as the service's sync payload, and the client loads it with `SaveGameManager.LoadGame` + `LoadWorld`.
- **Per-player save data** (`SaveData/`): `NetworkPlayerSaveDataManager` is a custom `ISaveGameSystem`. There is one instance; a postfix on `InventoryManager.OnEnable` (which runs on every world load, because the game's managers are world-scoped) registers it — through ModdingTools the first time, directly with `SaveGameManager.AddSystem` after that — and a postfix on `InventoryManager.OnDisable` removes it again. It stores shared inventories plus a `NetworkPlayerData` per Photon `UserID`. `PlayerManager_Patches` transpiles the game's `PlayerManager.ReadSaveGame` to return before `InitializePlayer`, so this manager decides whether to create the local player or a remote one.
- **Remote players**: `CreateRemotePlayer` instantiates the game's player prefab under an inactive parent and attaches `RemotePlayer`. Patches check for that component to skip `Player.Awake` and NPC activation handling for non-local players. `RemotePlayer` switches off the hobbit's `PlayerMovement` and `NavMeshAgent` (they would pull it back every frame) and adds `RemoteHobbitMotion`, which plays the owner's movement packets back 0.15 s behind, interpolated; `PlayerMovement_Patches` reports the local hobbit's warps so others show them at once. The movement packet carries the owner's animation state (`HobbitAnimationState`: move mode, hold/use/generic animations, the tool in hand); `RemoteHobbitAnimation` feeds it to the remote hobbit's own `CharacterAnimator` and shows a renderers-only copy of the tool. Parts of the prefab that act on the whole game are switched off or patched to skip remote hobbits (area visitors, camera volumes, grass position, audio listener: `10-remote-players.md`, What a remote hobbit runs). On the host a remote hobbit keeps the prefab's streaming agent, so the host loads the world around every player; on a client it has none (`RemoteHobbitStreaming`, G-06). Each player owns their look (`PlayerLook`: the game's three UMA recipe strings, personality, hobbit name): a joiner takes it from one of its own saves (`Multiplayer` / `Appearance Save`, else the save Continue would load) and wears it instead of the host's (`PlayerManager_Patches.WearJoinerLook`, BUG-44), and `PlayerLookService` sends it (Host-sequenced) so every game dresses that player's remote hobbit; the join snapshot carries every look. `RemoteHobbitNameTag` shows the player's room name over each remote hobbit (G-08).
- **Item IDs** (`ItemIdRanges`, `ItemIdService`, `ItemManager_Patches`): each game makes item IDs in its own range, `slot × 2^32 + number`; the host is slot 0 and gives each joiner a slot in its join snapshot; after a world's items are read the game's counter (`ItemManager.m_NextItemId`, not saved) is moved into the game's range (G-09, `09-world-sync-and-save-data.md` section 3).
- **Clock** (`ClockService`, `ClockState`, `DateTimeManager_Patches`): the host's `DateTimeManager` is everyone's clock, calendar and weather (G-10, `15-clock-and-weather.md`). The host runs it while at least one player's game would (each client votes), stopped by the host's story stops and night, and sends it at every change and every 2 s; a client runs its own at the host's speed and follows the host's time, weather and season, and its own attempts to set them, start a night or fall asleep are refused. In a room with another player the pause menu and pausing modals do not pause the game.
- **Areas** (`AreaClaimService`, `AreaTable`): who decides each area, a streamed scene of the world (G-11, `14-authority-and-areas.md`, Area claims). A client claims every area it loads and releases it as it unloads (it polls its `StreamingManager`); the host refuses a claim while its own `LoadCount` for the scene is above zero, else grants the first claim to arrive after 1 s, takes an area over when it loads it, and hands it on to the earliest other holder when the owner or the host lets go. Every game has the host's table (`multiplayer_status` `areas`). **Area state** (`AreaStateService`, `AreaState`, `StreamingScene_Patches`, G-12, `14-authority-and-areas.md`, Area state transfer): a client asks the host for an area's copy (its buffer plus the item records it refers to) when a world scene is queued to load, and the load holds before `StreamingScene.LoadEnd` until it is in; the host answers from its live scene (after its own load) or its stored buffer; an owner sends periodic, final and requested snapshots, which the host stores as the scene's buffer, with a version per area; the host's own load of an owned area, and a join snapshot, wait for the owner's snapshot. Forage state is per tile (spawners are tiles' static items).
- **World actions** (`WorldActionService`, `WorldAction`, `IWorldActionHandler`, G-13, `docs/systems/16-world-actions.md`): the shared request, apply and broadcast round every world task uses. The area's authority (the host, or the owner) acts with the game's own code and `Announce`s it; any other game `Request`s it through the host (which decides it against its live objects, holds it while its own load or a grant is under way, or passes it on to the owner) and changes nothing until the answer. The result (`WorldActionResult`, Host-sequenced) is applied by every game (`ApplyResult`, idempotent); the requester also gets its half (`Grant`); a refusal goes back through the host (`OnRefused`). The first request to reach the authority wins. An owner asked for its take-over snapshot freezes the area. Foraging is the first handler (`ForagePickHandler`, `Patches/ForageableItem_Patches.cs`): the requester's `Grant` runs the game's own `ForageableItem.Interact` for its player. A new world action is a `WorldActionKind`, a handler registered in `Plugin.Awake`, and a patch where the game does it. A global action (empty area key) has no area and is always decided by the host.
- **Household inventories** (`StorageMoveHandler`, `StorageMove`, G-15, `16-world-actions.md`, Storage): every `InventoryManager` inventory that is not a player's own (pantry, storage, chicken trough, tools, ...) is the host's. `InventoryManager_Patches` (`Transfer`, what the storage screen runs) and `StorageUIScreen_Patches` + `Inventory_Patches` (the screen's trash) let the host act and announce; a client requests (`WorldActionKind.StorageMove`, global) and changes nothing until the answer, whose `Grant` runs the game's own `Transfer`. The host checks against what is still there (the first request wins) and moves the IDs in or out of the requester's mirror record as it decides (G-14 stays consistent: an item put away is the same item, never destroyed or doubled).
- **Personal inventories** (`PlayerInventoryService`, `PlayerInventory`, G-14, `09-world-sync-and-save-data.md` section 4): the backpack, wardrobe, gardening, seed bag and coins are each player's; every other inventory is the household's (the host's world). A client acts on its own with the game's code and sends its whole state to the host after each change (packet `PlayerInventory`, with the item records the host lacks and the items it destroyed, noted by a prefix on `ItemManager.DestroyItem`); the host keeps it in that player's record (`NetworkPlayerData.Inventory`, save block version 2), which its save writes and keeps in memory after the player leaves. A joiner's own comes from that record in the host's world save (`NetworkPlayerSaveDataManager.ApplyOwnInventory`, after the read); a player new to the world gets the game's new-game state for these inventories.
- **Bots** (`Bot/`): with the `Debug` / `Spawn Test Bot` config entry on, `Plugin.OnWorldLoaded` spawns one `SimulatedPlayer` — a second, in-process client with its own `PhotonService` — that joins the current room, for testing without a second machine. Off by default. A bot can walk a hobbit of its own along a path (`SimulatedHobbitMovementService`, through the same `HobbitMovementService.SendIfDue` a player's game uses), so the host sees a moving remote hobbit with one game. Photon transport only: a process has one Steam identity, so a bot cannot join a Steam room.
- **Config** (`Configs.cs`): BepInEx config entries for multiplayer on/off, transport (Photon or Steam), a per-install player ID (the Photon user ID, generated on first run), region, player name, room name, max players, an optional Photon App Id, and a debug bot switch. ModdingTools shows them in the Mods tab of the game's settings; the transport, an enum entry, is a dropdown there. Player name, room name and max players sit in the `Photon` section but apply to both transports.
- **Control tools** (`ControlTools.cs`): tools for TOTS_Control, the localhost control server an AI agent drives the game through (separate TOTS_MCP repo, a dev tool players do not have): status, host, join, leave, configure, chat, bot spawn / move / remove, a snapshot fault switch for testing failed joins, an inspector for remote hobbits (components on or off, renderers, where the camera sees them), what the game's "is the player here" triggers and barks did (`test_triggers`), memory and frame timing read inside the game (`perf`), an NPC sent walking through a hobbit (`test_npc_walk`), the item ID check (`item_ids`), bots racing for one area (`test_area_race`), and a forageable picked at a set moment (`test_pick`, G-13), and a storage move at a set moment (`test_storage_move`, G-15). TOTS_Control finds the private `Plugin.RegisterControlTools(Action<IDictionary<string, object>>)` by name through the BepInEx chainloader; the convention is BCL types only, so this mod has **no reference** to TOTS_Control and must keep it that way. Handlers run on the main thread, take and return JSON, throw `ArgumentException` (400) or `InvalidOperationException` (409), and answer within 25 s. See `docs/systems/13-control-tools.md`.

### Harmony conventions

Patches live in `Patches/<GameType>_Patches.cs` as static `[HarmonyPatch]` classes, applied in bulk by `Harmony.CreateAndPatchAll(assembly)` in `Plugin.Awake`. Explicit interface implementations are patched by string name (e.g. `"TotS.SaveGame.ISaveGameSystem.ReadSaveGame"`).
