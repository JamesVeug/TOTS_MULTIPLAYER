# Transport layer

**Status:** two transports, chosen with the `Multiplayer` / `Transport` config entry; **Steam is the default and Photon is for testing** (the user, 2026-11-26, after the Photon licence check, `../reference/PHOTON-LICENCE.md`). Photon: connect, create/join room and custom packets are wired, with results and timeouts reported; everything in `TEST-RUNS.md` up to 2026-11-26 ran on it (two copies on one machine, test bots). Steam: **hosting alone seen on 2026-11-26** (one machine: the connection, a lobby created and closed, the Players tab, the room list's search, a join of a room nobody hosts refused); a client joining has never run: it needs two Steam accounts that own the game, on two machines (1.13). **Direct** (6.5, 2026-11-26): no service, the players' games connect to the host's address over UDP; **seen working on 2026-11-26** with two copies on one machine (the join and the host's world, movement, chat, the local network's room list, a rejoin by address, the host leaving, a wrong address). Steam and Direct share one host-relay protocol (`HostRelayLayer`), so Direct's runs also exercise most of a Steam client's code.

## Key files

- `UnityRealtimeNetworkService/RealtimeService/Online/RealtimeService/Scripts/Service/IRealtimeLayer.cs` — the contract.
- `UnityRealtimeNetworkService/RealtimeService/.../Service/` — `IPlayer`, `IRoom`, `Packet`, `PacketCodes`, `Authority`, `Result`, `ConnectionResult`, `RealtimeConfig`, listener interfaces.
- `UnityRealtimeNetworkService/PhotonServiceLayer/Photon/PhotonService.cs` — Photon implementation (in the submodule since 2026-12-09, shared with the Against the Storm mod; this mod gives it the App ID through `RealtimeConfig.AppId`).
- `UnityRealtimeNetworkService/PhotonServiceLayer/Photon/PhotonPingServer.cs`, `PhotonPlayer.cs`, `PhotonRoom.cs`, `Photon*Properties.cs`, `MyLoadBalancingClient.cs`.
- `UnityRealtimeNetworkService/HostRelayLayer/Relay/HostRelayService*.cs` — the host-relay protocol shared by Steam and Direct (6.5): an abstract `IRealtimeLayer` over five files (core, `Rooms`, `Host`, `Client`, `Packets`); `RelayPeer.cs`, `RelayPlayer.cs`, `RelayRoom.cs`, `RelayPlayerProperties.cs`, `RelayWire.cs`. Moved out of the Steam layer on 2026-11-26.
- `SteamServiceLayer/Steam/SteamService*.cs` — Steam on top of it: `Transport` (Steam's connections), `Rooms` (lobbies), `Browsing`.
- `UnityRealtimeNetworkService/DirectServiceLayer/Direct/DirectService*.cs` — Direct on top of it, with LiteNetLib 1.3.1 (MIT, NuGet; shipped with the mod, `THIRD-PARTY-NOTICES.txt`): `DirectService.cs` (connections, create, join), `Browsing` (the local network's rooms).
- `UnityRealtimeNetworkService/RealtimeService/.../Mock/MockRealtimeService.cs`, `MockRelayServer.cs` — in-memory implementation, not wired into the plugin.
- `UnityRealtimeNetworkService/Photon/` — Photon Realtime SDK (the parts a plugin needs).

## How it works

`IRealtimeLayer` hides the network provider. Everything above it (connection controller, managers, dispatcher, services) talks only to this interface and finds it with `GetComponentInChildren<IRealtimeLayer>()`.

Every operation answers with a `Result`. A layer makes one attempt per call; whether to ask again is up to `RealtimeConnectionController` (`03-connection-and-rooms.md`), which does not retry a failure the layer returned as `Result.PermanentFailure` (`IsPermanent`): one that asking again a second later would only get again, such as a room that does not exist. A new transport should mark its own such failures.

`Plugin.CreateRealtimeManager` reads `Multiplayer` / `Transport` once (or the test aid `--multiplayer-transport <name>` on the game's command line, which wins for that run, 6.5) and puts a `SteamService`, a `DirectService` or a `PhotonService` on the child object. The choice is kept in `Plugin.ActiveTransport` and cannot change until the game restarts: the setting (a dropdown in the Mods tab of the game's settings) only takes effect at the next start. Everyone in a session must use the same transport; a Photon room and a Steam room with the same name are unrelated.

| | Photon (testing) | Steam (default) | Direct |
|---|---|---|---|
| Needs | nothing beyond the mod | the game started through Steam; one Steam account per player | the host's address; over the internet the host forwards `Direct` / `Port` (UDP) |
| Room | Photon room, joined by name | Steam lobby found by name, plus a relayed connection to the host | named by the host's address (`192.168.1.20:7777`), joined by it |
| Who relays | Photon's server | the host (over Steam's relay network) | the host |
| `UserID` | the install's `Multiplayer` / `Player Id`: stable | the Steam ID: stable, vouched for by Steam | the install's `Multiplayer` / `Player Id`, as the client claims it (nothing vouches for it) |
| Room list | the region's public rooms | public lobbies worldwide | public rooms of the local network (a broadcast) |
| Test bot | yes | no (one Steam identity per process) | yes: a `DirectService` of its own connects to the room's address (seen 2026-11-26) |
| A client's drop (4.4) | reconnects (seen 2026-11-22) | reconnects: a connection Steam found broken (`ProblemDetectedLocally`), not one the host closed (`ClosedByPeer`); compiled, not run (BUG-83) | reconnects: a timeout or an unreachable network, not the host's close (seen 2026-11-26, BUG-83) |
| Host leaves | the room ends for everyone: Photon picks a new master client, and every client takes that as the host leaving and leaves the room (BUG-65, seen 2026-11-19) | the room ends for everyone | the room ends for everyone (seen 2026-11-26) |
| Limits | shared app: user cap, message size and rate | 512 KB per Steam message, handled by splitting | none of a service's |
| Join snapshot | deflated and sent in 16 KB pieces above the transport (`SnapshotTransfer`); seen 2026-11-19 | the same pieces | the same pieces; seen 2026-11-26 (synced 11.5-11.7 s after the join) |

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

`TrafficCounter` (`UnityRealtimeNetworkService/RealtimeService/.../Service/TrafficCounter.cs`, A-02) counts the bytes and packets each transport hands to the network per packet code (once per send call, the wire format with its 9-byte header; Photon's and Steam's own framing, acks and the relay's copies are not counted) and every game packet it receives. `multiplayer_perf` reports the rate per code over its sampling window (`traffic`).

### Ping

This game's own round trip, for the network metre (5.10), is read live through the optional `ILocalPing` (`RealtimeService`, `LocalPing.cs`): Photon's `LoadBalancingPeer.RoundTripTime` whenever connected (also out of a room), a Steam client's `QuickStatus().Ping` on its host connection (none on a Steam host). `12-config-and-diagnostics.md`, Diagnostics.

`PhotonPingServer` calls `PhotonService.Ping()` once per second while in a room. `Ping` reads the transport's own round-trip time (`LoadBalancingPeer.RoundTripTime`) and writes it into the local player's `PING` custom property, which Photon broadcasts as a property change, but only when it has moved by 10 ms or more since the last value published. No event is sent; the `PING` event code is still recognised and ignored.

## The host-relay protocol (Steam and Direct)

`HostRelayService` (`HostRelayLayer`, C# 7.3) is the `IRealtimeLayer` of every transport that has no server of its own: one player's game hosts. It was the inside of the Steam layer until 6.5 moved it out with its behaviour unchanged (its `Hello` gained one field, below), so that Direct, which can be tested with two copies on one machine, runs the same host and client code a Steam room does. A transport derives from it and supplies only its connections and how a room is found, through a few members: `TransportReceive` (hand over what arrived, from `Update`), `TransportSend` (one message, reliably or not: `Sent`, `Full`, `Failed`), `TransportClosePeer`, `TransportPing`, `TransportCloseRoom`, `LocalUserID`. It reports connections with `HostAddPeer` / `HostPeerConnected` / `HostPeerDisconnected` / `PeerReceived` on the host and `ClientBeginJoin` / `ClientConnectedToHost` / `ClientHostDisconnected` / `ClientAwaitWelcome` on a client, and starts a hosted room with `HostBeginRoom` / `HostRoomReady`.

### Host and clients

The host owns the room's state and tells the clients:

- **Actor IDs** are handed out by the host, starting at 1 for itself, never reused within a room. **Unique IDs** are kept per user ID, so a player who comes back gets the same one. **`UserID`**: the transport's word for who is connecting when it has one (Steam: the connection's authenticated Steam ID, never what a client says); otherwise the user ID the client's `Hello` claims (Direct). A claim equal to the host's own user ID is refused (two copies sharing one settings file).
- A client's `Hello` carries the protocol version, its user ID (protocol 2, 6.5) and its name and colour. A different protocol is refused by name. The host answers `Welcome` (the client's actor ID, the room, every player) and sends `PlayerJoined` to the others. A client that connects and says nothing for 15 s is dropped. A second connection from a user already in the room replaces the first.
- When a client's connection closes, the host removes the player and sends `PlayerLeft`. When the host closes its connection (it left the room or quit), a client leaves the room (`RoomChangeType.Left`): **there is no host migration**.
- **A client's drop (BUG-83, 4.4).** When a client's connection to the host dies rather than being closed by the host (the transport says which: `ClientHostDisconnected(why, permanent, connectionLost)`), the client reports it as Photon does: `Disconnected` (`ConnectionResult.Reason.ClientTimeout`) to the connection listeners first, then the room's `Left` (`LeaveCurrentRoomByDrop`), so `RealtimeConnectionController` starts its recovery instead of taking it for the host leaving. The layer stays "connected" (there is no server to lose), so the recovery's rejoin is a plain `JoinRoom`. For 120 s after the drop, a join of that room (by the host's name for it or the name the client joined by) is the recovery's: a host that cannot be reached, a room not found (Steam's list) or a refusal is not a permanent failure then (`IsRejoinAfterDrop`, `RetryableWhileRejoining`), since the network may still be away or the host may not have noticed yet; it is tried again until the recovery's 60 s are up. Before, a client's dropped connection read as the host leaving (4.3a's message) and no reconnect was tried, on Steam and Direct alike.
- **Room full.** A transport lets in one connection more than the room holds (`HostCanAdmit`): a player coming back after a drop may connect before the host has noticed their old connection die. The `Hello` decides: it first replaces the same user's earlier connection, then refuses the join if the room is still full (`The room is full.`). A host's refusal (`Refuse`: another protocol, the host's own user ID, the room full) is a permanent failure, not retried, except while rejoining after a drop.
- Name, colour and ping changes go to the host (`SetProperties`), who applies them and tells everyone, the sender included (`PlayerProperties`). Only the host can change room properties; of those only the player limit and open/closed exist.
- A client measures its ping to the host from the transport's own connection once a second and publishes it when it has moved by 10 ms or more.

### Wire format

Game packets have the same 9-byte header as on Photon. Around them:

```
Transport message  [marker: 0 whole | 1 piece, more follow | 2 last piece][frame, or a piece of one]
Frame              [RelayMessageType][body]
Hello              client -> host   [protocol: int32 = 2][user ID: string][name, colour, ping]
Route              client -> host   [mode: targets | others | everyone][count + actor IDs, for targets][game packet]
Deliver            host -> client   [sender actor ID: int32][game packet]
```

- A client sends every game packet to the host as `Route`. The host forwards it as `Deliver`, stamped with the actor ID of the connection it arrived on, and processes it itself when it is among the recipients. So `Packet.Sender` is as trustworthy as on Photon, with the host in the role of Photon's server; the original-sender header is still honoured only on packets the host sent.
- A packet the local player sends to themselves is queued and handed over on the next `Update`.
- Frames over 256 KB (`MaxChunkSize`) are split into pieces and reassembled. Messages on a connection are reliable and ordered, so the pieces need no numbering. A frame over 64 MB gets its sender dropped.
- Each connection has an outbox. When the transport's send buffer is full (`Full`) the rest waits for the next `Update`, so a transfer of any size goes through in order. The join snapshot no longer needs this: since G-03 it is deflated and sent in pieces of at most 16 KB above the transport (`06-network-services.md`, Join handshake), so its pieces are never split here.
- Unreliable packets (movement) go past the outbox: if the transport does not take one now, it is dropped.

### Threading

`Update` asks the transport for what arrived (`TransportReceive`), then runs the connection reports a transport queued with `Post` (Steam's callbacks come from the wrapper's loop), after the messages, so listeners are only ever called on the main thread.

## Steam

`SteamService` uses the Facepunch.Steamworks wrapper (2.4.1) that the game ships in `TotS_Data\Managed` and initialises itself (`TotS/PublishingPlatforms/Steam/SteamManager.cs`). The project references that DLL; nothing of Steam's is redistributed. The game does not use Steam networking or lobbies, so nothing collides. Everything runs under the game's own Steam app ID.

A room is two things:

- **A lobby**, which only makes the room findable. It is created `Invisible` (returned by searches, not shown to friends) and carries three data keys: `tots_mp_room` (the room name), `tots_mp_host` (the host's Steam ID) and `tots_mp_protocol`.
- **One relayed connection from each client to the host** (`SteamNetworkingSockets.CreateRelaySocket` / `ConnectRelay`), which carries the relay protocol. Clients never connect to each other.

### Operations

- **`ConnectToServer`** — there is no server. It waits (up to 30 s) for the game to finish starting Steam, calls `InitRelayNetworkAccess` so the first room does not pay for the relay warm-up, and reports "connected". `IsConnected` is that flag plus `SteamClient.IsValid`. A client's connection that Steam finds broken (`ConnectionState.ProblemDetectedLocally`: a timeout, the network gone) is a drop, and `RealtimeConnectionController`'s rejoin runs (BUG-83; compiled, not run: a Steam client needs a second account); one the host closed (`ClosedByPeer`) is the host leaving.
- **`CreateRoom`** — searches for a lobby with the same name and fails if one exists (lobby names are not unique, and two rooms with one name would split joiners); creates the lobby; opens the listen socket; only then writes the lobby data, so a room cannot be found before it answers. The host is actor 1. Seen 2026-11-26 (`TEST-RUNS.md`).
- **`JoinRoom`** — searches lobbies worldwide for the name and protocol, enters the lobby, reads the host's Steam ID from its data and connects. On connecting it sends `Hello`; the join completes when the host's `Welcome` arrives, and fails on `Refuse`, a closed connection or 30 s without an answer. `RoomChangeType.Joined` is raised from the `Welcome`, with the host connection up, which is what `SyncPacketService` needs. Only the refusal of a room nobody hosts has been seen.
- **`LeaveRoom`** — closes the connections and leaves the lobby. A host first makes the lobby unjoinable and removes its name.
- **`JoinRandomRoom`** — always fails: rooms are joined by name.

### Steam friends (F-57, backlog 5.11)

`SteamService.Friends.cs`, the layer's optional `IFriendInvites` (in the submodule's `RealtimeService`, game-free); the game's side is `FriendInvites.cs` (session flow, `08-session-flow.md`).

- **Join Game in the friends list:** while this game is in a room (hosting or joined) its rich presence has `connect` = `+connect_lobby <the room's lobby>` and `status` = "Playing together", cleared as it leaves (`UpdatePresence`, every update). The lobby stays `Invisible`: the rich presence is what offers the join, so a friend can join a private room too (its password is still asked).
- **Invites:** `OpenInviteDialog` opens Steam's overlay invite dialog for the lobby (`SteamFriends.OpenGameInviteOverlay`); false when the overlay is off for this game (a copy started outside the Steam client, as the harness starts them).
- **Three ways in, one path:** an invite accepted in Steam's chat (`OnGameLobbyJoinRequested`), Join Game on a friend (`OnGameRichPresenceJoinRequested`, the connect string parsed), and the game started by either (Steam puts `+connect_lobby <id>` on the command line, read in `Awake`, taken once Steam is connected). Each gives a lobby; its room name, host and protocol are read from its data (`Lobby.Refresh`, 8 s; seen answering at once for an `Invisible` lobby from outside it; when Steam gives nothing, the lobby is entered for a moment to read it). A room of this Steam account, another protocol, or no room name is a failed request with the reason in words. The result is a `FriendJoinRequest` (room name, friend's name, source, error) for the game to take (`TakeJoinRequest`, the latest wins).
- **Joining by lobby:** the resolved lobby is remembered with its room name, and `JoinRoom` with that name enters that lobby directly, with no search by name (taken once; a join by any other name searches as before).
- **Test aid:** `RequestFriendJoin(lobbyId, source, allowOwnAccount)` makes a request as Steam would (`multiplayer_friends {request}`); `allowOwnAccount` lets a room of this account through the resolution, so two copies on one machine (one account) run the path until the join refuses it.
- **Permanent failures** (`Result.PermanentFailure`, not retried by the controller): no room with that name (or only one of another mod version, or the player's own; not while rejoining after a drop), a name already taken, a room hosted by this Steam account, and Steam not running.
- Lobbies hosted by the local Steam account are ignored by both searches. Steam's list can show a room for a short while after its host left it, and a host re-loading a save would otherwise be told the name is taken.

## Direct

`DirectService` (6.5) carries the relay protocol over UDP with LiteNetLib (`NetManager`, reliable-ordered and unreliable delivery, its own round-trip time). No service, no account, no quota.

- **`ConnectToServer`** — nothing to connect to: ready at once.
- **`CreateRoom`** — listens on `Direct` / `Port` (7777; `RealtimeConfig.Port`). The room is **named by the host's address** on its network and the port (`DirectService.LocalAddress`: an IPv4 address of an adapter that is up, one with a gateway first; `127.0.0.1` with none), whatever name was asked for: that is what the others type, and what a rejoin after a drop asks for. A port in use is a permanent failure that says so. Connections must carry the key `TOTS.Multiplayer.Direct`; anything else knocking on the port is turned away (a different mod version is told why by the `Hello`'s protocol check instead).
- **`JoinRoom`** — the name is the host's address: `host`, `host:port` or `[ipv6]:port` (`TryParseAddress`; the default port when none is given). LiteNetLib tries for about 5 s; no answer, a refusal, an unknown name or an unreachable network is a permanent failure with the reason in words ("no answer from that address. Check the address, that the host is hosting, and on the internet that the host's port is open"; not while rejoining after a drop); seen 2026-11-26, failed in 6 s.
- **A drop** — in the room, LiteNetLib's `Timeout`, `HostUnreachable` or `NetworkUnreachable` is a drop (the game rejoins); `RemoteConnectionClose` is the host leaving. Both games time a silent connection out after 10 s (`DisconnectTimeout`).
- **Test aid** — `SimulateDrop(seconds, noticeSeconds)` (`multiplayer_test_drop`): a client's socket closes without a word (`NetManager.Stop(false)`), so the host times the player out with LiteNetLib's own timeout; LiteNetLib's loss simulation is compiled out of its release build, so the client's own timeout is reported by the layer after the same 10 s (or `noticeSeconds`, to come back before the host notices, as after a socket error). Until `seconds` have passed a join goes to an address nothing answers (`192.0.2.1`, RFC 5737), so it fails through LiteNetLib's own "no answer".
- **Room list** (`IRoomBrowser`, `DirectService.Browsing.cs`) — the local network's public rooms: a browsing game broadcasts `TOTSMP?` to the hosting port every 2 s (and asks `127.0.0.1` too, for a second copy on the same computer); a game hosting a public room answers `TOTSMP!` with its listing (players, limit, open, the listing's values). A room is listed under the address its answer came from, and dropped 6.5 s after its last answer. A host on another port, or beyond a router, is not found: it is joined by its address.
- **Closing** — a refusal's connection closes 1 s after it is sent, so the reason arrives first; leaving stops the `NetManager`, which tells every connection.
- **Identity** — nothing vouches for a client's user ID: it is the install's `Multiplayer` / `Player Id` as the client claims it. Anyone who can reach the port and knows a player's ID could take their place in the host's save records; a room password (5.9 part 2) is the guard.

## Extension points

- A transport is a `MonoBehaviour : IRealtimeLayer` placed on the child object in `Plugin.CreateRealtimeManager`, plus a value in `Configs.TransportType`. One with no server of its own derives from `HostRelayService` and supplies only its connections (Steam and Direct are the examples).
- Direct over the internet without a forwarded port needs NAT punch-through (LiteNetLib's `NatPunchModule`, with a rendezvous server someone runs) or UPnP: not done.
- Steam invites and Join Game (F-57, backlog 5.11): done, below (Steam friends).
- `MockRealtimeService` is the only layer that dispatches network-object callbacks.

## Known issues

- A Steam client has never run (hosting alone was seen on 2026-11-26; the relay protocol it would run was seen on Direct the same day). The first things to check with two accounts: that an `Invisible` lobby is returned by the name search, that the relayed connection opens, and how long a real save takes to arrive.
- Direct: the host's address is its local network's, so a player joining over the internet must be given the host's public address by hand (the host can look it up with any "what is my IP" site) and the port forwarded.
- Steam: a room's name is not a secret. Anyone running the mod could list the lobbies of the game's app ID and read it.
- Steam and Direct: `PlayerTtl` / rejoin-as-the-same-actor does not exist; a player who drops comes back as a new actor (with the same `UserID` and unique ID). The 60 s a dropped player is waited for (the user, 2026-11-29) is the recoveries' window (`RealtimeConnectionController.RecoveryWindowSeconds`), the same on every transport.
- Steam and Direct: a host whose game stops without closing its connections (a crash, a killed process) looks like a drop to the clients: they try to get back for 60 s, then are offered the save prompt's three choices (`SessionNotice`).
- **Photon's 60 s** (2026-11-29, seen in game the same day): `PlayerTTL` and `EmptyRoomTTL` are 60 s (`Plugin.CreateRealtimeManager`; the empty room too, since Photon removes a room with only inactive players after `EmptyRoomTTL`: seen). A dropped player's actor is kept inactive that long; the game is told `Left` at once (`OnPlayerLeftRoom`, `m_ReportedGone`; `ActivePlayers` no longer lists it) and the actor's final leave is not told again; it rejoins as that actor (join, `JoinFailedFoundInactiveJoiner`, `OpRejoinRoom`). **The host dropping** (its actor inactive, Photon switching the master client): each client leaves the room (`LeaveBecauseTheHostDropped`, the drop reported from `OnLeftRoom` before the room's `Left`, so the controller starts its recovery) and tries to rejoin for 60 s; a client's join that makes it the room's master (the host not back) is left quietly and refused (`ErrorHostNotInRoom`, retried); the host's recovery rejoins its kept actor and, should a client still be master, asks for the master role back. A host creating a room whose name a leftover room still has (`GameIdAlreadyExists`, kept 60 s after its players left) joins it and hosts it when it is its master (nobody active), its listing and size applied again; otherwise the name is in use.

Nothing open in `BUGS.md`.
