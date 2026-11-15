# Network services

**Status:** chat and sync handshake are wired; sequencing is half-implemented.

## Key files

- `TOTS_Multiplayer/Example/Services/ANetworkService.cs` — base class.
- `.../Services/HostPacketService.cs` — kick.
- `.../Services/MessagingPacketService.cs` — chat.
- `.../Services/SyncPacketService.cs` — late-join handshake.
- `.../Services/SaveGameManagerService/` — world transfer (see `09-world-sync-and-save-data.md`).

## What a service is

A `MonoBehaviour` on the `RealtimeManager` object that owns a slice of replicated state. It:

- registers packet handlers in `StartListeningForPackets()` with `OnPreSendPacket<T>` (runs on the sender only; returns `bool`, can cancel) and `OnReceivedPacket<T>`;
- can serialize its whole state for a late joiner (`GetSyncPacketData`, preceded by an awaited `PrepareSyncPacketData` for state that takes several frames to gather) and restore it (`SyncUsingPacketDataFromHost`);
- has a `ServiceTypes` enum value used to address sync packets.

In `Awake` it finds the connection controller, the `IRealtimeLayer` and the dispatcher, and calls `dispatcher.AddService(this)`.

## Sequencing (`ANetworkService.OnReceivePacket`)

| `SequencedType` | Sender is local | Received from network |
|---|---|---|
| `Host` | Not host: send to host only, do not process yet. Host: queue a broadcast, process now. | Host: queue a rebroadcast with the original sender attached, process now. Client: process if it came from the host. |
| `Sender` | Queue a broadcast with own sequence ID, process now. | Process if the sequence ID is the next expected one for that sender; otherwise park it in the out-of-order list. |
| `None` | Process now. | Process now. |
| `Owned` | Not implemented: the dispatcher logs an error and does not send. | Not implemented: the dispatcher refuses the packet. |

Outgoing packets sit in `m_QueuedPacketsForService` and `Update` sends `m_PacketsToSendPerFrame` (default 1) per frame. Parked packets are retried in `Update` once the expected sequence ID catches up; each is removed from the list before it is replayed with its own sequence ID, and one whose sender has left is dropped.

Sequence IDs are 32-bit, one counter per actor, kept in `m_NextSequenceID`, starting at 1.

## Sync handshake

1. A service is "synced" immediately if the local player is host when the room is joined. Leaving a room clears the flag along with the queues and the sequence table.
2. Otherwise it parks incoming packets and refuses local sends.
3. `SyncPacketService` on the client waits 5 s after joining, then sends `RequestSyncServices` to the host.
4. The host waits 1 s, then sends one `ServiceSync` packet per service: `[ServiceType: byte][count: int32][(actorID: int32, nextSeq: int32)…][service data]`. The table is that service's own (`ANetworkService.WriteSequenceTable`).
5. The client's `SyncPacketService` routes each packet to the matching service: `SyncUsingPacket` restores the sequence table, calls `SyncUsingPacketDataFromHost`, drops parked packets the sync already covers, then `SetSynced()`.

## The concrete services

- **HostPacketService** — kick. `KickPlayerNetworkEvent.Broadcast(actorID)` on the host passes the pre-send check (host only), and the host sends the packet to the target; the target leaves the room. Nothing calls `Broadcast` yet (no UI, and the `!kick` chat command is a stub).
- **MessagingPacketService** — keeps the chat log. Pre-send hook parses `!` commands (`!name <newName>` changes the local player's name; host commands are a stub). Sync data is the full message list keyed by player `UniqueID`. Raises `MessagesSyncedNetworkEvent` after a sync.
- **SyncPacketService** — the handshake above. No state of its own.
- **SaveGameManagerService** — sync payload is the whole world save.

## Adding a service

1. Subclass `ANetworkService`, add a `ServiceTypes` value.
2. `AddComponent` it in `Plugin.CreateRealtimeManager` **after** `NetworkEventDispatcher`, and in `LocalSimulatedPlayerManager.Create` for bots.

## Known issues

BUG-43 in `BUGS.md` covers these two, which are part of the unfinished sequencing design:

- A packet parked while the service was un-synced is replayed only when its sequence ID equals the expected one for its sender. For `Host` and `None` packets nothing advances that expected ID on a client, so at most one parked packet per sender is replayed; chat sent while a client is still syncing can be lost.
- After a sync, parked packets with an ID `<=` the synced *next* ID are dropped, which also drops the first packet sent after the snapshot.

Open TODOs at the top of `ANetworkService` (above `m_NextSequenceID`): per-player sequence IDs, sequence verification, and "light sync"/"full sync" recovery when a packet is missing.
