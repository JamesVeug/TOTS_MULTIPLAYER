# Packet and event pipeline

**Status:** routing works; app-level event fan-out is probably dead in the BepInEx build (BUG-04).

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

Each event struct adds itself to that list in a `[RuntimeInitializeOnLoadMethod]` `Init()`.

Some events never travel as packets and are raised directly on the bus by managers: connection, lobby, room status/properties, player status/list/host/properties, `MessagesSynced`, network-object events.

## Adding a packet type

1. Add a value to `PacketCodes` (`RealtimeService` project, C# 7.3).
2. Add an `INetworkEvent` struct in `Example/NetworkEvents/` with both constructors, `Serialize()`, and a static `Broadcast(...)`.
3. Add a `PacketTypeData` row in `Plugin.CreateRealtimeManager`.
4. In a service's `StartListeningForPackets`, register **both** `OnPreSendPacket<T>` and `OnReceivedPacket<T>`.
5. Make sure the event type is registered in `AllNetworkEvents` (see BUG-04).

## Known issues

- BUG-04 — `Init()` methods are not called in a BepInEx plugin, so `AllNetworkEvents` is empty and `NetworkEvents<T>` listeners for packet-borne events never fire. Needs a runtime check.
- BUG-05 — the receive path invokes the *pre-send* callback, so sender-side logic runs on every receiver.
- BUG-16 — `KickPlayer` has no database row and no pre-send callback.
- The send-side permission check is commented out; only receivers enforce authority.
- `originalSender` is taken from the packet header and is not verified (TODO in `PhotonService.cs:292`).
- Dispatch uses `Activator.CreateInstance` and `MethodInfo.Invoke` per packet; acceptable for chat, expensive for movement.
