# Remote players (in-world hobbits)

**Status:** a remote hobbit is created for each other player in the room and removed when they leave, when we leave the room, or when the world unloads. It follows its owner's position and facing (G-05); it does not animate (G-07) and has the prefab's default look (G-08). Seen in game (`TEST-RUNS.md`): a hobbit with the default look appearing for a bot that joined (2026-11-15), and removed when the bot left and when we left the room (2026-11-19); on a real client, a hobbit for the host, and on the host one for the client (2026-11-19, two instances); each hobbit following its owner's walks 0.375 s behind and ending where its owner stopped, and a warp shown at once (2026-11-19, G-05); on the host a remote hobbit loads the areas around it and on a client it does not, and a hobbit removed far away no longer leaves its areas loaded (2026-11-19, G-06). Removal on world unload is untested.

## Key files

- `TOTS_Multiplayer/RemotePlayer.cs`
- `TOTS_Multiplayer/RemoteHobbitMotion.cs` — plays the owner's movement packets back.
- `TOTS_Multiplayer/RemoteHobbitStreaming.cs` — whether the hobbit loads areas around it, and taking it out of the streaming zones when it goes.
- `TOTS_Multiplayer/Patches/BarkTrigger_Patches.cs`, `QuestPlaceHolderCanvasFade_Patches.cs` — a remote hobbit is not "the real player" for barks and quest signs.
- `TOTS_Multiplayer/Example/Services/HobbitMovementService.cs` — sends the local hobbit, relays (host), hands packets to remote hobbits.
- `TOTS_Multiplayer/Example/NetworkEvents/HobbitMoveNetworkEvent.cs` — the packet.
- `TOTS_Multiplayer/Patches/PlayerMovement_Patches.cs` — tells the service when the local hobbit warps.
- `TOTS_Multiplayer/SaveData/NetworkPlayerSaveDataManager.cs` — `CreateLocalPlayer`, `CreateRemotePlayer`.
- `TOTS_Multiplayer/Patches/Player_Patches.cs`
- `TOTS_Multiplayer/Patches/UniStormSystem_Patches.cs` — keeps the game's weather on the local hobbit.

## How it works

`CreateRemotePlayer(userID, networkPlayer)`:

1. Gets the spawn location from the game's `PlayerManager`.
2. Creates an **inactive** temporary parent and instantiates `PlayerManager.m_PlayerPrefab` under it, so `Awake` is deferred.
3. Adds a `RemotePlayer` component and calls `SetPlayer`, which names the object after the network player (looked up by user ID when not passed in; the user ID itself if they are unknown), disables `PlayerCamera`, `PlayerMovement` and the `NavMeshAgent` (see Movement), adds `RemoteHobbitMotion`, and logs the hobbit's components in one line (`RemotePlayer <name>: Components: …`; with trace logging, every behaviour on its children too).
4. Reparents the hobbit under `RealtimeManager`, which wakes it up (`Awake`, then `OnEnable`, where `CharacterBase` finds its art and sets its state to `Awake`), then calls `player.Activate(false)` and destroys the temporary parent. The order matters: activated while still inactive, the hobbit finds no art and its `Activated` state is wiped by `OnEnable`.

`RemotePlayer` is a marker component. Patches test for it:

- `Player.Awake` prefix — skips the original for remote hobbits.
- `NPCPerformanceManager.OnCharacterActivationEvent` prefix — ignores remote hobbits.

`CreateLocalPlayer(playerData)` simply calls the game's `InitializePlayer` and `SetPlayerName`.

### Movement (G-05)

Each player owns their hobbit and is the only one who says where it is.

**Sending** (`HobbitMovementService.LateUpdate`, the game's own service only; a test bot walks a path of its own instead, `11-bots.md`): every frame it reads the local hobbit's root transform (`PlayerManager.TryGetActivePlayer`; position, and yaw from `eulerAngles.y`) and its speed this frame (the step since last frame over `Time.deltaTime`). A step over max(3 m, 15 m/s × the frame) is a warp, and so is a call to `PlayerMovement.MoveAgent` (every `WarpToDestination`: the game's teleports, quests, cooking, the bed, the harness's `player_warp`) or `PlayerMovement.WarpImmediately` (character customisation), reported by `PlayerMovement_Patches`: each adds one to a warp count. It sends a `HobbitMoveNetworkEvent` (layout version, warp count, its own clock `Time.realtimeSinceStartupAsDouble`, position, yaw, velocity, and an animation block, empty until G-07: 39 bytes, 48 with the packet header) 10 times a second while anything changed in the last 0.5 s (so a stop gets through several times), once a second while the hobbit stands still, and at once after a warp. It keeps the beat (the next one is due 0.1 s after the last was due), so a 60 fps game sends 10, not 8 or 9. The rate, the warp count and the send are `SendIfDue`, which a test bot's service calls too. Only once synced and with someone else in the room: a client sends to the host, the host to everyone else. The packet is unreliable and unsequenced (`IRealtimeLayer.SendUnreliablePacket`, `SequencedType.None`): a lost one is replaced by the next.

**Relaying:** the host hands a client's packet to every other player except its owner, with the owner as the original sender. The transports honour the original sender only on packets from the host, so nobody but a hobbit's owner (or the trusted host) can move it.

**Receiving:** a joiner drops movement packets until its world has loaded instead of parking them (`ANetworkService.KeepUntilSynced`); the first packet after the load places each hobbit, at most a second later. A packet is handed to its owner's hobbit (looked up by user ID through `NetworkPlayerSaveDataManager.TryGetRemoteHobbit`), and `RemoteHobbitMotion` plays the packets back:

- It keeps the packets in order of the owner's clock (one older than the newest is dropped as `late`).
- It turns the owner's clock into its own with the smallest (arrival − owner's clock) of the last 2 s, the quickest packet's delay, and follows changes in it by at most a tenth of a second per second (a jump of over 0.5 s is taken at once). The two clocks never need to agree.
- It shows the moment 0.15 s (`InterpolationDelay`) behind the newest it could show, between the two packets around it (position lerped, yaw by `LerpAngle`). Past the newest it carries the hobbit on at that packet's velocity for at most 0.2 s, then waits.
- A new warp count empties the buffer and puts the hobbit at the new place at once.

