# Transport layer

**Status:** connect, create/join room and custom packets are wired, with results and timeouts reported; untested in game since the fixes.

## Key files

- `RealtimeService/Online/RealtimeService/Scripts/Service/IRealtimeLayer.cs` — the contract.
- `RealtimeService/.../Service/` — `IPlayer`, `IRoom`, `Packet`, `PacketCodes`, `Authority`, `Result`, `ConnectionResult`, `RealtimeConfig`, listener interfaces.
- `PhotonServiceLayer/Photon/PhotonService.cs` — Photon implementation.
- `PhotonServiceLayer/Photon/PhotonPingServer.cs`, `PhotonPlayer.cs`, `PhotonRoom.cs`, `Photon*Properties.cs`, `MyLoadBalancingClient.cs`.
- `RealtimeService/.../Mock/MockRealtimeService.cs`, `MockRelayServer.cs` — in-memory implementation, not wired into the plugin.
- `Photon/` — vendored Photon Realtime SDK.

## How it works

`IRealtimeLayer` hides the network provider. Everything above it (connection controller, managers, dispatcher, services) talks only to this interface and finds it with `GetComponentInChildren<IRealtimeLayer>()`.

`PhotonService` wraps a `LoadBalancingClient`:

- **Pumping:** `Update()` calls `m_LoadBalancingClient.Service()`. `ConnectionHandler` runs a fallback ack thread.
- **Async operations:** `ConnectToServer`, `CreateRoom`, `JoinRoom`, `JoinRandomRoom`, `LeaveRoom`, `Disconnect` each send a Photon operation, subscribe a local callback to an internal `Action<Result>`, and poll a flag every 100 ms until a Photon callback fires it or 30 seconds pass (`WaitForCallback`); a timeout is returned as a failed `Result`. A connect that times out abandons its client. A local join completes only on `OnJoinedRoom` or one of the failure callbacks, and a local leave only on `OnLeftRoom`; other players entering or leaving do not complete them. Connect and disconnect have separate completion callbacks: `OnDisconnected` fails a connect that is still waiting and completes a requested disconnect.
- **Rooms:** created with the name the caller asks for (a random 5-character one if none), `IsVisible = false` so they are not listed and cannot be reached by random matchmaking, `PublishUserId = true`, TTLs and max players from `RealtimeConfig`. `JoinRandomRoom` therefore never finds a room made by this plugin.
- **Players:** each Photon `Player` is wrapped in a `PhotonPlayer` with a room-scoped `UniqueID` that the host assigns and publishes as the `UID` custom property. `m_ActivePlayers` is sorted by actor number.
- **Listeners:** five lists (packet, player, connection, network object, room). `RealtimeManager` and the services register themselves.

### Wire format

Every game packet is one Photon event with code `PhotonEventCode.CUSTOM`, sent reliable:

```
byte 0     PacketCodes
byte 1-4   sequence ID (int32, little-endian)
byte 5-8   original sender actor ID (int32, little-endian; 0 = none)
byte 9+    payload
```

All three send methods build this with one helper, `PhotonService.Pack`; the payload may be empty.

On receive, `OnEventReceived` builds a `Packet(receiver = local, sender, sequenceID, originalSender)` and calls every `IRealtimePacketListener`. `sender` is the actor number Photon's server stamped on the event. `originalSender` is the header field only when the packet came from the host; otherwise it is the sender. An event from an actor that is not in the player list is dropped.

### Ping

`PhotonPingServer` calls `PhotonService.Ping()` once per second while in a room. `Ping` reads the transport's own round-trip time (`LoadBalancingPeer.RoundTripTime`) and writes it into the local player's `PING` custom property, which Photon broadcasts as a property change, but only when it has moved by 10 ms or more since the last value published. No event is sent; the `PING` event code is still recognised and ignored.

## Extension points

- A second transport is a new `MonoBehaviour : IRealtimeLayer` placed on the child object instead of `PhotonService`. See `ALTERNATIVES.md` §1.
- `MockRealtimeService` is the only layer that dispatches network-object callbacks.

## Known issues

Nothing open in `BUGS.md`.

