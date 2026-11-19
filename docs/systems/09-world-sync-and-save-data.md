# World sync and save data

**Status:** the world transfer works end to end, compressed and in pieces (G-03). Seen in game (`TEST-RUNS.md`): the host serialising a real save (484,882 bytes) and sending it, and the save system registering and making the local player on a save without mod data. A client (a second game instance) received a 484,854-byte world and loaded it on 2026-11-19, and its save system made a hobbit for the host. The same day (G-02) the snapshot moved into the save's write step and the client's replay waits for the load to finish; seen working with chat sent across the join. Then (G-03) the snapshot travelled deflated and in 16 KB pieces: the largest save on the machine (583,764 bytes of snapshot, 83,111 sent) reached the client 1.2 s after it asked, and a lost or late piece failed the join without loading anything. Not seen: a save with the mod's data being written to disk and read back. Player user IDs are stable (G-01), but multi-player save data still drops a player who is not in the room when the host saves (BUG-55), so it does not persist a player across sessions yet. Item IDs per player (G-09, section 3) were seen working on 2026-11-19: each game makes new item IDs in a range of its own, and a save and its reload on both games held no ID twice.

Three related pieces: sending the host's world to a joiner, storing more than one player in a save, and keeping item IDs apart.

## Key files

- `TOTS_Multiplayer/Example/Services/SaveGameManagerService/SaveGameManagerService.cs`, `SyncFile.cs`
- `TOTS_Multiplayer/Example/Services/SnapshotTransfer.cs`, `Example/NetworkEvents/SnapshotChunkNetworkEvent.cs` — how the snapshot travels
- `TOTS_Multiplayer/SaveData/NetworkPlayerSaveDataManager.cs` (+ `.SaveLoad.cs`, `.Network.cs`)
- `TOTS_Multiplayer/SaveData/NetworkPlayerData.cs`
- `TOTS_Multiplayer/Patches/PlayerManager_Patches.cs`, `InventoryManager_Patches.cs`, `SaveGameManager_Patches.cs`
- `TOTS_Multiplayer/ItemIdRanges.cs`, `Patches/ItemManager_Patches.cs`, `Example/Services/ItemIdService.cs` — item IDs per player (section 3)
- `TOTS_Multiplayer/SaveData/SaveFileReader.cs` — reads one save system's block from a save file on disk (a joiner's look, the item ID check)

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

**Host (`SnapshotWorld`)** — waits (up to 120 seconds) until a world is loaded (`TotsSystemGameStates.Current` is `InWorld`) and the game's `SaveGameManager` is idle, creates a `SyncFile` (an in-memory `SaveGameManager.ISaveFile`), starts a `SaveGameManager.SaveOperation` against it and installs it as the manager's `m_CurrentOperation`. The game then advances it one step per frame like any other save (up to 60 seconds), and no other save or load can overlap it. The operation's write step writes every system and then calls `SyncFile.AsyncWrite` in the same call; `SyncFile.Written` hands the bytes to the service, which keeps them for `GetSyncPacketData` and runs the join handshake's capture of every service right there (`06-network-services.md`, Join handshake). That call is the snapshot instant. If the world cannot be saved the capture still runs, afterwards, with an empty world, which the client refuses. Nothing is written to disk (seen 2026-11-19: no save file appeared).

