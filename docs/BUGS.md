# Bugs

All entries come from reading the code. **None has been reproduced in the running game.** "Confirmed" means the defect is evident from the code alone; "Check at runtime" means it depends on engine or game behaviour that was not observed. "Verified against game code" means the claim was checked against the decompiled game source in `Decompiled/Assembly-CSharp/` (and, for save-system registration, ModdingTools' `ModdedSaveManager`).

Paths are relative to the repo root. `Example/…` means `TOTS_Multiplayer/Example/…`.

## Summary

| ID | Severity | Area | One-line |
|---|---|---|---|
| BUG-01 | Critical | World sync | Host sends an empty world |
| BUG-02 | Critical | World sync | Client never gives received bytes to the loader |
| BUG-03 | Critical (masked) | Bots | Bot sync runs a load against the host's real save manager |
| BUG-04 | Critical | Events | Network events are never registered under BepInEx |
| BUG-31 | Critical | Save data | Loading a vanilla save with the mod empties the shared inventories |
| BUG-38 | Critical | World sync | Received world is ignored because `SyncFile.SaveVersion` is 0 |
| BUG-05 | High | Pipeline | Pre-send hooks also run on every receiver |
| BUG-06 | High | Transport | `CreateRoom` always reports success |
| BUG-07 | High | Transport | Disconnect during connect is reported as success |
| BUG-08 | High | Transport | `JoinRoom` retries broken; create path ignores the room name |
| BUG-09 | High | Transport | Broadcasting an empty payload throws |
| BUG-10 | High | Session | Single-player is blocked when Photon is unreachable |
| BUG-11 | High | Session | `OnWorldLoaded` throws outside a room; spawns a bot every load |
| BUG-12 | High | Services | Sync packet carries the wrong sequence table |
| BUG-13 | High | Services | `m_IsSynced` is never cleared |
| BUG-14 | Medium | Services | One-byte sequence and actor IDs overflow |
| BUG-15 | Medium (latent) | Services | Out-of-order drain can spin forever |
| BUG-16 | Medium | Services | Kick cannot be sent; `Owned` sequencing unhandled |
| BUG-17 | Medium | Config | Default region resolves to Asia |
| BUG-18 | High | Save data | Save system re-added on every `InventoryManager.OnEnable` |
| BUG-19 | High | Save data | Player data read from the save is discarded |
| BUG-20 | High | Save data | Incomplete player data makes a save fail and leaves the game with no active player |
| BUG-21 | Medium | Save data | `PostReadSaveGame` runs twice |
| BUG-22 | Low | Save data | Transpiler only intercepts version-2 player data |
| BUG-23 | Medium | Transport | Other players' join/leave complete local waits |
| BUG-24 | Medium | Transport | No timeouts anywhere |
| BUG-25 | Medium | Session | Random join silently becomes "host an empty room" |
| BUG-26 | Medium | Bots | Bot player manager unwired; global event cross-talk |
| BUG-27 | Low | Remote players | `SetPlayer` ignores its own lookup |
| BUG-28 | Low | Rooms | Null dereference in `RoomManager` |
| BUG-29 | Low | Transport | Ping traffic grows with the square of player count |
| BUG-30 | Medium | Network objects | Null owner; type-name deserialization |
| BUG-32 | Low | Patches | Wrong `__instance` type in quit patch |
| BUG-33 | Low | Build | Stale metadata, paths and version numbers |
| BUG-34 | Low | Diagnostics | Log spam |
| BUG-35 | Medium | Remote players | No cleanup on leave; none created for existing players |
| BUG-36 | Medium | Security | Packet sender identity and authority are not enforced |
| BUG-37 | Medium | Security | Rooms are public and shared by every install |
| BUG-39 | Low | Diagnostics | Save-exception finalizer can never fire |
| BUG-40 | Low | Build | No `BepInDependency` on ModdingTools |
| BUG-41 | Medium | Remote players | Remote hobbit is activated before it is enabled |

---

## Critical

### BUG-01 — Host sends an empty world
`Example/Services/SaveGameManagerService/SaveGameManagerService.cs:33-54` · Confirmed

`GetBytes` runs a `SaveOperation` into an in-memory `SyncFile`, then checks `File.Exists(TemporaryFilePathWrite)`. Nothing writes that file, so the method logs an error and returns an empty array. It only "works" if a stale file from an older build is still in the temp folder.

Verified against game code: `SaveOperation.Write` builds the stream and calls `ISaveFile.AsyncWrite`, so `file.results` does hold the save once the operation is done. The game itself drives save operations one `Update` per frame; the tight `while (!IsDone) Update()` loop here will hang if any system queues an async task during pre- or post-write (check at runtime). Constructing a `SaveOperation` directly also bypasses the manager's `m_CurrentOperation` guard, so it can overlap a real save or load.

**Fix:** drop the file check and return `file.results`; drive the operation from a coroutine/UniTask and wait for the manager to be idle first.

### BUG-02 — Client never gives received bytes to the loader
`SaveGameManagerService.cs:56-81`, `SyncFile.cs:43-47` · Verified against game code

The client writes the payload to `TemporaryFilePathRead`, then creates a fresh `SyncFile` whose `results` is null and passes it to `LoadGame`. `LoadGame` first calls `ClearSystemsData()`, then the `LoadOperation` constructor calls `AsyncRead`, where `stream.Write(results, …)` throws on null. The service's catch logs it and returns `false`; `LoadWorld()` is never reached and the save manager is left with its system data cleared.

`TryReadMetaData()` is not used by the load path, so its `false` return is harmless.

**Fix:** `file.results = bytes;` and skip the temp file. Then fix BUG-38, or the data is still ignored.

### BUG-38 — Received world is ignored because `SyncFile.SaveVersion` is 0
`Example/Services/SaveGameManagerService/SyncFile.cs:15` · Verified against game code

`LoadOperation.Read` switches on `m_File.SaveVersion` and only reads for versions 2–5. `SyncFile.SaveVersion` is a get-only auto-property, so it is 0 and no system receives data: neither `ReadSaveGame` nor `ReadEmptySaveGame` runs.

**Fix:** report the game's current save version (5, `kSaveGameVersion`), ideally sent by the host alongside the bytes so mismatched game versions can be rejected.

### BUG-31 — Loading a vanilla save with the mod empties the shared inventories
`SaveData/NetworkPlayerSaveDataManager.SaveLoad.cs:33-41`, `Patches/InventoryManager_Patches.cs:19-26` · Verified against game code

`NetworkPlayerSaveDataManager` holds the *same* `Inventory` objects as the game's `InventoryManager` (it fetches them with `GetInventory`). It is registered right after `InventoryManager` registers itself, so the game reads `InventoryManager` first, then calls our `ReadEmptySaveGame` for any save without a multiplayer block. That method calls `ClearSaveGame()` — `m_Items.Clear()` — on Tools, Storage, ChickenTrough, Mailbox, Pantry, Quest and Recipes. The next save persists the empty inventories.

It can also happen mid-session: `SaveGameManager.AddSystem` replays the read on a system added after data was loaded, and ModdingTools re-adds every custom system whenever `AudioManager.EnableSFX` runs.

**Fix:** never clear inventories the vanilla system owns. See `ALTERNATIVES.md` §6. **Back up saves before testing with the mod.**

### BUG-03 — Bot sync runs a load against the host's real save manager
`Bot/SimulatedSaveGameManagerService.cs`, `Plugin.cs:57-62` · Verified against game code

`SimulatedSaveGameManagerService` only overrides `GetBytes`. When a bot joins as a client and receives its `ServiceSync`, the inherited `SyncUsingPacketDataFromHost` calls the real `SaveGameManager.Instance.LoadGame` in the host's process.

Today BUG-02 masks the worst of it: `LoadGame` clears the host's cached system data, then throws before `LoadWorld()`. Once BUG-02 is fixed, the bot will reload the host's world, and because `Plugin.OnWorldLoaded` spawns a new bot on every world load, that can repeat indefinitely.

**Fix:** override `SyncUsingPacketDataFromHost` in the simulated service to discard the data; stop auto-spawning bots (BUG-11).

### BUG-04 — Network events are never registered under BepInEx
`Example/NetworkEvents/*.cs` (each `Init`), `Example/NetworkEventDispatcher.cs:44-56` · Check at runtime (high confidence)

Event structs add themselves to `NetworkEventDispatcher.AllNetworkEvents` from `[RuntimeInitializeOnLoadMethod]`. Unity builds the list of such methods when the player is built; assemblies loaded later by BepInEx are not scanned, and nothing in the repo calls `Init()` explicitly. With an empty list, `ProcessNetworkEvent` raises nothing, so `NetworkEvents<MessageNetworkEvent>.Listen(...)` and similar never fire for packet-borne events. Events raised directly by managers still work.

Second defect hidden behind the first: `BroadcastNetworkEvent` (a static class, not an `INetworkEvent`) also adds itself to the list. If registration did run, `Activator.CreateInstance` at `NetworkEventDispatcher.cs:46` would throw.

**Fix:** register event types explicitly in `Plugin.Awake` before adding `NetworkEventDispatcher` (or scan the assembly for `INetworkEvent` implementers; `FindAllDerivedTypes<T>` already exists, unused). Remove `BroadcastNetworkEvent.Init`.

---

## High

### BUG-05 — Pre-send hooks also run on every receiver
`Example/NetworkEventDispatcher.cs:81-111`, `Example/Services/MessagingPacketService.cs:40-54` · Confirmed

`OnReceivePacketFromLayer` looks up and invokes the service's *pre-send* callback for incoming packets. `MessagingPacketService.OnPreSendMessage` executes chat commands, so a `!name Bob` message renames every client that receives it.

**Fix:** on receive, skip the pre-send callback and go straight to the `OnReceivedPacket` listeners; or pass a flag telling the hook which direction it is running in.

### BUG-06 — `CreateRoom` always reports success
`PhotonServiceLayer/Photon/PhotonService.cs:591-627` · Confirmed

The method captures `joinResult` from the callback and then returns `Result.Success` unconditionally. A refused create (name clash, CCU limit) looks like success; callers then dereference `CurrentRoom`.

**Fix:** `return joinResult;`.

### BUG-07 — Disconnect during connect is reported as success
`PhotonService.cs:198-250`, `:804-822` · Confirmed

`OnDisconnected` invokes `onInternalConnectionChangedResult` with `Result.Success` and nulls `m_LoadBalancingClient`. A pending `ConnectToServer` treats that as "connected", assigns the null client to `ConnectionHandler` and returns success. `RealtimeConnectionController.OnConnectionChanged` simultaneously starts its own reconnect, so two connect attempts can overlap.

**Fix:** pass a failure `Result` from `OnDisconnected`; separate the connect and disconnect completion callbacks.

### BUG-08 — `JoinRoom` retries broken; create path ignores the room name
`PhotonService.cs:662-762` · Confirmed

- `waiting` is set to `true` once (`:672`) and never reset, so every retry after the first skips the wait and reuses the previous result.
- When creating (`:687`), `CreateNewRoomParams()` generates a random name instead of using `roomName`. `RealtimeConnectionController.RejoinRoom` defaults to `createIfNotExists: true`, so a dropped client can land alone in a new room.

**Fix:** reset `waiting`/`joinResult` at the top of the loop; give `CreateNewRoomParams` a name parameter.

### BUG-09 — Broadcasting an empty payload throws
`PhotonService.cs:461-487`, `:489-517` · Confirmed

The header is written with `BitConverter.GetBytes((byte)x)`. There is no `byte` overload, so each call yields two bytes. The writes overlap and happen to produce the right header, but the third write needs index 3, which does not exist when the payload is empty: `ArgumentException`. The single-target `SendCustomPacket` overload (`:448-455`) writes the bytes directly and is correct.

**Fix:** use the same direct assignments in all three methods; factor out one `Pack` helper.

### BUG-10 — Single-player is blocked when Photon is unreachable
`Patches/FrontEndMainMenuPage_Patches.cs:58-117` · Confirmed

Continue and Load are intercepted and only proceed after `CreateRoom` succeeds. On failure the handler logs and returns; the save never loads.

Related: `Configs.Multiplayer_Active` and `Configs.Photon_RoomName` are never read.

**Fix:** honour `Multiplayer_Active`; on failure fall through to the normal load and tell the player they are offline.

### BUG-11 — `OnWorldLoaded` throws outside a room; spawns a bot every load
`Plugin.cs:57-62` · Confirmed

`RealtimeManager.Instance.CurrentRoom.Name` is dereferenced unconditionally. **New Game** is not patched to create a room, so `CurrentRoom` is null there. The handler also creates a `SimulatedPlayer` on every world load and never destroys it.

**Fix:** guard on `HasJoinedRoom`; move bot creation behind a debug option.

### BUG-12 — Sync packet carries the wrong sequence table
`Example/Services/SyncPacketService.cs:71-98` · Confirmed

Inside the loop over all services, the code writes `m_NextSequenceID` — the `SyncPacketService`'s own table — for every service. Each receiving service then adopts a table that is not its own, so parked packets are matched against the wrong IDs.

**Fix:** expose the table on `ANetworkService` and write `service`'s.

### BUG-13 — `m_IsSynced` is never cleared
`Example/Services/ANetworkService.cs:529-544` · Confirmed

Leaving a room clears the queues and sequence table but leaves `m_IsSynced` true. After joining a second room as a client, services skip the sync gate and process packets against empty state.

**Fix:** set `m_IsSynced = false` on `RoomChangeType.Left`.

### BUG-18 — Save system re-added on every `InventoryManager.OnEnable`
`Patches/InventoryManager_Patches.cs:19-26` · Verified against game code

Each `OnEnable` adds another `NetworkPlayerSaveDataManager` component and registers it with `ModdedSaveManager`. `Instance` is overwritten and event listeners accumulate. The game keeps one slot per system key, so the save does not get duplicate blocks, but ModdingTools keeps every instance in a list and re-adds them all on `AudioManager.EnableSFX`; each re-add after a load replays `PreRead`/`Read`/`PostRead` on that instance (see BUG-31).

**Fix:** create once (check `Instance`) and register once.

### BUG-19 — Player data read from the save is discarded
`SaveData/NetworkPlayerData.cs:79-110`, `SaveData/NetworkPlayerSaveDataManager.SaveLoad.cs:102-136` · Verified against game code

The game's `ReadVersionV1/V2` assign a *new* `PlayerData` object to `PlayerManager.m_PlayerData`. `NetworkPlayerData.ReadSaveGame` then restores the previous value without keeping the new one, so its own `PlayerData` stays null (`PlayerData` is a class). `ReadVersionV1` then calls `CreateLocalPlayer(null)`, which throws on `playerData.Rotation`. The game swallows that exception (BUG-39), so a save that has a multiplayer block loads with no player and no error in the log.

**Fix:** `PlayerData = PlayerManager.Instance.m_PlayerData;` before restoring.

### BUG-20 — Incomplete player data makes a save fail and leaves the game with no active player
`SaveData/NetworkPlayerSaveDataManager.Network.cs:11-58`, `NetworkPlayerData.cs:51-74` · Verified against game code

`OnNetworkPlayerEvent` builds a local `playerData` and creates the hobbit, but never stores `Player`, `PlayerData` or `PlayerName` on the `NetworkPlayerData` it adds to the list. `ReadEmptySaveGame` has the same gap: it records `ActivePlayer` before creating one.

`WriteSaveGame` swaps `PlayerManager.m_ActivePlayer` to that null `Player` and calls the game's `WriteSaveGameV2`, which dereferences `m_ActivePlayer.transform` and throws. There is no `try/finally`, so the swap is never undone: `PlayerManager.m_ActivePlayer` stays null and `m_PlayerName` stays replaced after the save. The game swallows the exception and writes an empty multiplayer block.

**Fix:** assign the three fields from the created hobbit; restore the swapped fields in a `finally`; skip entries with no `Player`. Better, serialize from the hobbit directly instead of swapping manager state.

---

## Medium

### BUG-14 — One-byte sequence and actor IDs overflow
`Example/Services/ANetworkService.cs:198-205`, `:325-388`; `PhotonService.cs:448-451` · Confirmed

Sequence IDs are bytes incremented without wrap handling, while pruning (`<=`) and sorted insertion assume they only grow. After 255 packets from one actor in one service, ordering breaks. The original-sender actor number is also packed into one byte, but Photon actor numbers keep increasing as players join and leave a long-lived room.

**Fix:** widen both to 16 or 32 bits, or implement wrap-aware comparison.

### BUG-15 — Out-of-order drain can spin forever (latent)
`Example/Services/ANetworkService.cs:140-154` · Confirmed by reading; not reachable yet

When a parked packet is replayed, `OnReceivePacket` is called without its sequence ID (defaults to 0) and the loop compares against a `sequenceID` captured before the loop. For `SequencedType.Sender` the packet is judged out of order again, re-parked, the re-parked copy is removed, and the loop condition is still true. No registered packet uses `Sender` today.

**Fix:** pass `packet.SequenceID`, remove before processing, re-read the expected ID each iteration.

### BUG-16 — Kick cannot be sent; `Owned` sequencing unhandled
`Plugin.cs:106-112`, `Example/Services/HostPacketService.cs:12-15`, `ANetworkService.cs:319-322` · Confirmed

`PacketCodes.KickPlayer` has no `PacketDatabase` row and `HostPacketService` registers no pre-send callback, so `KickPlayerNetworkEvent.Broadcast` logs "Packet not found" and stops. `SequencedType.Owned` falls into the error branch.

### BUG-17 — Default region resolves to Asia
`Configs.cs:106-108`, `:19-27` · Confirmed (BepInEx behaviour assumed)

The default value is the code `"us"`, but the acceptable values are display names (`"USA, East"` …). BepInEx replaces an invalid value with the first acceptable one, `"Asia"`.

**Fix:** default to `"USA, East"`, or pick the best region automatically.

### BUG-21 — `PostReadSaveGame` runs twice
`Patches/SaveGameManager_Patches.cs:112-129` · Verified against game code

The prefix calls `m_System.PostReadSaveGame(context)` inside a try/catch and then returns `true`; the original `SystemInfo.PostRead` calls it again. For example `PlayerManager.UpdatePlayerFromSave` (appearance, saved recipes, unlock strings) runs twice per load.

**Fix:** return `false` from the prefix.

### BUG-22 — Transpiler only intercepts version-2 player data
`Patches/PlayerManager_Patches.cs:56-68` · Verified against the game's IL

The early return is inserted after `call ReadVersionV2`. In the game's IL the version-1 case and the default case branch (`br.s`) to the instruction *after* that point, so they skip the inserted return and still run `InitializePlayer`. The game currently writes version 2, so only old saves are affected.

**Fix:** insert at the branch target with its labels moved onto the inserted call, or replace the method with a prefix.

### BUG-23 — Other players' join/leave complete local waits
`PhotonService.cs:1096-1109`, `:1111-1137` · Confirmed

`OnPlayerEnteredRoom` invokes `onInternalJoinRoomResult` and `OnPlayerLeftRoom` invokes `onInternalLeaveRoomResult`. A local operation that is waiting can be completed by someone else's event.

### BUG-24 — No timeouts anywhere
`PhotonService.cs` (all `while (waiting)` loops), `Patches/FrontEndMainMenuPage_Patches.cs:53` · Confirmed

Every async operation polls a flag forever. A lost callback hangs the caller.

The Multiplayer button's `WaitWhile(() => m_CurrentOperation == null)` can never finish: the client calls `LoadGame(file, reloadWorld: false)`, and the game runs that operation to completion synchronously and nulls `m_CurrentOperation` before returning (verified against game code).

### BUG-25 — Random join silently becomes "host an empty room"
`PhotonService.cs:1067-1074` · Confirmed

`OnJoinRandomFailed` creates a room. A player who pressed Multiplayer when no room exists becomes host with no world loaded. The failure branch also invokes `onInternalJoinRoomResult` without a null check.

### BUG-26 — Bot player manager unwired; global event cross-talk
`Bot/LocalSimulatedPlayerManager.cs`, `Bot/SimulatedPlayerManager.cs:11-15`, `Example/PlayerManager/PlayerManager.cs:38-45`, `PlayerManager.Events.cs:43-58` · Confirmed

Nothing registers `SimulatedPlayerManager` (or the bot's connection controller as a room listener) on the bot's `PhotonService`; only `RealtimeManager` does this for the main client. Bot greetings therefore never run. Meanwhile the bot's manager subscribes to the global `NetworkEvents<ConnectionNetworkEvent>` and inherits paths that raise `PlayerListChangedNetworkEvent` on the global bus.

### BUG-30 — Network objects: null owner; type-name deserialization
`Example/NetworkObject.cs:10`, `:79-91` · Confirmed (system is dormant)

`OwnerID` returns `m_Owner.UserID` although `m_Owner` is null for deserialized and copied objects (the wire value is stored in the unused `m_OwnerID`). `Deserialize` calls `Activator.CreateInstance(Type.GetType(name))` on a type name read from the network, running an arbitrary parameterless constructor before the cast.

### BUG-35 — Remote hobbits: no cleanup, none for existing players
`SaveData/NetworkPlayerSaveDataManager.Network.cs`, `NetworkPlayerSaveDataManager.cs:77-98` · Confirmed

Only `Joined` is handled. Hobbits are never destroyed on `Left`, and they are parented under a persistent object. A joining client receives a player list, not `Joined` events, so it never creates hobbits for players already present unless they are in the save.

### BUG-41 — Remote hobbit is activated before it is enabled
`SaveData/NetworkPlayerSaveDataManager.cs:77-98` · Verified against game code

`CreateRemotePlayer` calls `player.Activate(false)` while the hobbit is still under an inactive parent, then reparents it. `CharacterBase.Activate` looks for `CharacterArt` with `GetComponentInChildren`, which finds nothing on an inactive hierarchy, so `ArtRoot` is null and `Player.Activate` skips its art-root adjustment. When the hobbit becomes active, `CharacterBase.OnEnable` sets the state back to `Awake`, so the character ends up not "Activated" even though the activation side effects (default appearance, day-transition listener) already ran.

**Fix:** reparent first (so `OnEnable` runs with `RemotePlayer` already attached), then call `Activate`.

### BUG-36 — Sender identity and authority are not enforced
`PhotonService.cs:283-293`, `Example/NetworkEventDispatcher.cs:137-141` · Confirmed

The "original sender" is read from the packet header and trusted (the code has a TODO). The local permission check before sending is commented out, so only receivers enforce `Authority`. Any modified client can attribute packets to another player.

### BUG-37 — Rooms are public and shared by every install
`PhotonService.cs:764-781`, `Plugin.cs:94-100` · Confirmed

Rooms are visible, unnamed (random), have no password, and are joined at random. The Photon AppId is compiled in, so every user of the mod in a region shares one room pool and one concurrent-user allowance.

---

## Low

### BUG-27 — `RemotePlayer.SetPlayer` ignores its own lookup
`RemotePlayer.cs:25-43` · Confirmed. The fallback lookup assigns the field, but the next `if` tests the parameter, so the object is named after the `userID`.

### BUG-28 — Null dereference in `RoomManager`
`Example/RoomManager/RoomManager.cs:40-45`, `:51-57` · Confirmed. `CurrentRoom.Name` on `Left` and `Room.Name` on property change assume a room exists.

### BUG-29 — Ping traffic grows with the square of player count
`PhotonService.cs:309-331`, `:1216-1238` · Confirmed. Every client raises a `PING` event to `ReceiverGroup.All` each second, then writes a custom property that Photon broadcasts again. The inline comment says "only send to others, not myself", which is neither what the code does nor what it needs.

### BUG-32 — Wrong `__instance` type in quit patch
`Patches/LorebookOptionsQuit_Patches.cs:13-16` · Confirmed. Patches on `TotsGameStates` declare `SaveGameManager __instance`. Unused, so harmless today.

### BUG-33 — Stale metadata, paths and version numbers
- `README.md`, `README.txt`, `TOTS_Multiplayer/README.md`, `CHANGELOG.md`, `manifest.json` describe other projects.
- `Plugin.PLUGIN_VERSION` is `0.1.0`; the csproj says `0.1.2`. csproj `<Description>` is from another mod.
- `Photon3Unity3D` HintPaths in `RealtimeService.csproj` and `TOTS_Multiplayer.csproj` point at missing folders.
- `Example/PlayerManager/PlayerManager.cs:23` calls `DontDestroyOnLoad` on a non-root object.
- `BepInExPath` duplicates `TOTSPath`.

### BUG-40 — No `BepInDependency` on ModdingTools
`Plugin.cs:19-21` · Confirmed

The plugin uses ModdingTools types (`ModdedSaveManager`) but declares no `[BepInDependency("TOTS.ModdingTools")]`. BepInEx therefore does not guarantee load order, and a missing ModdingTools shows up as a type-load exception from a patch instead of a clear "missing dependency" message.

**Fix:** add `[BepInDependency("TOTS.ModdingTools")]` to `Plugin`.

### BUG-39 — Save-exception finalizer can never fire
`Patches/SaveGameManager_Patches.cs:100-110` · Verified against game code

The finalizer on `SystemInfo.ReadStreamData` is meant to log exceptions from save systems. The game catches and discards those exceptions one level down, inside `InternalRead` and `InternalReadEmpty` (and likewise in `Write`, `PreRead`, `PostRead`, …), so nothing ever reaches `ReadStreamData`. Failures in `NetworkPlayerSaveDataManager.ReadSaveGame` and `WriteSaveGame` are therefore silent.

**Fix:** wrap this mod's own `ISaveGameSystem` methods in try/catch that logs and rethrows; for game systems, patch the inner methods with a transpiler or log from prefixes around the specific system calls.

### BUG-34 — Log spam
`Patches/SaveGameManager_Patches.cs:34-40` logs on every `LoadOperation.Update`; `PlayerManager_Patches.cs:62-66` dumps IL; `Plugin.cs:64-67` logs a stack trace per player change; breadcrumb logs throughout `SaveData/` and `Bot/`.
