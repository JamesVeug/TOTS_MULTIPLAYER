# Configuration and diagnostics

**Status:** config binds correctly and every entry is used. Detailed traces are opt-in; the overlay is always on.

## Key files

- `TOTS_Multiplayer/Configs.cs`
- `TOTS_Multiplayer/NetworkMetre.cs`
- `TOTS_Multiplayer/Example/Util/WDebug.cs`, `Example/BaseMonoBehaviour.cs`
- `RealtimeService/.../Service/RealtimeConfig.cs`

## Config entries (BepInEx config file)

| Section / key | Default | Used? |
|---|---|---|
| `Multiplayer` / `Active` | `true` | Yes — `false` turns off the Photon connection, the Multiplayer button and hosting on load |
| `Photon` / `Fixed Region` | `"USA, East"` | Yes, read once at plugin start |
| `Photon` / `Player Name` | `"Player"` | Yes, at connect |
| `Photon` / `Room Name` | empty, then a generated 8-character name | Yes — the room hosted on load and the room the Multiplayer button joins |
| `Photon` / `App Id` | empty (use the built-in app) | Yes, read once at plugin start |
| `Photon` / `Max Players` | `10` | Yes, when creating a room |
| `Debug` / `Spawn Test Bot` | `false` | Yes, when a world finishes loading (see `11-bots.md`) |
| `Debug` / `Trace Logging` | `false` | Yes — switches the detailed traces below on |

`Fixed Region` is restricted to the display names in the `regions` table and mapped to a Photon region code.

`Plugin.CreateRealtimeManager` copies these into a `RealtimeConfig` ScriptableObject together with 1-second empty-room and player TTLs. Commented-out properties in `Configs.cs` show the TTLs were meant to be configurable.

`Room Name` is generated on first run (and whenever it is empty or still the old shared default `My World`), so no two installs share a name by accident. Players who want to play together set the same name.

## Diagnostics

- **`NetworkMetre`** — a full-screen overlay canvas (sorting order 32767) with a legacy `Text` showing connection state, room name and player count, the player list, and each bot's state. Always visible.
- **Logging** — services and controllers log through `IRealtimeLayer.Log*`, which prefixes `[PhotonService][instanceID]`; that is how main-client and bot output are told apart. Every packet sent or received is still logged.
- **Trace logging** (`Debug` / `Trace Logging`, off by default):
  - `SaveGameManager_Patches` traces every step of the game's load operation, including one line per `LoadOperation.Update`.
  - `SaveExceptionLogging_Patches` is applied, logging exceptions that the game's save systems throw and the game swallows.
  - `PlayerManager_Patches` dumps the patched IL at startup.
  - `Plugin` adds a stack trace to its "active player changed" line.
  - `RemotePlayer` lists every component on a new remote hobbit and adds stack traces to its disable/destroy lines.

Runtime output goes to `$(TOTSPath)\BepInEx\LogOutput.log`.

## Known issues

- Installs that ran an older build have `Fixed Region = Asia` in their config file: the old default (`"us"`) was not in the acceptable-values list, so BepInEx stored the first entry instead. The corrected default only applies to a fresh config; everyone in a session must pick the same region.
- `NetworkMetre` takes its font from `TMP_Settings.defaultFontAsset.sourceFontFile`, which can be null in a player build; the overlay would then render nothing.
- Unless `Photon` / `App Id` is set, every install shares the built-in Photon app and its concurrent-user allowance.