**Client (`SyncUsingPacketDataFromHost`)** — reads the host's save format version and refuses the world if it differs from the local game's (`SyncFile.GameSaveVersion`, read from the game's `kSaveGameVersion`, currently 5); then reads the remaining bytes into a `SyncFile` that reports that version (the game skips the read for any version outside 2–5) and makes the same two calls as the game's Load button: `SaveGameManager.Instance.LoadGame(file, reloadWorld: true)` and `TotsSystemGameStates.LoadWorld()`. An empty payload, or a save manager that is busy, is refused. `reloadWorld` has to be `true`: with `false` the game runs the load in a tight loop, and the streaming tasks it waits on only finish across frames.

**Client, after the load (`WaitForWorldLoaded`)** — the join handshake replays the packets it parked only once the world has loaded: when the game raises `LoadingWorldCompletedEvent` (`LoadingWorldGameState.LoadComplete`, after `IsEverythingLoaded`: streaming and the save manager idle, nothing holding the loading screen). As a fallback for a reload without the loading screen, the load also counts as done once the save manager is free and the game is `InWorld`; from the main menu that cannot hold early, because the game is in its `Loading` state until the event. A join from inside a world (`multiplayer_join {force}`) raised the event too on 2026-11-19.

**Travelling.** The world is one part of the join snapshot, which travels as a whole (`06-network-services.md`, Join handshake, and `SnapshotTransfer`):

- The host packs every service's sync packet into one block (`[count][(length, packet)…]`), deflates it (`DeflateStream`, optimal; the game's Mono has the native zlib in `MonoPosixHelper.dll`), and cuts it into pieces of at most 16 KB. A save compresses to about a seventh: 583,764 bytes to 83,111 (6 pieces) on 2026-11-19, in 9-18 ms. If deflating does not make it smaller it is sent as it is.
- Each piece is a `SnapshotChunk` packet (`OnlyHost`, not sequenced) sent straight to the joiner, one a frame. Every piece repeats the transfer's description: transfer ID, index, count, packed and raw length, whether it is compressed, the raw block's SHA-256.
- The joiner (`SyncPacketService`) collects them in order (`SnapshotTransfer.Receiver`) and logs each with its progress (`Snapshot piece 3/6: 49,152 of 83,111 bytes (59%)`; `multiplayer_status` `sync.transfer`). Only when the last piece is in does it inflate the block, check its length and hash, and hand each service its part, the world last. A piece from another transfer, a gap (both transports deliver a peer's packets reliably and in order, so a gap is a loss), a piece that does not come within 15 s of the one before, or a block that fails a check fails the join before any part is applied: the client leaves the room and loads nothing.
- On Steam the pieces are ordinary game packets; the layer's own splitting of frames over 256 KB never touches them.

## 2. Multi-player save data

The vanilla save holds one player. `NetworkPlayerSaveDataManager` is a custom `ISaveGameSystem` (key `NetworkPlayerSaveData`, version 2 since G-14; version 1 is still read). There is one instance for the life of the plugin.

The game's `GameManager` and the managers it instantiates (`PlayerManager`, `InventoryManager`, …) are world-scoped: created on every world load and destroyed when the world unloads. A postfix on `InventoryManager.OnEnable` calls `NetworkPlayerSaveDataManager.Register()`, which creates the instance on first use and registers it — through ModdingTools' `ModdedSaveManager.AddCustomSaveSystem` the first time (ModdingTools keeps every system it is given, so it must get this one exactly once), and with `SaveGameManager.AddSystem` on later world loads. A postfix on `InventoryManager.OnDisable` calls `Unregister()`, so the system is registered only while a world's managers exist, like the game's own world systems. Because the instance outlives a world, each read starts by clearing `AllPlayerData`.

It stores:

- **No household inventories.** `Tools`, `Storage`, `ChickenTrough`, `Mailbox`, `Pantry`, `Quest` and `Recipes` belong to the game's `InventoryManager`, which saves and loads them itself. The block still starts with a shared-inventory count for layout compatibility; it is always written as 0, and a copy found in an older block is stepped over, never applied. The class holds no reference to any vanilla `Inventory`.
- **`AllPlayerData`** — one `NetworkPlayerData` per `UserID` (the install's `Player Id` on Photon, the Steam ID on Steam): the game's own `PlayerManager` save blob, and the player's own inventories and money (`Inventory`, a `PlayerInventory`: coins and the item IDs of `Backpack`, `Wardrobe`, `Gardening`, `SeedBag`) with `HasInventory`. On the host each client's is the mirror of their game (section 4); the host's own record never has one (its inventories are the game's). Record layout: `[UserID][PlayerManager version][PlayerManager block][coins][4 × (inventory ID, the game's Inventory layout)][has inventory: bool]`; version 1 had no flag, and its inventories were always empty.

### Taking over player creation

`PlayerManager_Patches` transpiles the game's `PlayerManager.ReadSaveGame` to return right after `ReadVersionVx`, before `InitializePlayer`. In the game's IL all three switch branches (case 1, case 2, default) meet at the instruction after `call ReadVersionV2`; the transpiler inserts its call-and-return there and moves that instruction's labels onto the inserted call, so every branch takes the early return. If it cannot find the `ReadVersion` calls it leaves the method unpatched, and the game creates its own player as usual. Player creation then belongs to `NetworkPlayerSaveDataManager`:

- **`ReadSaveGame`** (save already has multiplayer data) — for each stored player: local `UserID` → `CreateLocalPlayer` from the stored data; a player who is in the room now → `CreateRemotePlayer`; anyone else gets no hobbit and their record is dropped.
- **`ReadEmptySaveGame`** (vanilla save or new game) — only the local player.
- Both end in **`EnsureLocalPlayer`**: if the game still has no active player, it is created from the game's own `PlayerManager.m_PlayerData`, and when the client is in a room the local hobbit is recorded in `AllPlayerData` with its `Player`, `PlayerData` and `PlayerName`. This holds even if the block cannot be read. A load must never end without a local hobbit, whether the save has no record for this user or the game is offline.
- Both then call **`SyncRemotePlayersWithRoom`**, which also runs on every player join, leave and list change: it removes the hobbit of anyone who is not in the room (and drops their record, unless it holds their inventory: that stays while the world is loaded, for their next join, G-14) and creates a record and hobbit for everyone who is (see `10-remote-players.md`).
- **`PostReadSaveGame`** (every save system has read, the `ItemManager` among them): on a client in a room, `ApplyOwnInventory` replaces the game's backpack, wardrobe, gardening, seed bag and coins, which the host's save gave it, with the player's own (section 4).

### Writing

`WriteSaveGame` writes one record per player **that has a hobbit in the world**. Each record is serialized into its own buffer first, so a player that fails to write is left out rather than corrupting or emptying the block. `NetworkPlayerData.WriteSaveGame` makes the hobbit stand in as `PlayerManager.m_ActivePlayer` while the game's writer runs and restores the real one in a `finally`.

Records of players who are not present are **not** carried forward (BUG-55); since G-14 the host keeps them in memory while the world is loaded, so a leave and rejoin keeps the player's inventory, but a save written while they are away loses it. This was deliberate while the Photon `UserID` changed with every connection, when such a record could never be matched to a returning player; user IDs are stable now (G-01, 2026-11-19), so a returning player should find their record, and keeping absent players' records is G-21's work. A record can only be rewritten through a hobbit today (the game's `PlayerManager` writer serializes a `Player`), so keeping one without a hobbit means carrying its bytes forward as read.