What a viewer sees is the owner one network delay plus 0.15 s ago: 0.375 s on Photon US East with a 210 ms ping (2026-11-19).

**Not fighting the game's movement:** the hobbit's root carries `PlayerMovement` and a `NavMeshAgent`. `PlayerMovement.ScriptUpdate` puts the root where the agent is every frame (`DirectMove`: `transform.position = m_NavAgent.nextPosition`), and an enabled agent keeps the transform on its own position. `RemotePlayer.SetPlayer` switches both off while the hobbit is still inactive, so neither ever starts: `PlayerMovement.OnEnable` never registers it with the `ScriptsUpdater`, its `Start` never runs, and the agent is never placed on the NavMesh. `RemoteHobbitMotion` then sets the root transform (`SetPositionAndRotation`, yaw only) in `LateUpdate`; the art (`ArtRoot`, a child at local zero) follows. Consequences, for G-07's audit: NPCs do not avoid a remote hobbit (no agent), `CharacterAnimator` reads a velocity of zero from the idle `PlayerMovement` (no walk animation; the hobbit stands in a tilted pose), and the root's kinematic `Rigidbody` and its colliders still exist (whether the local hobbit bumps into a remote one has not been tried).

**For G-07:** the packet's animation block (`HobbitMoveNetworkEvent.Animation`, up to 255 bytes, length-prefixed so a newer sender does not break an older receiver) reaches `RemoteHobbitMotion.LatestAnimation`. The velocity is in the packet too (`LatestVelocity`); the move mode (normal, strafe, skip) is not.

**Streaming (G-06): the host loads the areas around every remote hobbit, a client loads none.** The game streams around any collider whose `GameCollider.StreamingAgent` is set: each `StreamingTrigger` counts such colliders in `OnTriggerEnter` / `OnTriggerExit` and keeps its `StreamingZone`'s scenes loaded while the count is above zero. The player prefab's `PlayerCollider` has an agent, so a remote hobbit streams like the local one. `RemotePlayer.SetPlayer` adds `RemoteHobbitStreaming` to the hobbit's `PlayerCollider` object while the hobbit is still inactive, and there decides: on the host the agent stays (unless `Debug` / `Host Streams For Remote Hobbits` is off), so the host has every area a player stands in loaded and decides for it; on a client `PlayerCollider.m_StreamingAgent` is set to null, so other players' surroundings cost the client nothing. Why, and the numbers: `14-authority-and-areas.md`. The decision is logged (`RemotePlayer <name>: streams areas (this game hosts)` / `streams no areas`) and shown in `multiplayer_status` (`remoteHobbits[].streaming`).

**A hobbit leaving the streaming zones as it goes (BUG-57):** Unity sends no `OnTriggerExit` for a collider that is destroyed or switched off, so a remote hobbit removed while inside streaming zones left them counted, and their scenes loaded, for good: three test bots removed in far corners left A with 12 extra tiles (seen 2026-11-19). `RemoteHobbitStreaming` hears the same trigger enters and exits as the triggers (it sits on the same collider object) and keeps the set of `StreamingTrigger`s it is inside; in its `OnDisable` (destroy or deactivate) it lowers each one's `m_TriggerCount` by one, as the trigger's own exit would, if the trigger is still enabled and still touching the hobbit (`Physics.ComputePenetration`; bounds for a concave mesh), and logs `Remote hobbit <name>: left N streaming zone(s) as it went`. A hobbit standing in one spot is inside about 12 to 14 triggers.

**Barks and quest signs:** the game's test for "the real player walked in here" is a collider with a `Player` and a streaming agent (`BarkTrigger.IsActualPlayer`, inlined in `QuestPlaceHolderCanvasFade.OnTriggerEnter` / `Exit`). On the host a remote hobbit passes it, so it would register an area's barks, and fade in quest placeholder signs, where the host's player is not. `BarkTrigger_Patches` and `QuestPlaceHolderCanvasFade_Patches` leave remote hobbits out (both on entry and exit, so the counts stay balanced). Compiled; not seen in game (nothing in the harness shows registered barks). `ChickenProximityTrigger` still counts any hobbit (G-07's audit).

**Finding a remote hobbit on screen:** `multiplayer_test_remote_hobbit` (`13-control-tools.md`) gives `mainCamera.viewport` for each remote hobbit. With the default look (red hair, a brown dress) a remote hobbit is easy to take for a villager; that cost most of an hour in G-05.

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

- **Animation.** The movement packet has room for it (above), but nothing fills it (G-07).
- **Appearance.** The remote hobbit uses the prefab default (red hair, a brown dress); character customisation is not transferred (BUG-44, G-08).
- **Interaction.** The prefab still carries input, camera, movement and hand components built for the local player. `SetPlayer` disables `PlayerCamera` and logs every component on the prefab to help find what else needs disabling.

## Known issues

- `RemotePlayer` is declared in the global namespace.
