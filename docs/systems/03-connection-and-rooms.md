# Connection and rooms

**Status:** state machine and room tracking are in place; what a reconnect should do when the room has gone is undecided. Untested in game since the fixes.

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
3. Calls the request up to `TotalRetries` (3) times, 1 s apart.

It tracks a `State` enum (`Disconnected` … `JoinedRoom`, `LeavingRoom`) for display, and remembers `m_RoomName` / `m_PreviousRoomName`.

On an unexpected disconnect it either calls `RejoinRoom()` (if it had a room) or `ReconnectToServer()`. Manual disconnects and kicks do not reconnect. Only one such recovery runs at a time: a further drop while it is running is left to that recovery's own retries.

### RoomManager / Room

`RoomManager` keeps a `Room` snapshot (`Name`, `PlayerCount`, `MaxPlayers`, `IsVisible`, `IsOpen`, `MasterClientId`, TTLs) and raises `RoomStatusChangedNetworkEvent` and `RoomPropertiesChangesNetworkEvent` on the `NetworkEvents<T>` bus.

`RoomProperties` is a sparse property bag: each setter flips a `HasX` flag so only changed fields are sent.

### Startup

`NetworkManager.Start` sets the local player's name (from config) and colour, then calls `Connection.ConnectToServer()` (skipped when `Multiplayer` / `Active` is `false`). Nothing else happens until the main menu patches create or join a room (see `08-session-flow.md`).

## Known issues

- `RejoinRoom` defaults to `createIfNotExists: true`. If the room has gone by the time a dropped client comes back, the client recreates it under the same name and becomes host of an empty room with whatever world it has loaded. Whether that is wanted is undecided (`BACKLOG.md` 4.4).
- `Room.PlayerCount` is not updated when players join (BUG-51), and the state stays `JoiningRoom` / `CreatingRoom` after a failed request (BUG-53).
- The `State` value is informational only. Automatic recovery is single-flight, but nothing guards against other overlapping requests (for example a menu action during a reconnect).
