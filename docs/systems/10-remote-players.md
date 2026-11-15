# Remote players (in-world hobbits)

**Status:** a remote hobbit can be instantiated; it does not move, animate or get cleaned up.

## Key files

- `TOTS_Multiplayer/RemotePlayer.cs`
- `TOTS_Multiplayer/SaveData/NetworkPlayerSaveDataManager.cs` — `CreateLocalPlayer`, `CreateRemotePlayer`.
- `TOTS_Multiplayer/Patches/Player_Patches.cs`

## How it works

`CreateRemotePlayer(userID, networkPlayer)`:

1. Gets the spawn location from the game's `PlayerManager`.
2. Creates an **inactive** temporary parent and instantiates `PlayerManager.m_PlayerPrefab` under it, so `Awake` is deferred.
3. Adds a `RemotePlayer` component and calls `SetPlayer`, which names the object and disables `PlayerCamera`.
4. Calls `player.Activate(false)`, reparents the hobbit under `RealtimeManager`, destroys the temporary parent.

`RemotePlayer` is a marker component. Patches test for it:

- `Player.Awake` prefix — skips the original for remote hobbits.
- `NPCPerformanceManager.OnCharacterActivationEvent` prefix — ignores remote hobbits.

`CreateLocalPlayer(playerData)` simply calls the game's `InitializePlayer` and `SetPlayerName`.

### Why `Player.Awake` must be skipped (from the game source)

`TotS.Player` is a singleton by construction: `Awake` sets `Player.Instance` if it is null and otherwise **destroys its own GameObject**. A second hobbit cannot exist unless that check is bypassed. `CharacterBase.Awake` is empty, so skipping `Player.Awake` loses nothing else.

Other single-player assumptions to keep in mind:

- `PlayerManager.FindOrInstantiatePlayer` reuses `Player.Instance` if one exists, so the local hobbit must be created (or already exist) before any remote one could claim `Instance` — which the skipped `Awake` prevents anyway.
- `PlayerManager.ActivePlayer`, `PlayerManager.TryGetActivePlayer` and `Singleton<PlayerHandManager>` are used all over the game as "the player". Remote hobbits are invisible to that code, which is what we want, but it also means tools, held items and interactions cannot be shown for them through game systems.
- `Player.OnDestroy` calls `PlayerManager.DeregisterPlayer(this)`, which only acts if the hobbit is the active one. Destroying a remote hobbit is safe.
- `Player.Activate(fromSave: false)` loads the default hobbit look via `PlayerHub.DynamicCharacterArt` (UMA). Appearance for a specific player is applied with `DynamicCharacterArt.SetColorJSON`, `SetDNAJSON`, `SetWardrobeJSON` and `SetPersonalityName` — the same four strings stored in `PlayerManager.PlayerData`, so those are what appearance sync needs to send.

## What is missing

- **Movement and animation.** No packet carries position, rotation or animation state.
- **Appearance.** The remote hobbit uses the prefab default; character customisation is not transferred.
- **Removal.** Nothing destroys a hobbit when its player leaves, and hobbits are parented under a persistent object so they survive world reloads.
- **Existing players.** A client joining a populated room gets no `Joined` events for players already present (BUG-35).
- **Interaction.** The prefab still carries input, camera, movement and hand components built for the local player. `SetPlayer` disables `PlayerCamera` and logs every component on the prefab to help find what else needs disabling.

## Known issues

- BUG-41 — the hobbit is activated while still inactive, so its art root is not set up and its state is reset on enable.
- BUG-27 — `SetPlayer` looks up the network player when none is passed but then tests the parameter, so the lookup result is never used for naming.
- BUG-35 — no cleanup on leave; no creation for pre-existing players.
- `RemotePlayer` is declared in the global namespace.
