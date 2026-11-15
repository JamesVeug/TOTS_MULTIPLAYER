# World sync and save data

**Status:** the world transfer is written end to end but has never been run in game, and it still travels as one packet. Multi-player save data is unreliable (BUG-18 to BUG-22).

Two related pieces: sending the host's world to a joiner, and storing more than one player in a save.

## Key files

- `TOTS_Multiplayer/Example/Services/SaveGameManagerService/SaveGameManagerService.cs`, `SyncFile.cs`
- `TOTS_Multiplayer/SaveData/NetworkPlayerSaveDataManager.cs` (+ `.SaveLoad.cs`, `.Network.cs`)
- `TOTS_Multiplayer/SaveData/NetworkPlayerData.cs`
- `TOTS_Multiplayer/Patches/PlayerManager_Patches.cs`, `InventoryManager_Patches.cs`, `SaveGameManager_Patches.cs`

## The game's save pipeline (from `Decompiled/Assembly-CSharp/TotS/SaveGame/SaveGameManager.cs`)

Everything below depends on these rules:

- **Systems.** Each `ISaveGameSystem` registers with `SaveGameManager.AddSystem` under a string key; the manager keeps one `SystemInfo` slot per key, in registration order. Most game systems register in `OnEnable` and unregister in `OnDisable`.
- **Late registration replays the load.** If data has already been read, `AddSystem` immediately runs `PreRead` → `ReadSaveGame` (or `ReadEmptySaveGame` if the save had no block for that key) → `PostRead` on the new system.
- **File format.** Metadata (written by the `ISaveFile`), system count, then per system: key, byte length, `[int version][system data]`.
- **Save.** `SaveOperation`: pre-write all systems → write the stream and hand it to `ISaveFile.AsyncWrite` → post-write. Normally advanced one step per frame from `SaveGameManager.Update`.
- **Load.** `LoadGame(file, reloadWorld)` clears cached system data, then `LoadOperation`: `ISaveFile.AsyncRead` → pre-read → read → post-read. The read step only happens for `ISaveFile.SaveVersion` 2–5. With `reloadWorld: false` the whole operation runs synchronously inside `LoadGame`; with `true` it is advanced per frame while `LoadWorld()` loads the scene.
- **Read order** is the order of the `SystemInfo` list, so a system registered later reads later.
- **Exceptions are swallowed.** Every call into a system (`PreRead`, `ReadSaveGame`, `ReadEmptySaveGame`, `PostRead`, `WriteSaveGame`, …) is wrapped in an empty `catch`. A system that throws while writing gets an empty block. Nothing is logged.
- **Player.** `PlayerManager.ReadSaveGame` replaces `m_PlayerData` with a new object, then calls `InitializePlayer` and `SetPlayerName`. `PostReadSaveGame` applies appearance and unlocks. It always writes version 2.
- **ModdingTools.** `ModdedSaveManager.AddCustomSaveSystem` forwards to `AddSystem` and remembers the system, re-adding all remembered systems whenever `AudioManager.EnableSFX` runs. In the game that happens once, at boot, at the end of `SystemManager`'s manager setup.

## 1. World transfer

`SaveGameManagerService` is an `ANetworkService` whose sync payload is the entire save.

The payload is `[uint save format version][save bytes]`.

**Host (`PrepareSyncPacketData` → `GetBytes`)** — waits until the game's `SaveGameManager` is idle, creates a `SyncFile` (an in-memory `SaveGameManager.ISaveFile`), starts a `SaveGameManager.SaveOperation` against it and installs it as the manager's `m_CurrentOperation`. The game then advances it one step per frame like any other save, and no other save or load can overlap it. When it is done the bytes in `file.results` are cached, and `GetSyncPacketData` writes them. Like every save, it ends with the game rotating old autosaves.

