# Connection and rooms

**Status:** state machine and room tracking are in place; what a reconnect should do when the room has gone is undecided. Seen in game 2026-11-19 (G-04, `TEST-RUNS.md`): the player count with two players, a failed join leaving the state `Connected`, a request waiting for a running connect. Automatic recovery after a drop is untested.

## Key files

- `TOTS_Multiplayer/Example/RealtimeConnectionController.cs`
- `TOTS_Multiplayer/Example/RealtimeManager.cs`
- `TOTS_Multiplayer/Example/RoomManager/RoomManager.cs`, `Room.cs`, `RoomProperties.cs`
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

On an unexpected disconnect it either calls `RejoinRoom()` (if it had a room) or `ReconnectToServer()`. Manual disconnects and kicks do not reconnect. The rejoin creates the room only when this game hosted it (`m_HostedLastRoom`, set from `LocalPlayerIsHost` when a room is joined; G-21): a client whose host's room has gone stays connected and out of a room, in its world, instead of hosting a copy of the host's world. Only one such recovery runs at a time: a further drop while it is running is left to that recovery's own retries.

**The host leaving (BACKLOG 4.3a).** There is no host migration: when the host leaves, each client's layer leaves the room by itself (Photon's `LeaveBecauseTheHostLeft` on the master client switch, Steam's lost connection to the host; BUG-65) and the client carries on offline in its copy of the host's world, saves allowed. The controller tells this apart from a leave it asked for: `LeaveRoom` sets `LeavingRoom` first, so a `Left` that arrives while the state is still `JoinedRoom`, on a game that did not host the room (`m_HostedLastRoom`), is the room ending under it. It then forgets the room name (as `LeaveRoom` does, so a later reconnect does not try to rejoin it) and raises `RoomEndedByHost`. A drop of this game's own connection reports `Disconnected` first and raises nothing (4.4). `HostLeftNotice` (on the plugin's object) listens: when the game is in a world (or loading the host's), it waits until the player is free in the world (the game's `InGameState` is the current state: no dialogue, menu, cutscene or night) and shows "The host has left. You are now playing offline in a copy of their world." in the game's own modal (`ModalUI.Show` with a copy of the game's DLC popup, `DLCManager.m_DLCPurchasedModalTemplate`: the message in its first text, its Resume button saying OK and closing it, its Quit button hidden; this mod's own panel if the popup is not found). The OK button is selected for a gamepad. A join or host of another room, or the main menu, drops a notice not yet shown; in the main menu (a join still waiting for the host's world) nothing is shown. The network metre says "Offline: in no room" whenever this game is in no room. The status's `hostLeft` and `multiplayer_test_host_left_notice` show and test it (`13-control-tools.md`). Compiled; not yet seen in game.

### RoomManager / Room

`RoomManager` keeps a `Room` snapshot (`Name`, `MaxPlayers`, `IsVisible`, `IsOpen`, `MasterClientId`, TTLs, updated from room-property events) and raises `RoomStatusChangedNetworkEvent` and `RoomPropertiesChangesNetworkEvent` on the `NetworkEvents<T>` bus.

`Room.PlayerCount` is not part of the snapshot: it counts the layer's own player list (`IRoom.Players`, the same list as `ActivePlayers`), which both transports keep up to date on every join and leave. Photon raises no room-property change when a player joins, so the count kept from the join stayed at its first value (BUG-51). On Photon the list includes players who are inactive (dropped, within the player TTL). After the room is left the list is emptied, so `PreviousRoom.PlayerCount` reads 0.

`RoomProperties` is a sparse property bag: each setter flips a `HasX` flag so only changed fields are sent.

### Startup

`NetworkManager.Start` sets the local player's name (from config) and colour, then calls `Connection.ConnectToServer()` (skipped when `Multiplayer` / `Active` is `false`). Nothing else happens until the main menu patches create or join a room (see `08-session-flow.md`).

## Known issues

- A client that drops and rejoins the room (the automatic recovery) is treated like any join from inside a world: it is sent the host's world, which loads in place of its own (BUG-50's errors). Not run; what a client should do when its connection drops is `BACKLOG.md` 4.4.
- The `State` value is informational only. Connects and automatic recovery are single-flight, but nothing guards against other overlapping requests (for example a menu join while a recovery is rejoining).
