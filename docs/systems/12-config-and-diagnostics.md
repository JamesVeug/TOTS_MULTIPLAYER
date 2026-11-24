# Configuration and diagnostics

**Status:** config binds correctly and every entry is used. Detailed traces are opt-in; the overlay is always on. Seen in game (`TEST-RUNS.md`): the entries in ModdingTools' Mods tab with `Transport` built as a dropdown, and the overlay.

## Key files

- `TOTS_Multiplayer/Configs.cs`
- `TOTS_Multiplayer/NetworkMetre.cs`
- `TOTS_Multiplayer/Example/Util/WDebug.cs`, `Example/BaseMonoBehaviour.cs`
- `RealtimeService/.../Service/RealtimeConfig.cs`

## Config entries (BepInEx config file)

| Section / key | Default | Used? |
|---|---|---|
| `Multiplayer` / `Active` | `true` | Yes — `false` turns off the connection, the Multiplayer button and hosting on load |
| `Multiplayer` / `Transport` | `Photon` | Yes, read once at plugin start: `Photon` or `Steam` (see `02-transport-layer.md`) |
| `Multiplayer` / `Player Id` | empty, then a generated GUID | Yes, at connect: the user ID Photon connects with, the key of the player's save data. Photon only (Steam uses the Steam ID) |
| `Multiplayer` / `Appearance Save` | empty | Yes, at each join: the save (its name in the save list, the file name without `.tots`) whose hobbit this player looks like in someone else's world; empty = the save Continue would load (G-08, `10-remote-players.md`, Appearance). Both transports |
| `Photon` / `Fixed Region` | `"USA, East"` | Yes, at every connect. A change moves the connection to the new region at once when the game is in no room, else once it is in none (5.9 part 3, `RegionSwitch`; `03-connection-and-rooms.md`, Regions). Photon only |
| `Photon` / `Player Name` | `"Player"` | Yes, at connect. Both transports |
| `Photon` / `Room Name` | empty, then a generated 8-character name | Yes — the room hosted on load and the room the Multiplayer button joins. Both transports |
| `Photon` / `Room Password` | empty (none) | Yes, at each join (5.9 part 2): the password the room this game hosts asks every joiner for, and the one this game offers when it joins; empty for none. Kept in plain text. Both transports (`06-network-services.md`, The room password) |
| `Photon` / `Public Room` | `false` | Yes (5.9 part 3): the rooms this game hosts are listed in the room list of their region (public) or found by name only (private); a room hosted now changes at once (`03-connection-and-rooms.md`, Public rooms and the room list). Both transports |
| `Photon` / `Everyone Goes To Bed` | `false` | Yes (A-13): in a room this game hosts, the day ends when every player is in bed (G-19's rule) instead of when the host goes to bed (G-23's); the host's clock carries it to every game, so a client's own setting does nothing; a room hosted now changes at once (`15-clock-and-weather.md`, The night). Also the Multiplayer menu's toggle. Both transports |
| `Photon` / `App Id` | empty (use the built-in app) | Yes, read once at plugin start. Photon only |
| `Photon` / `Max Players` | `10` | Yes, when creating a room. Both transports |
| `Debug` / `Spawn Test Bot` | `false` | Yes, when a world finishes loading, on the Photon transport only (see `11-bots.md`) |
| `Debug` / `Trace Logging` | `false` | Yes — switches the detailed traces below on |
| `Debug` / `Host Streams For Remote Hobbits` | `true` | Yes, when a remote hobbit is created, on the host only: `false` stops the host loading areas around remote hobbits (a test aid for areas the host has not loaded; `14-authority-and-areas.md`). Clients never stream for remote hobbits |

`Transport` is an enum entry (`Configs.TransportType`), which ModdingTools' Mods tab shows as a dropdown in the game's settings. The network layer is built once at plugin start, so a change takes effect when the game is next started; `Plugin.ActiveTransport` is the one actually in use. `Player Name`, `Room Name` and `Max Players` stay in the `Photon` section although both transports use them: renaming the section would discard every install's values, including its room name.

`Fixed Region` is restricted to the display names in the `regions` table (`Configs.PhotonRegions`, 18 since `ru` and `rue` were added in 5.9 part 3) and mapped to a Photon region code.

`Plugin.CreateRealtimeManager` copies these into a `RealtimeConfig` ScriptableObject together with 1-second empty-room and player TTLs. Commented-out properties in `Configs.cs` show the TTLs were meant to be configurable.

`Room Name` is generated on first run (and whenever it is empty or still the old shared default `My World`), so no two installs share a name by accident. Players who want to play together set the same name.

`Player Id` is generated on first run (and whenever it is empty) by `Configs.EnsurePlayerId`. It must differ between installs: Photon lets one actor per user ID into a room, and the host files per-player save data under it. A config file copied from another install carries that install's ID; emptying the entry makes a new one (and the player starts as a new player in every world). The harness's `game_launch` empties instance 2's when it equals instance 1's (`TESTING.md`). ModdingTools shows it in the Mods tab like every other entry.

## Diagnostics

- **`NetworkMetre`** — a full-screen overlay canvas (sorting order 32767) with a legacy `Text` showing connection state, room name and player count, the player list, and each bot's state. Always visible.
- **Logging** — services and controllers log through `IRealtimeLayer.Log*`, which prefixes `[PhotonService][instanceID]` or `[SteamService][instanceID]`; that is how main-client and bot output are told apart. Every packet sent or received is still logged.
- **Trace logging** (`Debug` / `Trace Logging`, off by default):
  - `SaveGameManager_Patches` traces every step of the game's load operation, including one line per `LoadOperation.Update`.
  - `SaveExceptionLogging_Patches` is applied, logging exceptions that the game's save systems throw and the game swallows.
  - `PlayerManager_Patches` dumps the patched IL at startup.
  - `Plugin` adds a stack trace to its "active player changed" line.
  - `RemotePlayer` lists every component on a new remote hobbit and adds stack traces to its disable/destroy lines.

Runtime output goes to `$(TOTSPath)\BepInEx\LogOutput.log`.

## Known issues

- Installs that ran an older build have `Fixed Region = Asia` in their config file: the old default (`"us"`) was not in the acceptable-values list, so BepInEx stored the first entry instead. The corrected default only applies to a fresh config; everyone in a session must pick the same region.
- `NetworkMetre` is drawn in the top-left corner, on top of the game's quest tracker (seen in game), and cannot be turned off (`BACKLOG.md` 0.5).
- `NetworkMetre` takes its font from `TMP_Settings.defaultFontAsset.sourceFontFile`, which can be null in a player build; the overlay would then render nothing.
- Unless `Photon` / `App Id` is set, every install shares the built-in Photon app and its concurrent-user allowance.