**Client (`SyncUsingPacketDataFromHost`)** — reads the host's save format version and refuses the world if it differs from the local game's (`SyncFile.GameSaveVersion`, read from the game's `kSaveGameVersion`, currently 5); then reads the remaining bytes into a `SyncFile` that reports that version (the game skips the read for any version outside 2–5) and makes the same two calls as the game's Load button: `SaveGameManager.Instance.LoadGame(file, reloadWorld: true)` and `TotsSystemGameStates.LoadWorld()`. An empty payload, or a save manager that is busy, is refused. `reloadWorld` has to be `true`: with `false` the game runs the load in a tight loop, and the streaming tasks it waits on only finish across frames.

The payload travels as a single `ServiceSync` Photon event.

## 2. Multi-player save data

The vanilla save holds one player. `NetworkPlayerSaveDataManager` is a custom `ISaveGameSystem` (key `NetworkPlayerSaveData`, version 1). There is one instance for the life of the plugin.

The game's `GameManager` and the managers it instantiates (`PlayerManager`, `InventoryManager`, …) are world-scoped: created on every world load and destroyed when the world unloads. A postfix on `InventoryManager.OnEnable` calls `NetworkPlayerSaveDataManager.Register()`, which creates the instance on first use and registers it — through ModdingTools' `ModdedSaveManager.AddCustomSaveSystem` the first time (ModdingTools keeps every system it is given, so it must get this one exactly once), and with `SaveGameManager.AddSystem` on later world loads. A postfix on `InventoryManager.OnDisable` calls `Unregister()`, so the system is registered only while a world's managers exist, like the game's own world systems. Because the instance outlives a world, each read starts by clearing `AllPlayerData`.

It stores:

- **No household inventories.** `Tools`, `Storage`, `ChickenTrough`, `Mailbox`, `Pantry`, `Quest` and `Recipes` belong to the game's `InventoryManager`, which saves and loads them itself. The block still starts with a shared-inventory count for layout compatibility; it is always written as 0, and a copy found in an older block is stepped over, never applied. The class holds no reference to any vanilla `Inventory`.
- **`AllPlayerData`** — one `NetworkPlayerData` per Photon `UserID`: the game's own `PlayerManager` save blob, currency, and personal inventories (`Backpack`, `Wardrobe`, `Gardening`, `SeedBag`).

### Taking over player creation

`PlayerManager_Patches` transpiles the game's `PlayerManager.ReadSaveGame` to return right after `ReadVersionVx`, before `InitializePlayer`. Player creation then belongs to `NetworkPlayerSaveDataManager`:

- **`ReadSaveGame`** (save already has multiplayer data) — for each stored player: local `UserID` → `CreateLocalPlayer`; otherwise → `CreateRemotePlayer`.
- **`ReadEmptySaveGame`** (vanilla save, first time in multiplayer) — creates data for the local player, and creates the local hobbit from `PlayerManager.m_PlayerData` if none is active. It does not touch the game's inventories.
- **`OnNetworkPlayerEvent`** — when a player joins who has no stored data, creates data and a hobbit for them.

`NetworkPlayerData.WriteSaveGame` / `ReadSaveGame` reuse the game's `PlayerManager` serializer by temporarily swapping `m_ActivePlayer` / `m_PlayerData`. On read, the `PlayerData` object the game creates is kept on the `NetworkPlayerData` (with its `PlayerName`) and the game's own `m_PlayerData` is restored in a `finally`.

### Diagnostics patches

`SaveGameManager_Patches` logs each stage of `LoadOperation`, catches exceptions from `SystemInfo.ReadStreamData`, and wraps `PostReadSaveGame` in a try/catch.

## Known issues

Most of these were checked against the decompiled game source. The per-player save data is still unreliable (BUG-20): **back up saves before testing with the mod.**

- BUG-20 — data for a newly joined player is incomplete; saving then throws and leaves `PlayerManager.m_ActivePlayer` null.
- BUG-21 — `PostReadSaveGame` runs twice per system.
- BUG-22 — the transpiler only intercepts version-2 player data.
- BUG-39 — the exception-logging finalizer never fires, so the failures above are silent.

## Open design questions

- A whole save in one Photon event will hit message-size limits; chunking or compression is needed. See `ALTERNATIVES.md` §2.
- A save snapshot only gets a joiner to the host's state at one moment. Nothing replicates changes afterwards.
- Who saves? Today every client would write its own copy of everything.
