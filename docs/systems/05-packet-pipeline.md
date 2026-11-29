# Packet and event pipeline

**Status:** routing and app-level event fan-out are wired. Seen in game (`TEST-RUNS.md`): `RequestSyncServices` and `ServiceSync` routed to the right service on host, bot and a second game instance; `ChatMessage` sent both ways, through the host (2026-11-19, G-02); `SnapshotChunk` pieces carrying a 583 KB snapshot (G-03); `HobbitMove` unreliable, 10 a second each way and relayed by the host to a third player (G-05). The app-level fan-out (`NetworkEvents<T>` for a packet) has not been seen working.

## Key files

- `UnityRealtimeNetworkService/Framework/NetworkEventDispatcher.cs`
- `UnityRealtimeNetworkService/Framework/NetworkEvents.cs` — `NetworkEvents<T>` bus, `INetworkEvent`.
- `TOTS_Multiplayer/Example/NetworkEvents/*.cs` — one struct per event.
- `UnityRealtimeNetworkService/Framework/PacketDatabase.cs`, `SequencedType.cs`
- `UnityRealtimeNetworkService/RealtimeService/.../Service/PacketCodes.cs`, `Authority.cs`, `Packet.cs`
- `TOTS_Multiplayer/Plugin.cs` — fills the `PacketDatabase`.

## Concepts

- **`PacketCodes`** — one byte identifying the message type.
- **`INetworkEvent`** — a struct with a `PacketCode`, a `(Packet, BinaryReader)` constructor for receiving, a `(Packet, args…)` constructor for sending, and `Serialize()`.
- **`PacketDatabase`** — per code: `Authority` (`Everyone` / `OnlyHost`) and `SequencedType` (`None` / `Host` / `Sender`; `Owned` exists in the enum but is not implemented, and the dispatcher refuses packets registered with it).
- **`NetworkEvents<T>`** — a static, process-wide pub/sub bus: `Listen`, `Ignore`, `Raise`.

Currently registered in `Plugin.cs`:

