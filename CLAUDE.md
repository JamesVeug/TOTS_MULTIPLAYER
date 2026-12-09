# CLAUDE.md

Guidance for Claude Code in this repository. This page holds the rules, the layout and where to look; the detail of each system is in `docs/systems/` (one page each), kept in step with the code.

## What this is

A BepInEx 5 plugin (`Multiplayer.dll`, GUID `TOTS.Multiplayer`) that adds online multiplayer to the Unity game *Tales of the Shire*. One player's game hosts the world; there is no server. The transport is a setting: **Steam** (the default), **Direct** (UDP to the host's address, LiteNetLib) or **Photon** (for testing only, see the licence rule below).

**Where it stands (2026-11-30):** the goal, two players playing a day together, was met on 2026-11-19 (G-22), and every planned task since (A-01 to A-21: the story, villagers, shops, cooking, fishing, mail, homes...) is done and seen in game with two copies on one machine. Open work is in `docs/BACKLOG.md` (M4 to M6) and `docs/BUGS.md`. A Steam client and a Steam Deck have never been run.

## Build

```
git submodule update --init                                        # after a clone: the shared network code
dotnet build TOTS_Multiplayer\TOTS_Multiplayer.csproj -t:Compile   # compile everything, no deploy
dotnet build TOTS_Multiplayer.sln                                  # build AND deploy into the game
```

