# Connection and rooms

**Status:** state machine and room tracking are in place; what a reconnect should do when the room has gone is undecided. Seen in game 2026-11-19 (G-04, `TEST-RUNS.md`): the player count with two players, a failed join leaving the state `Connected`, a request waiting for a running connect. Automatic recovery after a drop is untested.

## Key files

- `UnityRealtimeNetworkService/Framework/RealtimeConnectionController.cs`
- `UnityRealtimeNetworkService/Framework/RealtimeManager.cs`
- `UnityRealtimeNetworkService/Framework/RoomManager/RoomManager.cs`, `Room.cs`, `RoomProperties.cs`
- `TOTS_Multiplayer/NetworkManager.cs` — kicks off the initial connection.

## How it works

### RealtimeManager

Singleton façade (`RealtimeManager.Instance`). In `Awake` it looks up its sibling components and registers them as listeners on the `IRealtimeLayer`:

| Component | Registered as |
|---|---|
| `PlayerManager` | player listener |
| `RealtimeConnectionController` | connection listener + room listener |
| `RoomManager` | room listener |
| `NetworkObjectCollection` | network-object listener |

It exposes `Connection`, `CurrentRoom`, `LocalPlayer`, `HasJoinedRoom`, `RealtimeConfig`.

### RealtimeConnectionController

Wraps layer calls in `SendRequest`, which:

1. Connects first if the request needs a connection and there isn't one.
2. Joins the remembered room first if the request needs a room.
3. Sends the request; when it fails and the caller allowed retrying, sends it again, up to `TotalRetries` (3) times in all, 1 s apart. A failure the layer marks permanent (`Result.IsPermanent`: no such room, the name is taken, the room is full or closed) is not retried, and there is no pause after the last attempt.
4. After a failure, sets the state from what the layer has now: `JoinedRoom` if in a room, else `Connected` or `Disconnected`. Before (BUG-53) a failed join or create left `JoiningRoom` / `CreatingRoom`, because no layer event follows a failed request.

**One connect at a time.** `ConnectToServer` / `ReconnectToServer` succeed at once when already connected, and while a connect is running every further call (including the connect step of `SendRequest`) waits for that one and gets its result, through a `UniTaskCompletionSource`. Before (BUG-46) a second connect replaced the layer's client under the first; ModdingTools' Auto Continue could do that at boot by hosting before `NetworkManager`'s connect had finished.

It tracks a `State` enum (`Disconnected` … `JoinedRoom`, `LeavingRoom`) for display, and remembers `m_RoomName` / `m_PreviousRoomName`. A request sets its own state (`CreatingRoom`, `JoiningRoom`, …) before each attempt; leaving a room sets `Connected` (Photon reads as not connected for a moment while it goes back to its master server; a real disconnect reports itself).

**Recovery after a drop (BACKLOG 4.4).** On an unexpected disconnect (not manual, not a kick) `RecoverConnection` goes back into the room this game was in, or back onto the server when it was in none. It tries for `RecoveryWindowSeconds` (60 s: a router restart takes about a minute), one attempt at a time with pauses of 1, 2, 3, 5, 8 and then 10 s. A client rejoins with `JoinRoom` and never creates the room (`m_HostedLastRoom`, set from `LocalPlayerIsHost` when a room is joined; G-21): a refusal for good (`Result.IsPermanent`: the room does not exist, because its host left meanwhile, or is full or closed) stops it at once (`RoomGone`). The host rejoins its room (`JoinRoom` with create: as the same actor while Photon keeps it inactive) or creates it again once it has gone; what the clients do meanwhile is 4.4's case 4, below. A client back in the room is a fresh join to the services: the join handshake sends it the host's world, which loads in place of its own (as any join from inside a world); on the host it went as a leaver and comes back from its record (G-21). Outcomes (`RecoveryOutcome`): `Rejoined`, `Reconnected`, `RoomGone`, `GaveUp` (out of the room for good: the room name is forgotten), `Cancelled` (the player left the room, quit to the menu, or started another join or host: `CancelRecovery`, from `LeaveRoom`, `JoinRoom` and `CreateRoom`). It raises `RecoveryStarted` and `RecoveryEnded`; `LastRecovery`, `RecoveryTries`, `RecoveryLastError` and the times are kept for the status's `recovery`. While a client is trying to get back it still counts as a client (`RejoiningAsClient`: `HostSaves.ClientInRoom`, no saves, G-20). Only one recovery runs at a time: a further drop while it is running is left to its own tries. **Steam and Direct** (the host-relay transports, BUG-83, 2026-11-26; **decided by the user 2026-11-26**, "add reconnect if possible": 4.4's case 5 assumed a Steam client could not tell its dropped connection from the host leaving, so it tried no reconnect; the transports do tell them apart): a client's connection that died (Steam's `ProblemDetectedLocally`, LiteNetLib's timeout or unreachable network) is reported as a drop first and the room left after it, as on Photon, so the client rejoins by the room's name; one the host closed is the host leaving (4.3a, case 5's save prompt still to come). A host has no server connection to lose; its clients' connections time out one by one. Seen on Direct on 2026-11-26 (`TEST-RUNS.md`); Steam's is compiled, not run. Seen in game on 2026-11-22 on Photon (`TEST-RUNS.md`): a client's 5 s drop rejoined after one try and resynced, a 90 s one gave up after 53.8 s, and one whose host left meanwhile stopped at the first refusal.

**The host leaving (BACKLOG 4.3a).** There is no host migration: when the host leaves, each client's layer leaves the room by itself (Photon's `LeaveBecauseTheHostLeft` on the master client switch, Steam's lost connection to the host; BUG-65) and the client is asked whether to save its copy of the host's world before it goes to the main menu (4.4 case 5, below). The controller tells this apart from a leave it asked for: `LeaveRoom` sets `LeavingRoom` first, so a `Left` that arrives while the state is still `JoinedRoom`, on a game that did not host the room (`m_HostedLastRoom`), is the room ending under it. It then forgets the room name (as `LeaveRoom` does, so a later reconnect does not try to rejoin it) and raises `RoomEndedByHost`. A drop of this game's own connection reports `Disconnected` first and raises nothing (4.4; the Photon layer and the host-relay layers raise a drop's `Left` after the disconnect, `02-transport-layer.md`).

