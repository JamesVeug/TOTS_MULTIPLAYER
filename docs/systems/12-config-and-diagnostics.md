# Configuration and diagnostics

**Status:** config binds correctly; one entry (`Room Name`) is unused. Diagnostics are always on.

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
| `Photon` / `Room Name` | `"My World"` | **No** — rooms get random names |
| `Photon` / `Max Players` | `10` | Yes, when creating a room |
| `Debug` / `Spawn Test Bot` | `false` | Yes, when a world finishes loading (see `11-bots.md`) |

`Fixed Region` is restricted to the display names in the `regions` table and mapped to a Photon region code.

`Plugin.CreateRealtimeManager` copies these into a `RealtimeConfig` ScriptableObject together with a hardcoded Photon AppId and 1-second empty-room and player TTLs. Commented-out properties in `Configs.cs` show AppId and TTLs were meant to be configurable.

## Diagnostics

- **`NetworkMetre`** — a full-screen overlay canvas (sorting order 32767) with a legacy `Text` showing connection state, room name and player count, the player list, and each bot's state. Always visible.
- **Logging** — services and controllers log through `IRealtimeLayer.Log*`, which prefixes `[PhotonService][instanceID]`; that is how main-client and bot output are told apart. Many patches and save-data methods log letter breadcrumbs (`"A"`, `"B"`, …).
- **`SaveGameManager_Patches`** — traces every step of the game's load operation.
- **`PlayerManager_Patches`** — dumps the patched IL at startup.
- **`Plugin`** — logs a stack trace whenever the game's active player changes.

Runtime output goes to `$(TOTSPath)\BepInEx\LogOutput.log`.

## Known issues

- Installs that ran an older build have `Fixed Region = Asia` in their config file: the old default (`"us"`) was not in the acceptable-values list, so BepInEx stored the first entry instead. The corrected default only applies to a fresh config; everyone in a session must pick the same region.
- BUG-34 — log volume: `LoadOperation.Update` logs every tick during a load.
- `NetworkMetre` takes its font from `TMP_Settings.defaultFontAsset.sourceFontFile`, which can be null in a player build; the overlay would then render nothing.
- The Photon AppId is compiled in. Every install shares one Photon app and its concurrent-user allowance.
