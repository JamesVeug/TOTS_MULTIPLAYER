# Transport layer

**Status:** two transports, chosen with the `Multiplayer` / `Transport` config entry; **Steam is the default and Photon is for testing** (the user, 2026-11-26, after the Photon licence check, `../reference/PHOTON-LICENCE.md`). Photon: connect, create/join room and custom packets are wired, with results and timeouts reported; everything in `TEST-RUNS.md` up to 2026-11-26 ran on it (two copies on one machine, test bots). Steam: **hosting alone seen on 2026-11-26** (one machine: the connection, a lobby created and closed, the Players tab, the room list's search, a join of a room nobody hosts refused); a client joining has never run: it needs two Steam accounts that own the game, on two machines (1.13). A third, direct layer is backlog 6.5.

## Key files

- `RealtimeService/Online/RealtimeService/Scripts/Service/IRealtimeLayer.cs` — the contract.
- `RealtimeService/.../Service/` — `IPlayer`, `IRoom`, `Packet`, `PacketCodes`, `Authority`, `Result`, `ConnectionResult`, `RealtimeConfig`, listener interfaces.
- `PhotonServiceLayer/Photon/PhotonService.cs` — Photon implementation.
- `PhotonServiceLayer/Photon/PhotonPingServer.cs`, `PhotonPlayer.cs`, `PhotonRoom.cs`, `Photon*Properties.cs`, `MyLoadBalancingClient.cs`.
- `SteamServiceLayer/Steam/SteamService*.cs` — Steam implementation, one partial class over five files (core, `Rooms`, `Host`, `Client`, `Packets`).
- `SteamServiceLayer/Steam/SteamPlayer.cs`, `SteamRoom.cs`, `SteamPlayerProperties.cs`, `SteamWire.cs`.
- `RealtimeService/.../Mock/MockRealtimeService.cs`, `MockRelayServer.cs` — in-memory implementation, not wired into the plugin.
- `Photon/` — vendored Photon Realtime SDK.

## How it works

`IRealtimeLayer` hides the network provider. Everything above it (connection controller, managers, dispatcher, services) talks only to this interface and finds it with `GetComponentInChildren<IRealtimeLayer>()`.

Every operation answers with a `Result`. A layer makes one attempt per call; whether to ask again is up to `RealtimeConnectionController` (`03-connection-and-rooms.md`), which does not retry a failure the layer returned as `Result.PermanentFailure` (`IsPermanent`): one that asking again a second later would only get again, such as a room that does not exist. A new transport should mark its own such failures.

`Plugin.CreateRealtimeManager` reads `Multiplayer` / `Transport` once and puts either a `PhotonService` or a `SteamService` on the child object. The choice is kept in `Plugin.ActiveTransport` and cannot change until the game restarts: the setting (a dropdown in the Mods tab of the game's settings) only takes effect at the next start. Everyone in a session must use the same transport; a Photon room and a Steam room with the same name are unrelated.

| | Photon | Steam |
|---|---|---|
| Needs | nothing beyond the mod | the game started through Steam; one Steam account per player |
| Room | Photon room, joined by name | Steam lobby found by name, plus a relayed connection to the host |
| Who relays | Photon's server | the host |
| `UserID` | the install's `Multiplayer` / `Player Id`: stable | the Steam ID: stable |
| Test bot | yes | no (one Steam identity per process) |
| Host leaves | the room ends for everyone: Photon picks a new master client, and every client takes that as the host leaving and leaves the room (BUG-65, seen 2026-11-19) | the room ends for everyone |
| Limits | shared app: user cap, message size and rate | 512 KB per Steam message, handled by splitting |
| Join snapshot | deflated and sent in 16 KB pieces above the transport (`SnapshotTransfer`); seen 2026-11-19 | the same pieces, untested |

## Photon

`PhotonService` wraps a `LoadBalancingClient`:

- **User ID:** `ConnectToServer` sets `AuthValues.UserId` from the local player properties' `UserID` (the config's `Multiplayer` / `Player Id`, from `NetworkManager.GetLocalPlayerProperties`; a bot's is `<Player Id>-bot<n>`) before `ConnectUsingSettings`, so a player has the same user ID in every connection and room. Without one, Photon's server would make one up per connection (a warning is logged). Photon lets one actor per user ID into a room: a join that finds the ID already there fails with 32746 (`JoinFailedFoundActiveJoiner`), and `OnJoinRoomFailed` logs an error that names the two causes (a config copied from another install, or the player's own previous connection still in the room).
- **Pumping:** `Update()` calls `m_LoadBalancingClient.Service()`. `ConnectionHandler` runs a fallback ack thread.
- **Async operations:** `ConnectToServer`, `CreateRoom`, `JoinRoom`, `JoinRandomRoom`, `LeaveRoom`, `Disconnect` each send a Photon operation, subscribe a local callback to an internal `Action<Result>`, and poll a flag every 100 ms until a Photon callback fires it or 30 seconds pass (`WaitForCallback`); a timeout is returned as a failed `Result`. A connect that times out abandons its client. A local join completes only on `OnJoinedRoom` or one of the failure callbacks, and a local leave only on `OnLeftRoom`; other players entering or leaving do not complete them. Connect and disconnect have separate completion callbacks: `OnDisconnected` fails a connect that is still waiting, completes a requested disconnect, and fails a join or create that is still waiting (which would otherwise wait out its 30 s).
- **Joining:** `JoinRoom` sends one join and does not retry a failure: the count is `RealtimeConnectionController`'s (BUG-52; before, the layer tried three times a second apart whatever the caller asked, so a join of a room nobody hosts took about 5 s; it now fails in one round trip, about 0.3 s, seen 2026-11-19). Three answers call for a different operation instead, sent at once, at most three operations in all: "game does not exist" with `createIfNotExists` creates the room; "game ID already exists" after that create joins it (somebody created it first); "found inactive joiner" rejoins as that actor (`OpRejoinRoom`).
- **Permanent failures:** a join or create refused as `GameDoesNotExist`, `GameFull`, `GameClosed`, `GameIdAlreadyExists`, `JoinFailedPeerAlreadyJoined`, `JoinFailedWithRejoinerNotFound` or `JoinFailedFoundExcludedUserId` is returned as `Result.PermanentFailure`, which the controller does not retry. `JoinFailedFoundActiveJoiner` (the same user ID still in the room) is not: the old connection may time out.
- **Rooms:** created with the name the caller asks for (a random 5-character one if none), private (`IsVisible = false`: not listed, not reached by random matchmaking) unless `Photon` / `Public Room` is on (5.9 part 3: `IsVisible = true` and the listing's values as custom room properties listed in the lobby; `03-connection-and-rooms.md`, Public rooms and the room list), `PublishUserId = true`, TTLs and max players from `RealtimeConfig`. Optional interfaces beside `IRealtimeLayer` (`RoomBrowsing.cs` in `RealtimeService`): `IRoomBrowser` (both layers: the room list, the hosted room's listing) and `IRegionPinger` (Photon: each region's ping), in `PhotonService.Browsing.cs` and `SteamService.Browsing.cs`.
- **Players:** each Photon `Player` is wrapped in a `PhotonPlayer` with a room-scoped `UniqueID` that the host assigns and publishes as the `UID` custom property. `m_ActivePlayers` is sorted by actor number. `GetOrCreatePhotonPlayer` finds an existing record by user ID (a player who left and came back, or the local player's `UID` from an earlier room) and points it at the new Photon `Player`, so it carries the new actor number; before user IDs were stable this path never ran, and when it first did (2026-11-19) the host kept the old actor number and dropped every packet from the rejoined player as coming from an unknown actor. `OnLeftRoom` forgets the user ID to unique ID map with the records it indexes, and a reused `UID` moves the next unique ID past it.
- **The host leaving:** Photon switches the master client only when the master leaves or drops, so `OnMasterClientSwitched` away from the recorded host means the host has gone. There is no host migration (`BACKLOG.md` 4.3): the client stops counting as host at once (`LocalPlayerIsHost` is false while `m_HostLeft`), tells no listener of a new host, and leaves the room a frame later (`LeaveBecauseTheHostLeft`); its game carries on offline, as on Steam. Before (BUG-65, found in G-22) the new master client became the "host" of its copy of the host's world (its own clock, saves allowed) and kept the room, and its name, from the real host, whose next Continue would then have found the name taken (not tried: B was quit first). Seen 2026-11-19: B logged the switch, `there is no host migration, so this player leaves it too`, and was out of the room in the same second, with nothing sent as host.
- **A drop (BACKLOG 4.4):** when the connection is lost in a room, Photon calls `OnLeftRoom` before `OnDisconnected` (a timeout sets its state to `Disconnecting`; a leave asked for goes through `DisconnectingFromGameServer`). `OnLeftRoom` then only marks it (`m_LeftRoomByDrop`), and the room's `Left` goes out after `OnDisconnected` has told the connection listeners, so the controller sees `Disconnected` first and never takes a drop for the room ending under it (4.3a) or forgets the room it must rejoin.
- **Test aid:** `SimulateDrop(seconds)` (`multiplayer_test_drop`) turns on Photon's `SimulateConnectionLoss` for the current client (every packet lost, so it times out as for a real drop, about 10 s) and fails every `ConnectToServer` until `seconds` have passed, as with no network.
- **Listeners:** five lists (packet, player, connection, network object, room). `RealtimeManager` and the services register themselves.

### Wire format

Every game packet is one Photon event with code `PhotonEventCode.CUSTOM`, sent reliable, except those sent with `SendUnreliablePacket` (below):

```
byte 0     PacketCodes
byte 1-4   sequence ID (int32, little-endian)
byte 5-8   original sender actor ID (int32, little-endian; 0 = none)
byte 9+    payload
```

All four send methods build this with one helper, `PhotonService.Pack`; the payload may be empty.

### Unreliable packets

`IRealtimeLayer.SendUnreliablePacket(code, data, actorIDs, originallyFromActorID)` (since G-05) sends a packet that may be lost, for state a newer packet replaces: hobbit movement (`HobbitMove`), the villagers (`NpcState`, A-02). `actorIDs` null means everyone else in the room; it carries no sequence ID, never goes to the local player, and logs nothing per packet (a failure only with trace logging, see `FrequentPackets` in `05-packet-pipeline.md`).

- **Photon:** `DeliveryMode.Unreliable` on channel 1. Reliable packets use channel 0, so movement never waits behind a reliable packet being resent (a snapshot piece). Photon keeps unreliable packets in order on their channel and drops one that arrives after a newer one. Seen working 2026-11-19 (G-05).
- **Steam:** the frame goes straight to `Connection.SendMessage` with `SendType.Unreliable | NoNagle`, past the reliable outbox; if Steam does not take it now it is dropped. A frame too large for one message goes reliably instead. A client sends a `Route` frame to the host; if the host must pass it on to others it does so reliably (movement is sent to the host alone, which relays it itself). Compiled only.
- **Mock:** sent like any other packet.

On receive, `OnEventReceived` builds a `Packet(receiver = local, sender, sequenceID, originalSender)` and calls every `IRealtimePacketListener`. `sender` is the actor number Photon's server stamped on the event. `originalSender` is the header field only when the packet came from the host; otherwise it is the sender. An event from an actor that is not in the player list is dropped.

### Traffic counter

`TrafficCounter` (`RealtimeService/.../Service/TrafficCounter.cs`, A-02) counts the bytes and packets each transport hands to the network per packet code (once per send call, the wire format with its 9-byte header; Photon's and Steam's own framing, acks and the relay's copies are not counted) and every game packet it receives. `multiplayer_perf` reports the rate per code over its sampling window (`traffic`).

### Ping

This game's own round trip, for the network metre (5.10), is read live through the optional `ILocalPing` (`RealtimeService`, `LocalPing.cs`): Photon's `LoadBalancingPeer.RoundTripTime` whenever connected (also out of a room), a Steam client's `QuickStatus().Ping` on its host connection (none on a Steam host). `12-config-and-diagnostics.md`, Diagnostics.

`PhotonPingServer` calls `PhotonService.Ping()` once per second while in a room. `Ping` reads the transport's own round-trip time (`LoadBalancingPeer.RoundTripTime`) and writes it into the local player's `PING` custom property, which Photon broadcasts as a property change, but only when it has moved by 10 ms or more since the last value published. No event is sent; the `PING` event code is still recognised and ignored.

## Steam

`SteamService` uses the Facepunch.Steamworks wrapper (2.4.1) that the game ships in `TotS_Data\Managed` and initialises itself (`TotS/PublishingPlatforms/Steam/SteamManager.cs`). The project references that DLL; nothing of Steam's is redistributed. The game does not use Steam networking or lobbies, so nothing collides. Everything runs under the game's own Steam app ID.

A room is two things:

- **A lobby**, which only makes the room findable. It is created `Invisible` (returned by searches, not shown to friends) and carries three data keys: `tots_mp_room` (the room name), `tots_mp_host` (the host's Steam ID) and `tots_mp_protocol`.
- **One relayed connection from each client to the host** (`SteamNetworkingSockets.CreateRelaySocket` / `ConnectRelay`), which carries everything else. Clients never connect to each other.

### Operations

- **`ConnectToServer`** — there is no server. It waits (up to 30 s) for the game to finish starting Steam, calls `InitRelayNetworkAccess` so the first room does not pay for the relay warm-up, and reports "connected". `IsConnected` is that flag plus `SteamClient.IsValid`. The layer never reports an unrequested disconnect, so `RealtimeConnectionController`'s reconnect/rejoin path does not run on Steam.
- **`CreateRoom`** — searches for a lobby with the same name and fails if one exists (lobby names are not unique, and two rooms with one name would split joiners); creates the lobby; opens the listen socket; only then writes the lobby data, so a room cannot be found before it answers. The host is actor 1.
- **`JoinRoom`** — searches lobbies worldwide for the name and protocol, enters the lobby, reads the host's Steam ID from its data and connects. On connecting it sends `Hello`; the join completes when the host's `Welcome` arrives, and fails on `Refuse`, a closed connection or 30 s without an answer. `RoomChangeType.Joined` is raised from the `Welcome`, with the host connection up, which is what `SyncPacketService` needs.
- **`LeaveRoom`** — closes the connections and leaves the lobby. A host first makes the lobby unjoinable and removes its name.
- **`JoinRandomRoom`** — always fails: rooms are joined by name.
- **Permanent failures** (`Result.PermanentFailure`, not retried by the controller): no room with that name (or only one of another mod version, or the player's own), a name already taken, a room hosted by this Steam account, and Steam not running.
- Lobbies hosted by the local Steam account are ignored by both searches. Steam's list can show a room for a short while after its host left it, and a host re-loading a save would otherwise be told the name is taken.

### Host and clients

The host owns the room's state and tells the clients:

- **Actor IDs** are handed out by the host, starting at 1 for itself, never reused within a room. **Unique IDs** are kept per Steam ID, so a player who comes back gets the same one. **`UserID`** is the Steam ID as text, taken from the connection's authenticated identity, never from what a client says.
- A client's `Hello` carries the protocol version and its name and colour. The host answers `Welcome` (the client's actor ID, the room, every player) and sends `PlayerJoined` to the others. A client that connects and says nothing for 15 s is dropped. A second connection from a Steam account already in the room replaces the first.
- When a client's connection closes, the host removes the player and sends `PlayerLeft`. When the host's connection closes, a client leaves the room (`RoomChangeType.Left`): **there is no host migration**.
- Name, colour and ping changes go to the host (`SetProperties`), who applies them and tells everyone, the sender included (`PlayerProperties`). Only the host can change room properties; of those only the player limit and open/closed exist.
- A client measures its ping to the host from Steam's own connection status once a second and publishes it when it has moved by 10 ms or more.

### Wire format

Game packets have the same 9-byte header as on Photon. Around them:

```
Steam message   [marker: 0 whole | 1 piece, more follow | 2 last piece][frame, or a piece of one]
Frame           [SteamMessageType][body]
Route           client -> host   [mode: targets | others | everyone][count + actor IDs, for targets][game packet]
Deliver         host -> client   [sender actor ID: int32][game packet]
```

- A client sends every game packet to the host as `Route`. The host forwards it as `Deliver`, stamped with the actor ID of the connection it arrived on, and processes it itself when it is among the recipients. So `Packet.Sender` is as trustworthy as on Photon, with the host in the role of Photon's server; the original-sender header is still honoured only on packets the host sent.
- A packet the local player sends to themselves is queued and handed over on the next `Update`.
- Frames over 256 KB are split into pieces and reassembled, because Steam refuses messages over 512 KB. Messages on a connection are reliable and ordered, so the pieces need no numbering. A frame over 64 MB gets its sender dropped.
- Each connection has an outbox. When Steam's send buffer is full (`LimitExceeded`) the rest waits for the next `Update`, so a transfer of any size goes through in order. The join snapshot no longer needs this: since G-03 it is deflated and sent in pieces of at most 16 KB above the transport, on both layers (`06-network-services.md`, Join handshake), so its pieces are never split here.

### Threading

Messages are read in `SteamService.Update` (`SocketManager.Receive` / `ConnectionManager.Receive`). Connection opened/closed reports come from the wrapper's callback loop; they are queued and run from `Update`, after the messages, so listeners are only ever called on the main thread.

## Extension points

- A transport is a `MonoBehaviour : IRealtimeLayer` placed on the child object in `Plugin.CreateRealtimeManager`, plus a value in `Configs.TransportType`.
- Steam invites and "Join game" (F-57) need `SteamFriends.OnGameLobbyJoinRequested` handled and a join by lobby ID; the lobby would also have to be `FriendsOnly` or `Public`.
- `MockRealtimeService` is the only layer that dispatches network-object callbacks.

## Known issues

- A Steam client has never run (hosting alone was seen on 2026-11-26). The first things to check with two accounts: that an `Invisible` lobby is returned by the name search, that the relayed connection opens, and how long a real save takes to arrive.
- Steam: a room's name is not a secret. Anyone running the mod could list the lobbies of the game's app ID and read it.
- Steam: `PlayerTtl` / rejoin-as-the-same-actor does not exist; a player who drops comes back as a new actor (with the same `UserID` and unique ID).

Nothing open in `BUGS.md`.
