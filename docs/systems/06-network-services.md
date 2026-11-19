# Network services

**Status:** chat and the join handshake work: seen in game with two instances on 2026-11-19 (`TEST-RUNS.md`, G-02), including chat sent across a join; since G-03 the snapshot travels compressed and in pieces, and a lost or late piece was seen failing the join cleanly. `Host` sequencing is the only kind used for world state; `Sender` packets have not been through a join yet, and nothing recovers a packet that never arrived. Hobbit movement (G-05) uses `None` packets, sent unreliably, and is dropped rather than parked during a join.

## Key files

- `TOTS_Multiplayer/Example/Services/ANetworkService.cs` — base class.
- `.../Services/HostPacketService.cs` — kick.
- `.../Services/MessagingPacketService.cs` — chat.
- `.../Services/SyncPacketService.cs` — the join handshake.
- `.../Services/HobbitMovementService.cs` — each player's hobbit (G-05); a test bot has `Bot/SimulatedHobbitMovementService.cs` (walks a path, H-02).
- `.../Services/PlayerLookService.cs` — every player's look (G-08); a test bot has `Bot/SimulatedPlayerLookService.cs`.
- `.../Services/ItemIdService.cs` — each player's item ID slot (G-09); a test bot has `Bot/SimulatedItemIdService.cs`.
- `.../Services/ClockService.cs` — the shared clock, calendar and weather (G-10); a test bot has `Bot/SimulatedClockService.cs`.
- `.../Services/AreaClaimService.cs` — who decides each area: claims, the host's area table (G-11; `TOTS_Multiplayer/AreaTable.cs`); a test bot has `Bot/SimulatedAreaClaimService.cs`.
- `.../Services/AreaStateService.cs` — areas' state between games: the host's copy for a loading player, owners' snapshots (G-12; `TOTS_Multiplayer/AreaState.cs`, `Patches/StreamingScene_Patches.cs`); a test bot has `Bot/SimulatedAreaStateService.cs`.
- `.../Services/SnapshotTransfer.cs` — how the snapshot travels: packing, compression, pieces, the joiner's checks, the test fault.
- `.../Services/SaveGameManagerService/` — world transfer (see `09-world-sync-and-save-data.md`).

## What a service is

A `MonoBehaviour` on the `RealtimeManager` object that owns a slice of replicated state. It:

- registers packet handlers in `StartListeningForPackets()` with `OnPreSendPacket<T>` (runs on the sender only; returns `bool`, can cancel) and `OnReceivedPacket<T>`;
- can serialize its whole state for a joiner (`GetSyncPacketData`, called synchronously at the snapshot instant) and restore it (`SyncUsingPacketDataFromHost`);
- has a `ServiceTypes` enum value used to address sync packets.

In `Awake` it finds the connection controller, the `IRealtimeLayer` and the dispatcher, and calls `dispatcher.AddService(this)`.

## Sequencing (`ANetworkService.OnReceivePacket`)

| `SequencedType` | Sender is local | Received from network |
|---|---|---|
| `Host` | Not host: send to host only, do not process yet. Host: queue a broadcast, process now. | Host: queue a rebroadcast with the original sender attached, process now. Client, from the host: skip an ID below the expected one (already applied: in the snapshot, or a copy); otherwise process and expect the next. A gap (an ID above the expected one) is logged and processed anyway: the transports deliver the host's packets reliably and in order, so it should not happen. |
| `Sender` | Queue a broadcast with own sequence ID, process now. | Process if the sequence ID is the next expected one for that sender; skip it if it is lower (already applied); park it in the out-of-order list if it is higher. |
| `None` | Process now. | Process now. Without an ID it is always applied, also when replayed after a join. |
| `Owned` | Not implemented: the dispatcher logs an error and does not send. | Not implemented: the dispatcher refuses the packet. |

Outgoing packets sit in `m_QueuedPacketsForService` and `Update` sends `m_PacketsToSendPerFrame` (default 1) per frame. Out-of-order `Sender` packets are retried in `Update` once the expected sequence ID catches up; each is removed from the list before it is replayed with its own sequence ID, and one whose sender has left is dropped. Packets that arrive before a join is finished are kept apart (below).