**What the player is told (`SessionNotice`, 4.3a and 4.4),** on the plugin's object. **A client out of the room always gets the prompt** (the user, 2026-11-29): the host left (from `RoomEndedByHost` or a client's recovery ending `RoomGone`), a recovery that gave up, a resync that failed, a removal (5.5). It says why ("The host has left.", "Could not reconnect to the host.", ...), then "Your copy of the world is saved as one of your own saves first.", with **Save and play offline** (selected), **Save and quit to menu** and **Save and exit game**, in the game's DLC popup (its Resume and Quit buttons and a copy of Resume, each answering through a listener of its own, the popup's own calls switched off, laid out in a row with left and right linking them). Each runs the pause menu's save (`TotsGameStates.SaveGame`: a new file named after the hobbit and the date, which the game numbers rather than write over a file of that name) and waits for it, then plays on, goes to the main menu (`TotsGameStates.RestartGame`, the Lorebook's quit) or closes the game (`TotsGameStates.ExitGame`). **A host whose recovery gave up**: "Could not reconnect. The other players can no longer reach your world." with **Save** (saved, then played on offline). Messages with OK: a host back in its room ("Reconnected. Your room is open again."), hosting from the pause menu (5.8). One is queued only when the game is in a world (or loading one); it waits until the player is free in the world (the current state is the game's `InGame` or, when walking about, its `Interaction` state's `Default`: not the backpack, map, a dialogue, a cutscene or the night) and shows in the game's own modal (`ModalUI.Show` with a copy of the game's DLC popup, `DLCManager.m_DLCPurchasedModalTemplate`: the message in its largest text that is on, `PromptText` (its `HeadingText` is off and emptied), its Resume button saying OK and closing it, its Quit button hidden; this mod's own panel if the popup is not found), the OK button selected for a gamepad. One waits at a time (the latest); a join or host of another room after it was queued, or the main menu, drops one not yet shown. While a recovery from a room runs in a world, a banner across the top of the screen says "Connection lost. Reconnecting…" (this mod's own overlay, no button and no input taken, not the game's modal: it stays up through the world reload that follows a client's rejoin); a client back in the room shows "Reconnected. Loading the host's world…" until its join handshake is `Synced` (or fails, or 150 s pass); any other outcome hides it. The network metre says "Offline: in no room" whenever this game is in no room. The status's `notices`, `multiplayer_test_notice` (queue each message, dismiss, the banner) and `multiplayer_test_drop` show and test it (`13-control-tools.md`). Seen in game on 2026-11-22 (`TEST-RUNS.md`): the host-left, gave-up and room-gone messages, the banner, nothing on the player's own leave.

**The host's drop (4.4 case 4): no host migration** (decided by the user 2026-11-29, replacing the migration on Photon decided 2026-11-22: Photon is for testing only since 2026-11-26). **The others wait 60 s for it** (the user, 2026-11-29): on every transport each client treats the host's drop as its own and its recovery tries to get back into the room for 60 s; the host's recovery gets its room back (on Photon rejoining its kept actor, `02-transport-layer.md`), the clients rejoin and reload its world, and the host is told "Reconnected. Your room is open again." After 60 s the clients get the prompt and the host its Save (on Direct the host's game does not see its own drop: each client times out on it and leaves, and it plays on hosting; Steam's host side not tried). Seen on Photon 2026-11-29: a 15 s drop came back (the client's first rejoin refused while the host was away); a 90 s one gave both prompts.

### RoomManager / Room

