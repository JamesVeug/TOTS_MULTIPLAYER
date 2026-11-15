# Network players

**Status:** player list, host changes and property changes work for the main client.

This is the *network* view of a player (name, actor ID, host flag). The in-world hobbit is covered in `10-remote-players.md`.

## Key files

- `TOTS_Multiplayer/Example/PlayerManager/PlayerManager.cs`, `PlayerManager.Events.cs`
- `TOTS_Multiplayer/Example/PlayerManager/Player.cs`, `PlayerProperties.cs`
- `PhotonServiceLayer/Photon/PhotonPlayer.cs`, `PhotonPlayerProperties.cs`

## Three "Player" types

| Type | Meaning |
|---|---|
| `Photon.Realtime.Player` | Photon SDK actor |
| `RealtimeService.Scripts.IPlayer` (`PhotonPlayer`) | transport-neutral view: `UniqueID`, `UserID`, `ActorID`, `IsHost`, `IsLocal`, `Properties` |
| `RealtimeService.Player` | app-level snapshot kept by `PlayerManager`; adds `Color`, `Ping` |
| `TotS.Player` | the game's hobbit `MonoBehaviour` |

`RealtimeService.PlayerManager` and `TotS.PlayerManager` collide by name too; files alias them.

## Identifiers

- **ActorID** — Photon actor number. Changes if a player leaves and rejoins.
- **UserID** — Photon user ID; used as the key for per-player save data. **Not stable**: the plugin sets no `AuthValues.UserId`, so Photon issues a new one on every connection.
- **UniqueID** — small integer the host assigns per room and publishes as the `UID` custom property. Used to refer to players in synced data (for example chat history).

## How it works

`PlayerManager` implements `IPlayerChangedListener`:

- `OnPlayerListChanged` — rebuilds `Players` from scratch (fires when the local client joins a room) and raises `PlayerListChangedNetworkEvent`.
- `OnPlayerStatusChanged` — `Joined` / `Left` / `Inactive` for *other* players; raises `PlayerStatusNetworkEvent`.
- `OnHostStatusChanged` — updates `IsHost` flags; raises `PlayerHostChangedNetworkEvent`.
- `OnPlayerPropertiesChanged` — applies sparse property changes; raises `PlayerPropertiesChangedNetworkEvent`.

Changing your own properties goes the other way: `PlayerPropertiesChangedNetworkEvent.Broadcast(props)` → `NetworkEventDispatcher` → `IRealtimeLayer.SetLocalPlayerDetails`. The only caller today is the `!name` chat command.

`PlayerProperties` is a sparse bag like `RoomProperties`: `Name`, `UniqueID`, `UserID`, `IsActive`, `TextColor`, `Ping`.

## Known issues

- A client that joins a room gets `OnPlayerListChanged`, not a `Joined` event per existing player. Code that needs everyone present has to listen for `PlayerListChangedNetworkEvent` as well (remote-hobbit creation does).
- `PlayerStatusNetworkEvent` has only `Joined` and `Left`; a player going *inactive* is reported as `Joined`.
- `PlayerManager.Awake` calls `DontDestroyOnLoad` on a non-root object, which Unity ignores with a warning. BUG-33.
- The player name comes only from the BepInEx config; the config text promises a fallback to the save's hobbit name that is not implemented.
