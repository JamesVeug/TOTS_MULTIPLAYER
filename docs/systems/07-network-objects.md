# Network objects

**Status:** dormant. The types exist and are wired as listeners, but nothing creates, sends or receives objects when running on Photon.

## Key files

- `TOTS_Multiplayer/Example/NetworkObject.cs`
- `TOTS_Multiplayer/Example/NetworkObjectCollection.cs`
- `RealtimeService/.../Service/INetworkObject.cs` — `INetworkObject`, `IByteSerializable`, `IntSerializable`.
- `RealtimeService/.../Service/IRealtimeObjectUpdateListener.cs`
- `TOTS_Multiplayer/Example/NetworkEvents/NetworkObject{Created,Updated,Destroyed}NetworkEvent.cs`

## Intended design

A `NetworkObject` is a replicated bag of named values:

- `ID` (`ulong`), `Owner` (`IPlayer`), and a `Dictionary<string, IByteSerializable>`.
- Serialized as `ID, ownerID, count, (key, assembly-qualified type name, length, bytes)…`.

`NetworkObjectCollection` holds the list and implements `IRealtimeObjectUpdateListener`:

- `OnObjectCreated` — accepted only if the sender is host or the local player is host.
- `OnObjectUpdated` / `OnObjectDestroyed` — accepted only from the owner or the host.

Each raises the matching event on the `NetworkEvents<T>` bus. `NetworkManager` only logs them.

## Why it does nothing today

- `PhotonService` stores object listeners but never calls them. Only `MockRealtimeService` does.
- `PacketCodes.NetworkObjectCreate/Destroy/Update` are not in the `PacketDatabase`.
- The `Broadcast` methods on the object events are commented out and `Serialize()` returns `null`.
- Host rebroadcast is a TODO (`NetworkObjectCollection.cs:44`, `:63`).

## Known issues

- BUG-30 — `OwnerID` dereferences `m_Owner`, which is null for deserialized or copied objects. Deserialization instantiates whatever type name arrives over the network.

## If this gets revived

This is the natural home for replicated world state that is not a player (crops, placed furniture, shop stock). See `ALTERNATIVES.md` §2 before investing; a typed per-system delta may fit the game better than a generic property bag.