- **A full build deploys.** `TOTS_Multiplayer`'s `Deploy` target (AfterTargets=Build) packages the DLLs into `bin\<Config>\net48\NexusMods\` (and zips `Multiplayer-<version>.zip`), then copies them into the game's `BepInEx\plugins\Multiplayer\`. `-t:Compile` builds the library projects and compiles the plugin without deploying: use it to check code; deploy to test in game.
- The build needs the game installed. `Directory.Path.props` (git-ignored, imported by `Directory.Build.props`) sets `TOTSPath`; game assemblies come from `$(TOTSPath)\TotS_Data\Managed\`; `BepInExPath` is `$(TOTSPath)\BepInEx\`.
- The **ModdingTools** mod must be installed in the game (`BepInEx\plugins\ModdingTools\ModdingTools.dll`): a compile-time and runtime dependency (`TOTS_ModdingTools`, e.g. `ModdedSaveManager.AddCustomSaveSystem`).
- `Assembly-CSharp.dll` and `ArticyRuntime.dll` are referenced with `Publicize="true"`: private and internal game members are directly accessible.
- The plugin's version is `<Version>` in `TOTS_Multiplayer.csproj` (`Plugin.PLUGIN_VERSION` reads it through the generated `TOTS_Multiplayer.PluginInfo`). `manifest.json` and `CHANGELOG.md` are updated by hand.

### Language versions

`TOTS_Multiplayer` uses `LangVersion=latest` (file-scoped namespaces, collection expressions, target-typed `new`). `SteamServiceLayer` and the submodule's `RealtimeService`, `HostRelayLayer`, `DirectServiceLayer`, `Photon` and `PhotonServiceLayer` are **C# 7.3**: no newer syntax there. The submodule's `Framework/` sources compile into the plugin with its language version. All target `net48`.

## Testing

- No unit tests, no linter. Verification is the running game: two copies on one machine, **A** the host (control port 8765) and **B** the client (8766), driven through the harness (the `tots` MCP tools, backed by the TOTS_Control plugin; `UNITY_BUILD_MCP`'s `tots` branch, worktree `C:\GitProjects\UNITY_BUILD_MCP-tots`, since 2026-12-01; it was TOTS_MCP), and `$(TOTSPath)\BepInEx\LogOutput.log`. Setup and recipes: `docs/TESTING.md`. Back up saves before a test.
- A task is done when it has been seen in game and recorded in `docs/TEST-RUNS.md`. Add a section there for every run, the user's own included. Say plainly when a change is compiled but not seen in game.
- Not testable on one machine: a Steam client (both copies are the same Steam user; it needs two accounts on two machines, backlog 1.13), and a Steam Deck.
- Photon and Direct can be tested with two copies (`game_launch {arguments}` with `--multiplayer-transport <Steam|Direct|Photon>`, which overrides the setting for that run).

## Rules

- **The player README** (`TOTS_Multiplayer/README.md`) is for players who are not technical (6.6). Plain words; never transport, packet, sync, snapshot, authority, client, plugin, config, log, or a backlog or bug ID. A setting's label and its choices as the Mods tab shows them (Transport: Steam, Direct, Photon) and a file name are named as they are. Its "Ways to connect" keeps its ping figures and what has been tried in step with `TEST-RUNS.md`. Every change a player sees (a feature, a fixed or new bug, a setting, a setup step) updates it and `CHANGELOG.md`. The `Deploy` target ships README, CHANGELOG, `manifest.json`, `icon.png`, `LICENSE` and `THIRD-PARTY-NOTICES.txt`; the README has no screenshots (their `images/` folder deleted by the user, 2026-12-10).
- **BepInEx:** Every Tales of the Shire mod's README recommends installing the [BepInEx Pack for Tales of the Shire](https://www.nexusmods.com/talesoftheshirealordoftheringsgame/mods/6) from Nexus Mods to play mods (the user, 2026-11-30); keep it in any README or install step written here.
- **Photon ships in the release** (the user, 2026-12-10), as the testing choice of Transport, though its licence does not clearly allow shipping its DLLs (6.4, `docs/reference/PHOTON-LICENCE.md`); the repositories are public (this one since 2026-11-28, the submodule since 2026-11-29). Making a release: `docs/systems/01-build-and-deploy.md`, Making a release. `TOTS_Multiplayer/LICENSE` is MIT in the user's name (JamesVeug, since 2026-12-09), and the root `LICENSE` the same text (since 2026-12-10; it was LGPL 2.1 from the import); `icon.png` is the mod's own since 2026-12-10, a screenshot from the game (it was ModdingTools' icon).
- **The game's own defects** (seen with this mod removed) are fixed only in the UnofficialPatch mod, never in `TOTS_Multiplayer`, not even a copy, and the multiplayer does not depend on it. It is a separate mod in its own repository since 2026-11-30 (github.com/JamesVeug/TOTS_UNOFFICIALPATCH, checked out at `C:\GitProjects\TOTS_UNOFFICIALPATCH`; GUID `TOTS.UnofficialPatch`, deployed by `dotnet build UnofficialPatch.sln` there) with its own `CLAUDE.md`; it reads the game's code from this repository's `Decompiled/`. The two never reference each other.
- **World sync follows `docs/systems/14-authority-and-areas.md`:** the host decides; an area (a streamed scene) the host has not loaded is decided by the first player there. Check `docs/BUGS.md` before debugging a system.
- **Read the game's code before writing or changing a Harmony patch** (`Decompiled/`, below): several bugs here came from guessing.
- **Keep the docs in step** with code changes: the system page, `BACKLOG.md`, `BUGS.md` (a fixed bug is deleted from it), `FEATURES.md`, the player README.
- **TOTS_Control:** this mod has **no reference** to it and must keep it that way (below, Control tools).

## The shared network code: `UnityRealtimeNetworkService/` (git submodule)

Its own repository (`C:\GitProjects\UnityRealtimeNetworkService`, github.com/JamesVeug/UnityRealtimeNetworkService), cut from this one on 2026-11-30. Its `README.md` and `CLAUDE.md` have its rules. It holds the projects `RealtimeService`, `HostRelayLayer`, `DirectServiceLayer`, `Photon` and `PhotonServiceLayer` (this mod's own copies of the last two until 2026-12-09; compiled for this game through its `Game.props`, which reads `GameManaged` and `UnityModulesVersion` from the root `Directory.Build.props`) and `Framework/`, the framework's game-free files, compiled into this plugin through `Framework.props`.

- **Nothing of this game goes in the submodule.** Commit in the submodule first and push it, then commit its new commit here.
- Keep to the UniTask members its README allows (`UniTask.Yield()`, `UniTask.FromResult`, completion sources).

## Decompiled reference code

`Decompiled/` (git-ignored) holds ILSpy output: `Assembly-CSharp/` (the game, code under `TotS/`), `ModdingTools/`, `Facepunch.Steamworks.Win64/` (the game's Steam wrapper), `ArticyRuntime/`, `UMA_Core/`, `Assembly-CSharp-firstpass/`, `WW.Core.Runtime/`, `WDebugCore/`.

- Never compiled, never edited, never committed or packaged (copyrighted); never copy game code into the plugin. One file per type: `Glob` `Decompiled/**/PlayerManager.cs`.
- For a transpiler, check real IL: `ilspycmd -il "<Managed>\Assembly-CSharp.dll"`.
- The game swallows exceptions in every save-system callback (empty `catch`). This mod's save system logs its own; with `Debug` / `Trace Logging` on, `SaveExceptionLogging_Patches` logs the game's.
- `docs/reference/`: `DECOMPILED.md` (regenerating), `GAME-CODE-MAP.md` (a tour of the game code: states, events, the 33 save systems, the player, Steam), `MODDINGTOOLS.md`.

## Documentation

`docs/README.md` indexes everything: `docs/systems/01` to `22` (one page per system), `BACKLOG.md` (ordered tasks with a "done means" check each; task IDs `G-nn` toward the goal, `A-nn` after it, `H-nn` harness, `n.n` milestones), `BUGS.md` (`BUG-nn`; the next new one is in its intro), `FEATURES.md` (`F-nn`), `ALTERNATIVES.md`, `TESTING.md`, `TEST-RUNS.md`, `EDGE-CASES.md` (`E-n.n`: the edge and race checks, each with whether it has been seen in game), `CHECKINS.md`. The root `README.md` is the repository overview.

## Architecture

| Project | Where | Role |
|---|---|---|
| `Photon` | submodule | Photon Realtime's source (the parts a plugin needs) plus Exit Games' `Photon3Unity3D.dll`. Third-party; avoid editing |
| `RealtimeService` | submodule | Transport-agnostic contracts: `IRealtimeLayer`, `IPlayer`, `IRoom`, listeners, `Packet`, `PacketCodes`, `Authority`, `Result`, `MockRealtimeService`; `Attributes_Fascade/` stubs Unity-editor attributes |
| `PhotonServiceLayer` | submodule | `PhotonService`, the layer over Photon (the mod gives its App ID, `RealtimeConfig.AppId`) |
| `HostRelayLayer` | submodule | `HostRelayService`, the abstract layer for transports with no server: the host hands out actor IDs, keeps the player list and forwards packets; a transport supplies its connections (`Transport...` members) and room finding |
| `SteamServiceLayer` | here | `SteamService` (a `HostRelayService`): a Steam lobby to find the room, Steam's relayed connections to the host, on the game's `Facepunch.Steamworks.Win64.dll` |
| `DirectServiceLayer` | submodule | `DirectService` (a `HostRelayService`) over UDP with LiteNetLib 1.3.1 (MIT, shipped with `THIRD-PARTY-NOTICES.txt`): the host listens on `Direct` / `Port`; a room is the host's address; LAN rooms by broadcast. No NAT punch-through |
| `TOTS_Multiplayer` | here | The plugin: game integration (`Multiplayer` namespace) plus the framework (`RealtimeService.*` namespaces): the submodule's `Framework/` and this mod's own services, events and bots under `Example/` (all live, despite the name; the `Example*UI`/`ExampleScene` scripts are the sample's leftovers) |

### Name collisions

- `RealtimeService.PlayerManager` / `RoomManager` / `Player` vs the game's `TotS.PlayerManager` / `TotS.Player` vs `Photon.Realtime.Player`: resolved with `using` aliases or full names.
- `Bot/` (namespace `Multiplayer`) and `Example/Bot/` (namespace `RealtimeService`) have same-named `Simulated*` classes; the plugin uses the `Multiplayer` ones, except `SimulatedNetworkEventDispatcher` (only in `Example/Bot/`).

### Component wiring (`Plugin.CreateRealtimeManager`)

Everything is built in code at plugin `Awake`:

```
Plugin GameObject
├─ NetworkManager, LocalSimulatedPlayerManager, (later) NetworkPlayerSaveDataManager
├─ NetworkMetre
└─ RealtimeManager   ← RealtimeConnectionController, PlayerManager, RoomManager,
   │                   NetworkObjectCollection, RealtimeManager, NetworkEventDispatcher,
   │                   + ANetworkService components
   └─ PhotonService | SteamService | DirectService   (one, by Multiplayer / Transport)