`RoomManager` keeps a `Room` snapshot (`Name`, `MaxPlayers`, `IsVisible`, `IsOpen`, `MasterClientId`, TTLs, updated from room-property events) and raises `RoomStatusChangedNetworkEvent` and `RoomPropertiesChangesNetworkEvent` on the `NetworkEvents<T>` bus.

`Room.PlayerCount` is not part of the snapshot: it counts the layer's own player list (`IRoom.Players`, the same list as `ActivePlayers`), which both transports keep up to date on every join and leave. Photon raises no room-property change when a player joins, so the count kept from the join stayed at its first value (BUG-51). On Photon the list includes players who are inactive (dropped, within the player TTL). After the room is left the list is emptied, so `PreviousRoom.PlayerCount` reads 0.

`RoomProperties` is a sparse property bag: each setter flips a `HasX` flag so only changed fields are sent.

### Public rooms and the room list (BACKLOG 5.9 part 3)

A room is **private** by default (Photon `IsVisible = false`: found by its name only, never by random matchmaking) or **public** with `Photon` / `Public Room` on (listed). `RoomListings` (`RoomBrowsing.cs`) builds the layer's `HostedRoomListing` from the config (public or not, and three short values every room list shows: `h` the host's player name, `pw` "1" with a room password, `v` the mod's version) and gives it to the layer (`IRoomBrowser.SetHostedRoomListing`) at plugin start and at every change of `Public Room`, `Room Password` or `Player Name` (their `SettingChanged`, so a change in the Mods tab or the menu counts). The layer uses it for every room it creates, and a room this game hosts takes a change at once: Photon sets the room's `IsVisible` and custom properties (listed in the lobby); Steam sets the lobby's data. The players in the room are not disturbed (seen 2026-11-23).

Browsing (`IRoomBrowser.StartBrowsing` / `StopBrowsing`, `GetListedRooms`; the multiplayer menu's Open rooms): **Photon** joins its default lobby, which sends the region's visible rooms and then their changes (`ILobbyCallbacks.OnRoomListUpdate`; a room removed or turned private leaves the list); a join or create from the lobby leaves it. **Steam** (never run) asks the lobby search for lobbies with `tots_mp_public` = "1" every 5 s, worldwide, skipping its own and other wire versions. `IRoomBrowser.CurrentRoomListed` says whether the room this game is in is listed (the status's `room.isVisible`).

While the lobby join is under way (Photon `JoiningLobby`, the moment the menu opens), Photon refuses a room operation ("not ready"); `PhotonService.CreateRoom`, `JoinRoom` and `JoinRandomRoom` wait for the lobby's answer first (`WaitForLobbyJoinToEnd`, BUG-77: a Join pressed as the menu opened failed).

Photon delivers a room's property change in the same event as a player's, with target actor 0. `PhotonService.OnEventReceived` used to take it for a player's and passed a null player to `PlayerManager`, which threw (BUG-76, found by the first live listing change, fixed 2026-11-23); it now leaves a room's change to `OnRoomPropertiesUpdate`.

### Regions (Photon, BACKLOG 5.9 part 3)

Rooms are per region, so a host and its players must be in the same one. The connection uses `RealtimeConfig.FixedRegion`, set from `Photon` / `Region` (`Fixed Region` until 5.7) at plugin start (the test bot shares the object). `RegionSwitch` (`RoomBrowsing.cs`) changes it without a restart: when the entry changes (the menu's region picker, the Mods tab, `multiplayer_configure region`) and the game is in no room, it stops browsing, disconnects (`DisconnectFromServer`, a manual disconnect, so no recovery starts) and connects again in the new region; in a room nothing changes until the game is in none (the next time the multiplayer menu opens, or the pause menu's Host Multiplayer is pressed, `RegionSwitch.Pending`), since the room would be lost. A recovery after a drop (4.4) uses the region the connection used.

Region pings (`IRegionPinger`, `PhotonService.Browsing.cs`): a second, short-lived `LoadBalancingClient` connects to Photon's name server only, gets the regions the app may use and pings each with the SDK's `RegionHandler` (on worker threads; results taken on the main thread; given up after 30 s); the main connection is not touched. A region that does not answer reports -1. The app offers 17 regions (`ru` and `rue` were added to the table on 2026-11-23); "Chinese Mainland" (`cn`) needs Photon's Chinese name server, so the picker shows it as not offered.

### Startup

`NetworkManager.Start` sets the local player's name (from config) and colour, then calls `Connection.ConnectToServer()` (skipped when `Multiplayer` / `Active` is `false`). Nothing else happens until the main menu patches create or join a room (see `08-session-flow.md`).

## Known issues

- A client that drops and rejoins the room (the automatic recovery, 4.4) is treated like any join from inside a world: it is sent the host's world, which it loads from the main menu after quitting its own (BUG-80). Seen 2026-11-25 (`TEST-RUNS.md`, BUG-80): a 5 s drop, rejoined after 4.9 s, synced 12.2 s later, no exception.
- The `State` value is informational only. Connects and automatic recovery are single-flight, but nothing guards against other overlapping requests (for example a menu join while a recovery is rejoining).
