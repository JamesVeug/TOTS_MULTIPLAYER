# Packet and event pipeline

**Status:** routing and app-level event fan-out are wired; the fan-out has not been seen working in game.

## Key files

- `TOTS_Multiplayer/Example/NetworkEventDispatcher.cs`
- `TOTS_Multiplayer/Example/NetworkEvents.cs` — `NetworkEvents<T>` bus, `INetworkEvent`.
- `TOTS_Multiplayer/Example/NetworkEvents/*.cs` — one struct per event.
- `TOTS_Multiplayer/Example/PacketDatabase.cs`, `SequencedType.cs`
- `RealtimeService/.../Service/PacketCodes.cs`, `Authority.cs`, `Packet.cs`
- `TOTS_Multiplayer/Plugin.cs` — fills the `PacketDatabase`.

## Concepts

- **`PacketCodes`** — one byte identifying the message type.
- **`INetworkEvent`** — a struct with a `PacketCode`, a `(Packet, BinaryReader)` constructor for receiving, a `(Packet, args…)` constructor for sending, and `Serialize()`.
- **`PacketDatabase`** — per code: `Authority` (`Everyone` / `OnlyHost`) and `SequencedType` (`None` / `Host` / `Sender` / `Owned`).
- **`NetworkEvents<T>`** — a static, process-wide pub/sub bus: `Listen`, `Ignore`, `Raise`.

Currently registered in `Plugin.cs`:

| Code | Authority | Sequencing |
|---|---|---|
| `ChatMessage` | Everyone | Host |
| `ChatMessagesSynced` | OnlyHost | Host |
| `RequestSyncServices` | Everyone | None |
| `ServiceSync` | OnlyHost | None |

## Send path

```
MessageNetworkEvent.Broadcast("hi")
 → BroadcastNetworkEvent.Broadcast(type, args)
 → NetworkEventDispatcher.OnLocalPlayerRequestSendingPacket
     build Packet(local, local), construct the event via Activator
     look up authority/sequencing in PacketDatabase        (missing → error, drop)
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
     find first service with a pre-send callback for the code (none → silent drop)
     construct the event from the reader, invoke that pre-send callback
     → every service with OnReceivedPacket<T>: OnReceivePacket(event, sender, receiver, seqType, sequenceID)
```

## Fan-out to app code

After a service processes an event it calls `NetworkEventDispatcher.ProcessNetworkEvent`, which looks up the code in `m_ReceivePacketListeners` and invokes `NetworkEvents<T>.Raise` by reflection. That table is built in `Awake` from the static list `NetworkEventDispatcher.AllNetworkEvents`.

`Plugin.Awake` fills that list before the dispatcher exists by calling `NetworkEventDispatcher.RegisterNetworkEvents`, which scans the plugin assembly for structs implementing `INetworkEvent`. The `[RuntimeInitializeOnLoadMethod]` `Init()` on each event struct is a leftover from the Unity sample; Unity does not run it for a BepInEx plugin, and the scan skips types that are already listed. Bots use `SimulatedNetworkEventDispatcher`, which does not read the list, so bot traffic never reaches the global bus.

Some events never travel as packets and are raised directly on the bus by managers: connection, lobby, room status/properties, player status/list/host/properties, `MessagesSynced`, network-object events.

## Adding a packet type

1. Add a value to `PacketCodes` (`RealtimeService` project, C# 7.3).
2. Add an `INetworkEvent` struct in `Example/NetworkEvents/` with both constructors, `Serialize()`, and a static `Broadcast(...)`.
3. Add a `PacketTypeData` row in `Plugin.CreateRealtimeManager`.
4. In a service's `StartListeningForPackets`, register **both** `OnPreSendPacket<T>` and `OnReceivedPacket<T>`.
5. Nothing to do for registration: the assembly scan finds any struct that implements `INetworkEvent`.

## Known issues

- BUG-05 — the receive path invokes the *pre-send* callback, so sender-side logic runs on every receiver.
- BUG-16 — `KickPlayer` has no database row and no pre-send callback.
- The send-side permission check is commented out; only receivers enforce authority.
- `originalSender` is taken from the packet header and is not verified (TODO in `PhotonService.cs:292`).
- Dispatch uses `Activator.CreateInstance` and `MethodInfo.Invoke` per packet; acceptable for chat, expensive for movement.
