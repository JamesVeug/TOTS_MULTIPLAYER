# Network objects

**Status:** dormant. The types exist and are wired as listeners, but nothing creates, sends or receives objects when running on Photon.

## Key files

- `UnityRealtimeNetworkService/Framework/NetworkObject.cs`
- `UnityRealtimeNetworkService/Framework/NetworkObjectCollection.cs`
- `UnityRealtimeNetworkService/RealtimeService/.../Service/INetworkObject.cs` — `INetworkObject`, `IByteSerializable`, `IntSerializable`.
- `UnityRealtimeNetworkService/RealtimeService/.../Service/IRealtimeObjectUpdateListener.cs`
- `UnityRealtimeNetworkService/Framework/NetworkEvents/NetworkObject{Created,Updated,Destroyed}NetworkEvent.cs`

## Intended design

A `NetworkObject` is a replicated bag of named values:

- `ID` (`ulong`), `Owner` (`IPlayer`), and a `Dictionary<string, IByteSerializable>`.
- Serialized as `ID, ownerID, count, (key, assembly-qualified type name, length, bytes)…`. On read, a value whose type is not a concrete `IByteSerializable` is skipped.

`NetworkObjectCollection` holds the list and implements `IRealtimeObjectUpdateListener`:

- `OnObjectCreated` — accepted only if the sender is host or the local player is host.
- `OnObjectUpdated` / `OnObjectDestroyed` — accepted only from the owner or the host.

Each raises the matching event on the `NetworkEvents<T>` bus. `NetworkManager` only logs them.

## Why it does nothing today

- `PhotonService` stores object listeners but never calls them. Only `MockRealtimeService` does.
- `PacketCodes.NetworkObjectCreate/Destroy/Update` are not in the `PacketDatabase`.
- The `Broadcast` methods on the object events are commented out and `Serialize()` returns `null`.
- Host rebroadcast is a TODO (in `NetworkObjectCollection.OnObjectDestroyed` and `OnObjectUpdated`).

## Known issues

- None open in `BUGS.md`. `OwnerID` falls back to the owner ID that travelled with the object when no `IPlayer` is attached, and deserialization only instantiates concrete `IByteSerializable` types, skipping any other type name with a warning. The type name is still resolved with `Type.GetType`; an explicit registry of value types would be stricter.

## If this gets revived

This is the natural home for replicated world state that is not a player (crops, placed furniture, shop stock). See `ALTERNATIVES.md` §2 before investing; a typed per-system delta may fit the game better than a generic property bag.
