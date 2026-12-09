# Network players

**Status:** player list, host changes and property changes are wired for the main client and for bots.

This is the *network* view of a player (name, actor ID, host flag). The in-world hobbit is covered in `10-remote-players.md`.

## Key files

- `UnityRealtimeNetworkService/Framework/PlayerManager/PlayerManager.cs`, `PlayerManager.Events.cs`
- `UnityRealtimeNetworkService/Framework/PlayerManager/Player.cs`, `PlayerProperties.cs`
- `UnityRealtimeNetworkService/PhotonServiceLayer/Photon/PhotonPlayer.cs`, `PhotonPlayerProperties.cs`
- `SteamServiceLayer/Steam/SteamPlayer.cs`, `SteamPlayerProperties.cs`

## Three "Player" types

| Type | Meaning |
|---|---|
| `Photon.Realtime.Player` | Photon SDK actor |
| `RealtimeService.Scripts.IPlayer` (`PhotonPlayer`, `SteamPlayer`) | transport-neutral view: `UniqueID`, `UserID`, `ActorID`, `IsHost`, `IsLocal`, `Properties` |
| `RealtimeService.Player` | app-level snapshot kept by `PlayerManager`; adds `Color`, `Ping` |
| `TotS.Player` | the game's hobbit `MonoBehaviour` |

`RealtimeService.PlayerManager` and `TotS.PlayerManager` collide by name too; files alias them.

## Identifiers

- **ActorID** — Photon actor number; on Steam a number the host hands out. Changes if a player leaves and rejoins.
- **UserID** — the key for per-player save data, the same in every session. On Photon it is the install's `Multiplayer` / `Player Id` (a GUID generated on first run and kept in the config), which `PhotonService.ConnectToServer` sets as `AuthValues.UserId`; a bot's is `<Player Id>-bot<n>`. On Steam it is the player's Steam ID, and the config entry is not used. Photon lets one actor per user ID into a room, so two installs sharing a config file cannot play together until one empties its `Player Id` (seen 2026-11-19: the join fails with 32746 and the log says why). Seen stable in game across a game restart, a client leaving and rejoining, and the host leaving and hosting again (`TEST-RUNS.md`, 2026-11-19).
- **UniqueID** — small integer the host assigns per room (on Photon published as the `UID` custom property, on Steam sent in the host's player records). Used to refer to players in synced data (for example chat history).

## How it works

`PlayerManager` implements `IPlayerChangedListener`:

- `OnPlayerListChanged` — rebuilds `Players` from scratch (fires when the local client joins a room) and raises `PlayerListChangedNetworkEvent`.
- `OnPlayerStatusChanged` — `Joined` / `Left` / `Inactive` for *other* players; raises `PlayerStatusNetworkEvent`, whose `EventType` has the same three (BUG-48, fixed in G-21: `Inactive` used to be reported as `Joined`). On Photon a player whose connection drops is kept by Photon for the room's player TTL (60 s since 2026-11-29) but reported `Left` at once (`PhotonService.OnPlayerLeftRoom`), so nothing waits on them; they rejoin as the kept actor. Until 2026-11-29 (a 1 s TTL) they were `Inactive` first: seen with a killed process, inactive 8 s after the kill, gone 1 s later.
- `OnHostStatusChanged` — updates `IsHost` flags; raises `PlayerHostChangedNetworkEvent`.
- `OnPlayerPropertiesChanged` — applies sparse property changes; raises `PlayerPropertiesChangedNetworkEvent`.

Changing your own properties goes the other way: `PlayerPropertiesChangedNetworkEvent.Broadcast(props)` → `NetworkEventDispatcher` → `IRealtimeLayer.SetLocalPlayerDetails`. The only caller today is the `!name` chat command.

`PlayerProperties` is a sparse bag like `RoomProperties`: `Name`, `UniqueID`, `UserID`, `IsActive`, `TextColor`, `Ping`.

## Known issues

- A client that joins a room gets `OnPlayerListChanged`, not a `Joined` event per existing player. Code that needs everyone present has to listen for `PlayerListChangedNetworkEvent` as well (remote-hobbit creation does).
- The player name comes only from the BepInEx config; the config text promises a fallback to the save's hobbit name that is not implemented.