Sequence IDs are 32-bit, one counter per actor per service, kept in each service's `m_NextSequenceID`, starting at 1. The host's own counter numbers everything it sends in that service, its own packets and those it relays.

## Join handshake

The rule every world-sync service relies on: **from the moment a client joins a room it parks every incoming packet; it asks the host for the snapshot at once; once its world has loaded it replays the parked packets in arrival order, skipping those the snapshot already contains.** A service gets this by using sequenced packets (`Host` or `Sender`) and writing its state in `GetSyncPacketData`; nothing else is needed.

1. **Joining.** A service is synced at once if the local player is host when the room is joined (`SyncPacketService.Phase` `Host`). On a client every service starts un-synced: `HandlePacket` parks every incoming packet except the handshake's own (`RequestSyncServices`, `SnapshotChunk`, and `ServiceSync` from an older host) in `m_ParkedUntilSynced`, stamped with a process-wide arrival number, and refuses local sends. A service can say a code is not worth keeping (`KeepUntilSynced` returns false): such packets are dropped instead and counted (`DroppedUntilSynced`). Only `HobbitMove` is: a newer one replaces it, and replaying seconds of them would only walk a hobbit through where it has been. Leaving a room clears the flag, the snapshot flag, the queues, the parked packets and the sequence table.
2. **Asking.** `SyncPacketService` on the client sends `RequestSyncServices` to the host as soon as the room names a host and the game can take a world (`SaveGameManagerService.IsReadyToLoadWorld`: the save manager is free); both normally hold on the frame of the join (0.001 s in the 2026-11-19 run). It gives up after 30 s.
3. **The snapshot.** The host (`SendSnapshotTo`) calls `SaveGameManagerService.SnapshotWorld`, which waits until the host has a world loaded and its save manager is free (up to 120 s: a host can be in its room while its own save still loads), then runs a save into memory. In the save's write step, in the same call in which the game writes every system, it captures every service: `ANetworkService.CreateSyncPacket` writes `[ServiceType: byte][count: int32][(actorID: int32, nextSeq: int32)…][service data]`. The table is that service's own and says, per sender, the first sequence ID the snapshot does not contain. Because every service is captured in one call, no packet can be handled between two of them or between the world save and the tables. It is all or nothing: a capture that throws sends nothing. A save that cannot be made sends an empty world, which the client refuses.
4. **Sending.** After the save has finished, every service's packet goes into one block, which is deflated and cut into pieces of at most 16 KB (`SnapshotTransfer`). Each piece is a `SnapshotChunk` packet sent straight to the joiner, one a frame, carrying the transfer's description (ID, piece count, packed and raw length, SHA-256 of the block). The host stops if it stops hosting or the joiner leaves. Packets queued before the snapshot may reach the joiner after it; their IDs are below the table's, so they are skipped.
5. **Applying.** The client's `SyncPacketService` collects the pieces, logging each with its progress. Nothing is applied until the last piece is in and the block inflates to the announced length with the announced hash. Then every part must belong to a service and every service must have a part, or nothing is applied. It hands each part to its service, the world last: `SyncUsingPacket` restores the sequence table and calls `SyncUsingPacketDataFromHost` (the world service starts loading the world here), and marks the service as having its snapshot. Nothing parked is dropped yet, and the service keeps parking.
6. **Finishing.** When every service has its snapshot (`Phase` `LoadingWorld`), `SyncPacketService` waits for the world to load (`SaveGameManagerService.WaitForWorldLoaded`: the game's `LoadingWorldCompletedEvent`, up to 300 s), then calls `ANetworkService.FinishSync`: every service is marked synced, and every parked packet of every service is replayed in arrival order through the normal path, which skips those below the snapshot's next ID for their sender (`alreadyApplied`) and applies the rest (`Phase` `Synced`).
7. **Failing.** A piece missing (one arrives after a gap: both transports keep a peer's packets in order, so a gap is a loss), a piece that does not come within 15 s of the one before, a piece from another transfer, a block that fails its checks, a part that cannot be applied, no host named within 30 s, or a world that does not load within 300 s: the client logs why and leaves the room (`Phase` `Failed`, with `FailReason`, both kept until the next join). Failures in the transfer happen before any part is applied, so no world starts loading. A host on a version before G-03 sends `ServiceSync` packets, which fail the join by name.

`multiplayer_status` shows the handshake under `sync`: the phase and why it failed, the transfer (pieces and bytes so far, packed and raw size, percent), the seconds from joining to asking, from asking to the whole snapshot and from joining to synced, the packets parked now, and how many were replayed and skipped at the end of the last join.

**Test aid:** `multiplayer_test_snapshot_fault {mode: drop | delay, piece?, delaySeconds?, count?}` on the host makes its next snapshot (or several) leave out one piece, or hold it and the rest back, to check that a joiner fails cleanly (`SnapshotTransfer.Fault`, in memory only).

Limits of the rule:

- `None` packets carry no ID, so the snapshot cannot say whether it contains one: every parked `None` packet is applied after the load. Use them only for state where applying an old value again does no harm (movement).
- The snapshot instant is the save's write step, but the game's `StreamingManager` captures each loaded streamed scene earlier, in its pre-write tasks (`StreamingScene.PreWrite`), a few frames before. A change to a streamed scene in those frames would be in neither the world nor the replay. Area state (G-12) has to close that gap.

## The concrete services

- **HostPacketService** — kick. `KickPlayerNetworkEvent.Broadcast(actorID)` on the host passes the pre-send check (host only), and the host sends the packet to the target; the target leaves the room. Nothing calls `Broadcast` yet (no UI, and the `!kick` chat command is a stub).
- **MessagingPacketService** — keeps the chat log. Pre-send hook parses `!` commands (`!name <newName>` changes the local player's name; host commands are a stub). Sync data is the full message list keyed by player `UniqueID`. Raises `MessagesSyncedNetworkEvent` after a sync.
- **SyncPacketService** — the handshake above. No state of its own; keeps the join's phase and timings for `multiplayer_status`.
- **HobbitMovementService** — each player's hobbit: samples the local hobbit and sends `HobbitMove` unreliably (10 a second while it moves, once a second standing still, at once after a warp), relays clients' packets on the host, and hands each packet to the owner's remote hobbit. The packet also carries the hobbit's animation state (G-07). Nothing in the snapshot; movement packets are dropped until the joiner's world has loaded. See `10-remote-players.md`, Movement. A test bot's `SimulatedHobbitMovementService` has the part for the snapshot, receives, moves no hobbit here, and sends only when told to walk (`multiplayer_bot_move`, H-02): its own path, through the same `SendIfDue`. See `11-bots.md`, Walking.
- **PlayerLookService** — every player's look (G-08): a joiner sends its own (`PlayerLook`, Host-sequenced) once its world has loaded, anyone again after closing a wardrobe; the host keeps each in that player's record and passes it on; every game dresses that player's remote hobbit. Its snapshot part is every look the host has, its own read off its hobbit at that moment, so a joiner makes each remote hobbit in its owner's look. A test bot's `SimulatedPlayerLookService` takes the snapshot and does nothing else. See `10-remote-players.md`, Appearance.
- **ItemIdService** — each player's range of item IDs (G-09). No packets: on the host, taking a join snapshot gives every player in the room without one the next free slot (by user ID, for as long as it hosts the room), and the service's snapshot part is the slot table; a joiner takes its own slot from it before the world loads (no slot fails the join) and its world load moves the game's item counter into that range. A test bot's `SimulatedItemIdService` takes a slot and leaves the game's counter alone. See `09-world-sync-and-save-data.md`, section 3.
- **ClockService** — one clock, calendar and weather, the host's (G-10). The host runs its clock while at least one player's game would (each client sends a `ClockVote` when that changes), stopped by its own story stops and night, and sends it (`Clock`, the whole state with a counter, reliable and unsequenced, sent by the service itself) at every change and every 2 s; a client runs its own at the host's speed, sets it to the host's when half a game minute off (outright when the host set its own outright), takes the host's weather and season overrides, and refuses its own changes. Its snapshot part is the host's clock; clock packets during a join are dropped. In a room with another player it also keeps the pause menu and pausing modals from pausing the game. A test bot's `SimulatedClockService` takes the snapshot and does nothing else. See `15-clock-and-weather.md`.
- **AreaClaimService** — who decides each area, a streamed scene of the world (G-11, `14-authority-and-areas.md`, Area claims). A client claims every area it loads (`ClaimArea`, to the host only) and releases it when it starts unloading it (`ReleaseArea`); it finds out by looking at its `StreamingManager` five times a second. The host refuses a claim while its own `LoadCount` for the scene is above zero, otherwise grants the first claim to arrive once it has waited 1 s for its own load to start; it takes an area over when it loads it, hands an area on to the earliest other holder when the owner lets go or 3 s after the host itself lets go, and sends the whole table (`AreaTable`, with a counter, reliable and unsequenced, sent by the service itself) at the end of every frame it changed in. Its snapshot part is the table; tables during a join are dropped (the joiner's claims once synced bring a new one). It tells `AreaStateService` when the host takes an area over and when an owner releases or leaves (G-12), and gives it the owners (`TryGetOwner`, `OwnedAreas`). A test bot's `SimulatedAreaClaimService` claims nothing by itself; `multiplayer_test_area_race` makes bots claim.
- **AreaStateService** — areas' state between games (G-12, `14-authority-and-areas.md`, Area state transfer). A client asks the host for an area's copy (`AreaStateRequest`) when a world scene is queued to load, and the load holds before `LoadEnd` until it is in (patches on `StreamingSceneLoaderRuntime.Update` and `UpdateLoadingState`); the host answers from its live scene, after its own load, or from its stored buffer after a fresh snapshot from the owner. Owners send periodic (5 s, when changed), final (at `UnloadStart`, patched) and requested snapshots (`AreaSnapshotRequest`, host to owner); the host stores each as the scene's buffer and counts versions. Copies (`AreaState`: buffer plus item records) travel as `AreaStateChunk` pieces, compressed and checked like a join snapshot (`SnapshotTransfer`). Every packet is sent by the service itself, straight to the layer (the pre-send callbacks refuse); a joiner drops them until synced. Its snapshot part is empty (a joiner's buffers come in the world save), but `SyncPacketService` waits for `RefreshOwnedAreasForJoin` (every owner's fresh snapshot, at most 5 s) before it takes a join snapshot. A test bot's `SimulatedAreaStateService` loads and writes nothing and answers a snapshot request with "none".
- **SaveGameManagerService** — sync payload is the whole world save. It also sets the snapshot instant and tells the client when the world has loaded (`09-world-sync-and-save-data.md`).

## Adding a service

1. Subclass `ANetworkService`, add a `ServiceTypes` value.
2. `AddComponent` it in `Plugin.CreateRealtimeManager` **after** `NetworkEventDispatcher`, and in `LocalSimulatedPlayerManager.Create` for bots.

## Known issues

- Nothing recovers a packet that never arrived (`BACKLOG.md` 4.2). With reliable, ordered transports that should only happen when the host leaves, which ends the room anyway (host migration is 4.3).
- A snapshot whose first piece never comes (the host left, or never answered) has no time limit of its own: the join's wait for the host's world (`FrontEndMainMenuPagePatches.WaitForHostWorld`) leaves the room after 120 s if no world load has started. Once a piece has come, the next must come within 15 s. `WaitForHostWorld` stops waiting as soon as the room is left, so a failed join can be retried at once.

Open TODOs at the top of `ANetworkService` (above `m_NextSequenceID`): per-player sequence IDs, sequence verification, and "light sync"/"full sync" recovery when a packet is missing.
