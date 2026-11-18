# Remote players (in-world hobbits)

**Status:** a remote hobbit is created for each other player in the room and removed when they leave, when we leave the room, or when the world unloads; it does not move or animate. Seen in game (`TEST-RUNS.md`): a hobbit with the default look appearing for a bot that joined (2026-11-15), and removed when the bot left and when we left the room (2026-11-19); on a real client, a hobbit for the host, and on the host one for the client (2026-11-19, two instances). Removal on world unload is untested.

## Key files

- `TOTS_Multiplayer/RemotePlayer.cs`
- `TOTS_Multiplayer/SaveData/NetworkPlayerSaveDataManager.cs` — `CreateLocalPlayer`, `CreateRemotePlayer`.
- `TOTS_Multiplayer/Patches/Player_Patches.cs`
- `TOTS_Multiplayer/Patches/UniStormSystem_Patches.cs` — keeps the game's weather on the local hobbit.

## How it works

`CreateRemotePlayer(userID, networkPlayer)`:

1. Gets the spawn location from the game's `PlayerManager`.
2. Creates an **inactive** temporary parent and instantiates `PlayerManager.m_PlayerPrefab` under it, so `Awake` is deferred.
3. Adds a `RemotePlayer` component and calls `SetPlayer`, which names the object after the network player (looked up by user ID when not passed in; the user ID itself if they are unknown) and disables `PlayerCamera`.
4. Reparents the hobbit under `RealtimeManager`, which wakes it up (`Awake`, then `OnEnable`, where `CharacterBase` finds its art and sets its state to `Awake`), then calls `player.Activate(false)` and destroys the temporary parent. The order matters: activated while still inactive, the hobbit finds no art and its `Activated` state is wiped by `OnEnable`.

`RemotePlayer` is a marker component. Patches test for it:

- `Player.Awake` prefix — skips the original for remote hobbits.
- `NPCPerformanceManager.OnCharacterActivationEvent` prefix — ignores remote hobbits.

`CreateLocalPlayer(playerData)` simply calls the game's `InitializePlayer` and `SetPlayerName`.

### The weather follows the local hobbit

UniStorm (`Decompiled/Assembly-CSharp-firstpass/UniStorm/UniStormSystem.cs`), the game's sky and weather, is created when each world starts and follows one "player" transform, which it finds by tag (or name) and under which it parents its `UniStorm Sounds` and `UniStorm Effects` objects. A remote hobbit is the same prefab, so UniStorm can pick it: on a client loading the host's world it picked the host's hobbit's tagged child, `Collider` (seen 2026-11-19). The weather then centred on the other hobbit, and when that hobbit was destroyed UniStorm threw every frame (BUG-56). `UniStormSystem_Patches` moves UniStorm, and the two objects it parented, to the same child of the local hobbit (or the hobbit itself) at three points: a prefix on `UniStormSystem.InitializeUniStorm`, a postfix on `PlayerManager.RegisterPlayer` (the local hobbit arriving after UniStorm chose), and `DestroyRemoteHobbit` just before a remote hobbit is destroyed. Each logs `UniStorm followed '…' of remote hobbit '…'. Moving it to '…' of the local hobbit.` when it acts. The game's cutscene track `UnistormCameraPlayableBehaviour` also swaps `PlayerTransform` for a while and puts back what it found; that has not been looked at with remote hobbits.

The remote hobbit keeps the player's tag, so any other game code that finds "the player" by tag could pick it too (G-07's component audit).

### Lifecycle

The rule (`NetworkPlayerSaveDataManager.Network.cs`): while a world is loaded, every *other* player in the room has exactly one hobbit, and nobody else has one. `SyncRemotePlayersWithRoom` enforces it and is idempotent. It runs:

- at the end of every read of the save system (world load), which covers players who were already in the room;
- on every `PlayerStatusNetworkEvent` (someone joined or left);
- on every `PlayerListChangedNetworkEvent` (we joined a room, or disconnected);
- on `RoomStatusChangedNetworkEvent` `Left` (we left the room with the world still loaded, as `multiplayer_leave` does). Both transports forget the room before raising it, so nobody counts as in the room and every remote hobbit goes. Before 2026-11-19 nothing ran here and the hobbits stayed.

It does nothing until the save system has been read for the loaded world, so joins that happen in the main menu or during loading are picked up by that read. A hobbit is destroyed only if it carries the `RemotePlayer` component, so the game's own hobbit can never be removed this way. When the world unloads (`InventoryManager.OnDisable`), all remote hobbits are destroyed immediately, while the game's `PlayerManager` still exists for `Player.OnDestroy` to call.

### Why `Player.Awake` must be skipped (from the game source)

`TotS.Player` is a singleton by construction: `Awake` sets `Player.Instance` if it is null and otherwise **destroys its own GameObject**. A second hobbit cannot exist unless that check is bypassed. `CharacterBase.Awake` is empty, so skipping `Player.Awake` loses nothing else.

Other single-player assumptions to keep in mind:

- `PlayerManager.FindOrInstantiatePlayer` reuses `Player.Instance` if one exists, so the local hobbit must be created (or already exist) before any remote one could claim `Instance` — which the skipped `Awake` prevents anyway.
- `PlayerManager.ActivePlayer`, `PlayerManager.TryGetActivePlayer` and `Singleton<PlayerHandManager>` are used all over the game as "the player". Remote hobbits are invisible to that code, which is what we want, but it also means tools, held items and interactions cannot be shown for them through game systems.
- `Player.OnDestroy` calls `PlayerManager.DeregisterPlayer(this)`, which only acts if the hobbit is the active one. Destroying a remote hobbit is safe.
- `Player.Activate` also subscribes the hobbit's "use" animation events to `InputManager` triggers. Harmless while remote hobbits play no animations; something to cut when animation sync arrives.
- `Player.Activate(fromSave: false)` loads the default hobbit look via `PlayerHub.DynamicCharacterArt` (UMA). Appearance for a specific player is applied with `DynamicCharacterArt.SetColorJSON`, `SetDNAJSON`, `SetWardrobeJSON` and `SetPersonalityName` — the same four strings stored in `PlayerManager.PlayerData`, so those are what appearance sync needs to send.

## What is missing

- **Movement and animation.** No packet carries position, rotation or animation state.
- **Appearance.** The remote hobbit uses the prefab default; character customisation is not transferred.
- **Interaction.** The prefab still carries input, camera, movement and hand components built for the local player. `SetPlayer` disables `PlayerCamera` and logs every component on the prefab to help find what else needs disabling.

## Known issues

- `RemotePlayer` is declared in the global namespace.