`NetworkPlayerData.WriteSaveGame` / `ReadSaveGame` reuse the game's `PlayerManager` serializer by temporarily swapping `m_ActivePlayer` / `m_PlayerData`. On read, the `PlayerData` object the game creates is kept on the `NetworkPlayerData` (with its `PlayerName`) and the game's own `m_PlayerData` is restored in a `finally`.

### Diagnostics patches

`SaveGameManager_Patches` logs each stage of `LoadOperation` (only with `Debug` / `Trace Logging` on) and replaces `SystemInfo.PostRead` with a version that logs an exception from `PostReadSaveGame` instead of swallowing it (the prefix makes the call itself and skips the original).

Because the game swallows every exception a save system throws:

- `NetworkPlayerSaveDataManager.WriteSaveGame`, `ReadSaveGame` and `ReadEmptySaveGame` log whatever they throw and then rethrow it, so the game's own clean-up still happens. This is always on.
- `SaveExceptionLogging_Patches` covers the game's systems. It transpiles `SystemInfo.PreWrite`, `Write`, `PostWrite`, `PreRead`, `MigrateData`, `InternalRead` and `InternalReadEmpty`: the `pop` that begins each empty `catch` becomes a call that logs the exception. It rewrites the game's save code, so it is applied only when `Debug` / `Trace Logging` is on.

## 3. Item IDs per player (G-09)

**The game's counter** (`Decompiled/.../TotS/Items/ItemManager.cs`): every item instance has an `ItemID`, a `ulong` from one counter, `ItemManager.m_NextItemId`, through the private `NextItemId()`. Every way an item is made goes through it: `CreateItem` (a pick, a catch, a purchase, a meal, a reward, `debug_give`, the game's debug panel) and `CreateItemAndAttach` (a scene's initial items, made by `StreamingScene.ProcessInitialItem` when a scene loads with no buffer, and `CreateItemInstance.Awake`). A save does not store the counter: `ReadSaveGame` sets it to the highest ID in the save's `ItemManager` block plus one (`ReadEmptySaveGame`, a new game, leaves it where it is). So after a join both games would go on from the same number, and the first item each made would get the same ID.

**The ranges:** `ID = slot × 2^32 + number` (`ItemIdRanges`). Slot 0 is the host's, and the range every game without this mod uses (the save used in G-09's run holds IDs 0 to 1972); a game playing offline uses it too. The highest slot is 2^21 − 1, so every ID stays below 2^53 and reads exactly in JSON.