```

- The transport is read once here (`Plugin.ActiveTransport`; a change takes effect at the next start). Nothing above the child object knows which it is.
- Components find each other with `GetComponent<>()` and `GetComponentInChildren<IRealtimeLayer>()` in their `Awake`, which runs at `AddComponent`: **the `AddComponent` order in `Plugin.cs` is load-bearing.** `LocalSimulatedPlayerManager.Create` builds a bot's object inactive and activates it at the end.
- `Multiplayer` / `Active` off at start: `Plugin.Awake` applies no patch, and the game plays and saves as unmodded (keeping the mod's save block as read).

### Packets and events

- A message is an `INetworkEvent` struct (`Example/NetworkEvents/`) with a `PacketCodes` value, a `(Packet, BinaryReader)` constructor, a `(Packet, args…)` constructor and `Serialize()`. `NetworkEventDispatcher.RegisterNetworkEvents` finds every such struct at `Plugin.Awake`. (Their `[RuntimeInitializeOnLoadMethod]` `Init` methods never run here.)
- Send: `XNetworkEvent.Broadcast(args)` → `NetworkEventDispatcher.OnLocalPlayerRequestSendingPacket` → the `ANetworkService` with `OnPreSendPacket<T>` for the code. **No pre-send callback: the packet is silently dropped.** If it returns `true`, every service with `OnReceivedPacket<T>` gets it. Receive: `IRealtimeLayer` → `OnReceivePacketFromLayer` → every `OnReceivedPacket<T>` (no pre-send callbacks). Both look the code up in `PacketDatabase` (authority, sequencing; filled in `Plugin.cs`).
- Sequencing (`SequencedType`): `Host` (clients send to the host, which stamps an ID and rebroadcasts; a client that finds a gap reloads the host's world, `HostResync`), `Sender` (per-sender IDs, out-of-order queued), `None`. A processed event raises `NetworkEvents<T>` for app-level listeners.
- Frequent state skips the send path and goes unreliable: hobbit movement (`HobbitMovementService`, 10/s), villagers (`NpcService`), background villagers and animals (`BackgroundService`). Codes in `FrequentPackets` log nothing per packet unless trace logging is on.
- **Join handshake** (`SyncPacketService`): a client parks every incoming packet from its join and sends `RequestSyncServices` (with its `BuildIdentity`: a different mod build, game build or set of other mods is refused, `JoinRefused`; and its `RoomPassword` proof). The host captures every service in one call inside the game's save write (`SaveGameManagerService.SnapshotWorld`), deflates it and sends 16 KB `SnapshotChunk`s (`SnapshotTransfer`, SHA-256 checked); the client applies each part (the world last, loaded from the main menu as the game's own loads are), and `ANetworkService.FinishSync` replays the parked packets, skipping those below the snapshot's sequence IDs. **So a world event must be a sequenced packet** (`Host`/`Sender`); `None` packets are always replayed. `docs/systems/06-network-services.md`.
- **A new packet type:** a `PacketCodes` value (submodule `RealtimeService`), an `INetworkEvent` struct, a `PacketDatabase` entry in `Plugin.cs`, and a service registering both `OnPreSendPacket` and `OnReceivedPacket`. **A new service** also needs an `ANetworkService.ServiceTypes` entry and an `AddComponent` in both `Plugin.CreateRealtimeManager` and `LocalSimulatedPlayerManager.Create`. Transports carry any code.
- **A new world action** (most shared gameplay): a `WorldActionKind`, an `IWorldActionHandler` registered in `Plugin.Awake`, and a patch where the game does it. The area's authority acts with the game's code and `Announce`s; any other game `Request`s through the host and changes nothing until the answer (`Grant` runs the game's code for the requester); a global action (empty area key) is the host's. `docs/systems/16-world-actions.md`.

### Game integration: where each system is

Only `Plugin.cs` sits at the plugin project's root; every other script is in a folder by system (since 2026-12-10): `Areas/`, `Chat/`, `Clock/`, `Cooking/`, `Cutscenes/`, `Fishing/`, `Foraging/`, `GardenAndDecor/`, `Hobbits/` (remote hobbits, looks, the joiner's wardrobe), `Homes/`, `Inventories/` (item IDs, inventories, storage, gifts), `Mail/`, `Progress/`, `Quests/`, `SaveData/` (records, `HostSaves`), `Server/`, `Session/` (menus, rooms, joining and leaving, friends, the network metre), `Settings/`, `SharedMeals/`, `Shops/`, `Villagers/` (named and background), `WorldActions/`, `ControlTools/`, `Diagnostics/` (test aids), `Patches/`, `Bot/`, `Example/`. Namespaces did not change (`Multiplayer`). A new script goes in its system's folder.

Who decides what, in one line each; the page has the detail. "Host" means the host decides and every game applies; "each player" means kept on the player's own game and, for a client, in its record on the host.

| System | Rule | Main code | Doc |
|---|---|---|---|
| Menus and session | Main menu's own buttons play offline; **Multiplayer** joins by room name (password, public room list, Photon region; the host toggles); pause menu **Host Multiplayer** hosts the world loaded, the one way to host (the main menu's Host Game removed 2026-12-10); Lorebook **Players** tab with the host's Remove / Remove and block | `Patches/FrontEndMainMenuPage_Patches.cs`, `MultiplayerMenu`, `LorebookHostButton`, `LorebookPlayersPage`, `RoomBrowsing` | 08, 03 |
| Steam friends | Join Game in Steam's friends list (rich presence) and the Players tab's Invite Steam friends; a friend's invite or Join Game opens the Multiplayer menu and joins, or asks first in a world | `SteamService.Friends.cs`, `FriendInvites` | 02, 08 |
| Host leaving, drops | No host migration: when the host leaves every client leaves and `SessionNotice` offers save and play offline / quit to menu / exit. A dropped player is waited for 60 s on every transport; `RealtimeConnectionController.RecoverConnection` rejoins (a client never creates) and reloads the host's world | `SessionNotice`, `RealtimeConnectionController`, `HostRelayService.LeaveCurrentRoomByDrop` | 03, 08 |
| World transfer | The host's whole save through the game's `SaveOperation`; a client in a world quits to the main menu (room kept) and loads from there | `SaveGameManagerService`, `SyncFile` | 09 §1 |
| Player records | One `NetworkPlayerData` per user ID in the mod's save system (block versions 1 to 10; one it cannot read is kept as read, BUG-97), kept while away; a transpiler stops `PlayerManager.ReadSaveGame` before `InitializePlayer` so this mod makes the local or a remote hobbit | `SaveData/NetworkPlayerSaveDataManager`, `PlayerManager_Patches` | 09 §4, §6 |
| Remote hobbits | Each player owns their hobbit and look; others play movement 0.15 s behind with animation, tools, emotes, cooking and fishing poses; name tag, map marker; on the host a remote hobbit streams the world around it | `RemotePlayer`, `RemoteHobbitMotion`, `RemoteHobbitAnimation`, `HobbitAnimationState`, `PlayerLook`, `RemoteHobbitNameTag`, `RemotePlayerMapMarkers` | 10 |
| Item IDs | Each game makes IDs in its own range, `slot × 2^32 + n`; the host is slot 0 | `ItemIdRanges`, `ItemIdService` | 09 §3 |
| Clock, night, festivals | Host's clock, weather and season; the host's bed ends the day for everyone (or, the host's option, when everyone is in bed); a client never autosaves; the festival is the host's | `ClockService` (`.Night`, `.Festival`), `SharedNight`, `DateTimeManager_Patches` | 15 |
| Areas | A client claims the areas it loads; the host grants an area it has not loaded to the first claimer; a loading client takes the host's latest copy; owners send snapshots | `AreaClaimService`, `AreaStateService`, `StreamingScene_Patches` | 14 |
| Foraging, refreshes | World action by the area's authority; spawner refreshes and conditional switches by the authority | `ForagingActions`, `ForageRefresh`, `ForageSwitches` | 16 |
| Inventories | Backpack, wardrobe, gardening, seed bag, tools, recipes and coins each player's (mirrored on the host); every other inventory the household's, moves decided by the host; quest items the household's | `PlayerInventoryService`, `StorageActions`, `OwnToolsAndRecipes`, `QuestItems` | 09 §4, 16 |
| Gifts | Backpack items to a player within 3.5 m, the host decides | `GiftActions` | 16 |
| Gardening, decorating, styling | By the area's authority (gardening, placing); taking from and stashing to storage and styling commits by the host | `GardenActions`, `DecorActions`, `StylingActions` | 16 |
| Shops | Stock and purchases the host's; only the host restocks; the tailor's stock per player's wardrobe | `ShopActions`, `ShopOwned` | 16 |
| Cooking, fishing | One cook per kitchen (host); fish shadows by the area's authority, one fisher per shadow | `CookingActions`, `FishingActions`, `FishingCounters` | 16 |
| Mail and letters | Each player's mailbox; the tales' letters copied to every player; players' letters at the letter desk | `PlayerMail`, `TaleLetters`, `PlayerLetters`, `LetterWritingPage` | 09 §4, 16 |
| Progress | Unlocks, village points and friendship the household's; clubs, missions, tutorials, villager knowledge, waiting rewards, cookbook and nine personal blocks each player's | `UnlockActions`, `VillagePoints`, `FriendshipSync`, `PlayerProgress`, `PlayerRelationships`, `PlayerPersonal` | 09 §4, 16 |
| Villagers | The host runs every named villager; a talker's game drives the one it talks to (one talker per villager); shop counters and bells follow | `NpcSync`, `NpcPuppet`, `NpcTalk`, `NpcShops`, `NpcBells` | 17 |
| Background villagers, animals | The host's, placed around every player | `BackgroundSync`, `AnimalPuppet` | 17 |
| Shared meals | One meal for the household (host); the bell-ringer's game runs it; players invited by letter | `SharedMealActions`, `MealInvites`, `SharedMealHome` | 16, 17 |
| Cutscenes | Each player's own; story quest cutscenes watched together | `CutsceneSync`, `StoryCutscenes` | 18, 19 |
| Quests | One story, the host's; a client's steps asked of the host; what a quest does "to the player" happens on the acting player's game; step counters the household's | `QuestSync`, `QuestCounters` | 19 |
| Saving | Only the host writes; it collects every client's inventory and area snapshots first | `HostSaves` | 09 §5 |
| Homes | Each player's homestead in their record, shown per game at the letterbox's People tab; decided by the first client showing it; the owner chooses who may change it | `HomeLayer`, `HomeDeciders`, `HomeAccess`, `NewHome`, `BroughtHome`, `HomeEggs`, `MailboxPeopleTab` | 22 |
| Chat | Chat key opens a field; log bottom left; bark-style bubbles; Steam's keyboard on a Deck | `ChatWindow`, `ChatBubbles`, `SteamTextInput` | 20 |
| Settings | BepInEx entries shown in ModdingTools' Mods tab, by key only, in bind order | `Configs` | 12 |
| Bots | `Debug` / `Spawn Test Bot`: an in-process client on Photon or Direct (not Steam: one Steam identity per process) | `Bot/` | 11 |
| Headless server | `--multiplayer-server` (with `-batchmode -nographics`): a host nobody plays; its clients make no hobbit for it; the day ends when every client is in bed or at midnight, the clock stops with nobody in; a client acts for the story; the owner's state in their record; admin chat commands, timed saves (6.9) | `HeadlessServer`, `ServerHost`, `ServerRecords`, `ServerAdmin` | 21 |

**Settings (`Configs.cs`):** ModdingTools' Mods tab shows each entry by its key alone, with no description, in bind order, so entries are bound in the order a player needs them; a value range shows as a slider labelled "Camera Sensitivity" (a ModdingTools defect: use a value list); a text entry is set at every keystroke, so its effects wait until typing stops (`Configs.AfterTyping`). `Player Name`, `Room Name` and `Max Players` sit in the `Photon` section but apply to every transport.

### Control tools (`ControlTools/ControlTools*.cs`)

Tools for TOTS_Control, the localhost server an AI agent drives the game through (`UNITY_BUILD_MCP`'s `tots` branch, was the TOTS_MCP repo; players do not have it). TOTS_Control finds the private `Plugin.RegisterControlTools(Action<IDictionary<string, object>>)` by name through the BepInEx chainloader; **BCL types only, no reference to TOTS_Control.** Handlers run on the main thread, take and return JSON, throw `ArgumentException` (400) or `InvalidOperationException` (409), and answer within 25 s. Every system adds tools to inspect it and to act at a set moment (`test_*`); the list is in `docs/systems/13-control-tools.md`.

### Harmony conventions

Patches live in `Patches/<GameType>_Patches.cs` as static `[HarmonyPatch]` classes, applied in bulk by `Harmony.CreateAndPatchAll(assembly)` in `Plugin.Awake`. Explicit interface implementations are patched by string name (e.g. `"TotS.SaveGame.ISaveGameSystem.ReadSaveGame"`). A remote hobbit is the game's player prefab with a `RemotePlayer` component: patches check for it to skip what only the local player should run.