| Code | Authority | Sequencing |
|---|---|---|
| `ChatMessage` | Everyone | Host |
| `ChatMessagesSynced` | OnlyHost | Host |
| `RequestSyncServices` | Everyone | None |
| `SnapshotChunk` | OnlyHost | None |
| `ServiceSync` | OnlyHost | None (only from a host before G-03; refused by name) |
| `KickPlayer` | OnlyHost | None |
| `HobbitMove` | Everyone | None (sent unreliably by `HobbitMovementService` itself) |
| `PlayerLook` | Everyone | Host (a player's look, from its owner; `PlayerLookService`, G-08) |
| `Clock` | OnlyHost | None (the host's clock, at every change and every 2 s, with a counter; sent by `ClockService` itself, G-10) |
| `ClockVote` | Everyone | None (whether a client's game would run the clock, to the host only; sent by `ClockService` itself, G-10) |
| `ClaimArea` | Everyone | None (a client loaded an area, to the host only; sent by `AreaClaimService` itself, G-11) |
| `ReleaseArea` | Everyone | None (a client started unloading an area, to the host only; `AreaClaimService`, G-11) |
| `AreaTable` | OnlyHost | None (who decides each area and who has it loaded, at every change, with a counter; `AreaClaimService`, G-11) |
| `AreaStateRequest` | Everyone | None (a client about to load an area asks the host for its copy; sent by `AreaStateService` itself, G-12) |
| `AreaStateChunk` | Everyone | None (a piece of an area's copy, compressed: host to a loading client, or an owner's snapshot to the host; `AreaStateService`, G-12) |
| `AreaSnapshotRequest` | OnlyHost | None (the host asks an area's owner for a fresh snapshot; `AreaStateService`, G-12) |
| `NpcState` | Everyone | None (the villagers as their driver runs them, several to a packet, unreliable; sent by `NpcService` itself, A-02) |
| `CutsceneState` | Everyone | Host (a player's game started or ended a cutscene: its kind and name, A-09) |

## Send path

```
MessageNetworkEvent.Broadcast("hi")
 → BroadcastNetworkEvent.Broadcast(type, args)
 → NetworkEventDispatcher.OnLocalPlayerRequestSendingPacket
     build Packet(local, local), construct the event via Activator (its broadcast arguments vary; a send is not per frame)
     look up authority/sequencing in PacketDatabase        (missing → error, drop)
     OnlyHost packet and we are not host                    (warning, drop)
     find first service with OnPreSendPacket<T> for the code (none → silent drop)
     invoke pre-send callback; false → cancel
     → every service with OnReceivedPacket<T>: ANetworkService.OnReceivePacket(event, local, local, seqType)
```

The service then decides whether to send to the host, broadcast, and/or process locally (see `06-network-services.md`).

## Receive path

```
PhotonService.OnEventReceived
 → NetworkEventDispatcher.OnReceivePacketFromLayer(reader, packet, code)
     HasPermissionForCode: authority check on sender, sanity check on sequencing
     construct the event from the reader (type taken from the first OnReceivedPacket<T> listener)
     → every service with OnReceivedPacket<T>: OnReceivePacket(event, sender, receiver, seqType, sequenceID)
     (no listener → silent drop; pre-send callbacks are sender-only and never run here)
```

## Packets sent many times a second

`HobbitMove` goes 10 times a second per player, so it does not use the send path above: `HobbitMovementService` serializes it and calls `IRealtimeLayer.SendUnreliablePacket` itself (`02-transport-layer.md`), and the host relays a client's packet the same way. Its pre-send callback exists only because the dispatcher drops a packet nobody pre-sends; a `HobbitMove` broadcast through the dispatcher is sent the same way and not processed locally. It arrives through the normal receive path.

`FrequentPackets` (`UnityRealtimeNetworkService/RealtimeService/.../Service/FrequentPackets.cs`) lists such codes (`Plugin.Awake` adds `HobbitMove`, `Clock`, `ClockVote` and, since A-02, `NpcState`). The transports, the dispatcher and `ANetworkService` leave out their per-packet log lines for them ("Received custom event …", "Received packet … for service", "Processing packet …") unless `FrequentPackets.Verbose` says so, which the plugin ties to `Debug` / `Trace Logging`. Warnings and errors are always logged.

## Fan-out to app code

After a service processes an event it calls `NetworkEventDispatcher.ProcessNetworkEvent`, which looks up the code in `m_ReceivePacketListeners` and calls `NetworkEvents<T>.Raise` through a delegate. That table is built in `Awake` from the static list `NetworkEventDispatcher.AllNetworkEvents`.

**Delegates, not reflection (BACKLOG 4.7, 2026-11-26).** A listener or pre-send callback is a `NetworkEventDispatcher.PacketCallback` holding a delegate made once when it is registered (`PacketCallback.Listener<T>` / `PreSender<T>`: the callback wrapped to take an `INetworkEvent`; the `NetworkEvents<T>.Raise` ones from a generic helper, `RaiseAs<T>`), and the registered delegate itself, which `IgnoreReceivedPacket` / `IgnorePreSendPacket` match to remove it. A received event is made by its `(Packet, BinaryReader)` constructor compiled once per type (`CreateNewNetworkEvent`, an expression tree, cached). Before, every received packet went through `Activator.CreateInstance` and every listener through `MethodInfo.Invoke` (whose exceptions arrived wrapped in a `TargetInvocationException`; they now arrive as thrown). Only the send path's construction still uses `Activator` (not per frame). Seen 2026-11-26 with two copies and a walking bot (`TEST-RUNS.md`): `receive HobbitMove` 0.008 ms a frame (at most 0.1 ms), `receive NpcState` 0.003 ms; no figure from before was recorded.

`Plugin.Awake` fills that list before the dispatcher exists by calling `NetworkEventDispatcher.RegisterNetworkEvents`, which scans the plugin assembly for structs implementing `INetworkEvent`. The `[RuntimeInitializeOnLoadMethod]` `Init()` on each event struct is a leftover from the Unity sample; Unity does not run it for a BepInEx plugin, and the scan skips types that are already listed. Bots use `SimulatedNetworkEventDispatcher`, which does not read the list, so bot traffic never reaches the global bus.

Some events never travel as packets and are raised directly on the bus by managers: connection, lobby, room status/properties, player status/list/host/properties, `MessagesSynced`, network-object events.

## Adding a packet type

1. Add a value to `PacketCodes` (`RealtimeService` project, C# 7.3).
2. Add an `INetworkEvent` struct in `Example/NetworkEvents/` with both constructors, `Serialize()`, and a static `Broadcast(...)`.
3. Add a `PacketTypeData` row in `Plugin.CreateRealtimeManager`.
4. In a service's `StartListeningForPackets`, register **both** `OnPreSendPacket<T>` and `OnReceivedPacket<T>`.
5. Nothing to do for registration: the assembly scan finds any struct that implements `INetworkEvent`.

## Known issues

- Trust model: the Photon-stamped sender is trusted, and the host is trusted completely. A packet's `originalSender` header is honoured only on packets from the host (the only relay); from anyone else the packet is attributed to its real sender. Senders check authority before sending and receivers check it again. A modified *host* can still do anything; there is no validation of what a packet asks for (F-44).