- **The host gives each joiner a slot** (`ItemIdService`, no packets): when it takes the snapshot for a join it gives every player in the room who has none the next free slot (1, 2, …), keyed by user ID for as long as it hosts that room. A player who leaves and comes back gets the same slot; a slot is never given to two players in one room. The slot table is the service's part of the join snapshot, applied before the world. A joiner whose table gives it no slot fails the join: its items would get the host's IDs. A test bot takes a slot like anyone (`SimulatedItemIdService`) and leaves the game's counter alone.
- **Each game moves the counter into its own range** (`ItemManager_Patches`, a postfix on `ItemManager`'s `ReadSaveGame` and `ReadEmptySaveGame`): after the read the counter is one past the highest ID of this game's range among the world's items, and never back within the range from where it already was. A client in a room uses the slot the host gave it; anyone else slot 0. Hosting from inside a world moves the counter to slot 0 at once. A player who leaves the room goes on in their slot until the next world is read. `NextItemId` itself is not patched: it is small enough for the runtime to inline, which a Harmony patch would not survive.
- **Which range an item lands in:** that of the game that makes it, whatever made it. The initial items of a scene a client loads for the first time (no buffer in the host's world) are made in the client's range, as the host's own first load of the same scene makes its own copies in slot 0. Until G-12 a client loads areas from its own copy of the world, so each game keeps its own; from G-12 a client loads the host's copy of an area (slot 0 items, or any slot the host already has), and only an owner in G-11's fallback makes a scene's first items, in its own range, which reach the host with the area's snapshot without clashing.
- **Why a counter from the world is enough:** a joiner's world is the host's, so its counter starts above every ID of its range that the host has, whoever had that slot before. IDs a client made that never reached the host (G-12 and G-14 send most of them now; a client's changes to household inventories still stay local) exist only in that client's game, which is replaced at the next join; such a number can be made again, like the game itself makes the number of a destroyed item again after a reload. No save holds both.

Seen on 2026-11-19 (`TEST-RUNS.md`): A's Carrot 1973, B's 4294967296 (slot 1 #0); the saves after it held each ID once; B kept slot 1 across a rejoin; a test bot got slot 2. The check: `multiplayer_item_ids` (`13-control-tools.md`).

## 4. Personal inventories and money (G-14)

**Whose:** the game's `Backpack`, `Wardrobe`, `Gardening` and `SeedBag`, and the coins (`InventoryManager.m_PlayerCurrency`), belong to each player (`PlayerInventory.Keys`). Every other inventory (`Storage`, `Pantry`, `Tools`, `Recipes`, `Quest`, `Mailbox`, `ChickenTrough`) is the household's, the host's world: a client has its copy from the host's save. Since G-15 a move between a player's own inventory and the household's (the storage screen) and the screen's trash are decided by the host (`16-world-actions.md`, Storage); other changes a client makes to them still stay local (cooking, purchases, rewards, decorating). Gardening (G-17) uses these as the game does: a seed comes out of the planter's own seed bag, a harvest goes into the harvester's own backpack and seed bag, made on the harvester's game (`16-world-actions.md`, Gardening).

**Authority:** each player acts on their own with the game's own code, in their own game (pick, sell, buy, `debug_give`, cook…); the host mirrors every client's, with the items' `ItemManager` records, as the copy its save writes. The host decides nothing here, and no other client sees another player's inventory.

**The mirror** (`PlayerInventoryService`, packet `PlayerInventory` 73, client to host only, unsequenced with a counter):

- A client polls its four inventories and coins 4 times a second and sends once nothing more has changed for 0.3 s (at most 1 s after the first change). Each message is the whole state by item ID, plus the `ItemManager` records (`AreaState.ItemRecord`: ID, type, `Item.WriteSaveGame` bytes) of the items the host may lack or that changed since the last one (all of them in the first after a join, `full`), plus the items the client destroyed since (a prefix on `ItemManager.DestroyItem` notes any that was in its last-sent state: sold, eaten, used up). Deflated when that is smaller (a new player's first one, 143 records: 11,193 bytes, 4,426 deflated). Every 15 s it also compares the records, for an item that changed in place.
- The host applies the records to its `ItemManager` (made with the client's IDs, in its range, G-09, so they never clash; updated if it has them), destroys its copy of each destroyed item unless something here still holds it (one of its inventories, another player's record, a loaded scene), and makes the state that player's record (`HasInventory`). It drops a message older than the last it applied, unless it is `full`. A client's items therefore live in the host's `ItemManager`, unattached, and its save writes them.

**A joiner's starting inventory (decided in G-14).** The host's world save, which the join snapshot carries, holds the joiner's record when the host has one (it keeps it while the world is loaded, and its save writes it for a player present at the time), and the items it names are in the same save's `ItemManager` block. After the read (`PostReadSaveGame`) the client's game:

- puts its record's inventory and coins into the game's own inventories (`PlayerInventory.ApplyToGame`, with the game's `Inventory.ReadSaveGame`), when the record holds one;
- otherwise empties the host's out of them, and once the world has loaded gives the **game's own new-game state** for these inventories (`PlayerInventoryService.GiveStartingInventory`): the items a new game puts into them (the forced initial inventories and the initial-inventory database, as `InventoryManager.AddNewGameInitialItems` does), the starting wardrobe (`CharacterCustomisationManager.SetStartingWardrobe`), and a new game's coins (the world's `InventoryManager` as the scene has it, before any save is read, captured on `OnEnable`: 200 on this install, plus any forced inventory's coins). The items are made in the joiner's game, in its ID range. Seen: 200 coins; Milk, Oats and 2 Rhubarb in the backpack; 139 wardrobe items; empty gardening and seed bag.

The host's own and an offline game's inventories are the game's own and are never touched. A player's look is not part of this (G-08: from their own save).

**Seen** (2026-11-19, `TEST-RUNS.md`): B, new to A's world, got the new-game state, and A's mirror had it 4 s later; B's `debug_give` 3 Carrots and `debug_money +100` reached A's mirror in one message; B's pick (G-13) and its sale of 2 Carrots followed (A destroyed its copies of the two); B quit and joined again and had its 360 coins and backpack back under the same IDs. `multiplayer_status` `inventories` shows every player's (`13-control-tools.md`).

**Moves to and from the household (G-15).** An item a client puts into the pantry or storage is the same item, under the same ID and record: the host takes the ID out of that player's record as it decides the move and puts the item into its own inventory, and the client's next message no longer lists it (a message sent before the answer that still lists it has it left out). An item taken out of the household enters the player's record at once and arrives with the next message. Seen: never an ID in two places through moves and races (`TEST-RUNS.md`, G-15).

**Gifts between players (G-16).** A gift moves items from one player's backpack to another's, decided by the host (`16-world-actions.md`, Gifts): the host moves the IDs between the two records (or its own backpack) as it decides, and the receiver's game puts the items into its backpack with the game's own code. The items keep their IDs and records; the giver's game keeps its copy of a given item's record, unattached, as the other games do after a storage move. Each client's inventory message (`PlayerInventory.Update`, format 2) also carries the last gift its game had applied and its backpack's capacity in stacks: the host lays the gifts a message does not show yet over it (a message sent before its game applied a gift neither doubles nor loses the items), and checks a gift's room against that capacity. A client giver's message also lists the items it holds out of its backpack for a gift not answered yet: they are still its own. Seen: both late-message cases, and never an ID in two places (`TEST-RUNS.md`, G-16).

**Not done:** a save written while a player is away loses their record (BUG-55, G-21); A saving and reloading with B's record in it is G-20's check; household inventories a client changes other than through the storage screen and decorate mode (G-18) (cooking, purchases, rewards) stay local; an item in a client's decorate-mode hand when the host saves is in no inventory in that save (BUG-62); the watering can's water stays each game's own on purpose (G-17: each player's can holds its own water, though the can is a Tools item); a client's wardrobe was not opened with the new-game wardrobe.

## Known issues

Most of these were checked against the decompiled game source. None of the save-data code has run in the game since these fixes: **back up saves before testing with the mod.**

- BUG-55 — a player who is not in the room when the host saves loses their record, so per-player data does not survive a session yet (G-21).
- A joining client's own hobbit took its look from the host's `Player` block (BUG-44, fixed in G-08): on a join `PlayerManager_Patches.WearJoinerLook` swaps the look in the game's `m_PlayerData` for the player's own, read from one of their saves, and dresses the hobbit when this mod makes it. The host keeps each player's look in their record (`NetworkPlayerData.PlayerData`). See `10-remote-players.md`, Appearance.

## Open design questions

- A save snapshot only gets a joiner to the host's state at one moment. The join handshake makes sure the packets after that moment are applied in order once the world has loaded, but no world change is sent as a packet yet.
- Who saves? Today every client would write its own copy of everything.
