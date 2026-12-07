# Configuration and diagnostics

**Status:** config binds correctly and every entry is used. Detailed traces are opt-in; the network metre shows what the player's `Network Metre` setting asks for (5.10, seen in game 2026-11-25). Seen in game (`TEST-RUNS.md`): the entries in ModdingTools' Mods tab in their order, with `Transport`, `Region`, `Max Players`, `Chat Key` and `Network Metre` built as dropdowns (5.7, 2026-11-26), and the metre in each of its modes.

## Key files

- `TOTS_Multiplayer/Configs.cs`
- `TOTS_Multiplayer/NetworkMetre.cs`
- `UnityRealtimeNetworkService/Framework/Util/WDebug.cs`, `UnityRealtimeNetworkService/Framework/BaseMonoBehaviour.cs`
- `UnityRealtimeNetworkService/RealtimeService/.../Service/RealtimeConfig.cs`

## Config entries (BepInEx config file)

In the order they are bound, which is the order ModdingTools' Mods tab lists them (5.7, below):

| Section / key | Default | Used? |
|---|---|---|
| `Multiplayer` / `Active` | `true` | Yes, read at start (`Configs.Multiplayer_Active`; the setting now is `Multiplayer_ActiveAfterRestart`, the status's `activeAfterRestart` when it differs). `false`: no patch is applied (BUG-45), so there is no Host Game or Multiplayer button, no Host Multiplayer, no save system of the mod; the connection is not made; the chat and the metre are hidden. The game plays, loads and saves as without the mod, keeping the mod's save block as it read it |
| `Photon` / `Player Name` | `"Player"` | Yes, at connect, and sent to the server (and room) a second after a change stops (`Configs.AfterTyping`, 5.7); also the Multiplayer menu's Your name. Both transports |
| `Photon` / `Room Name` | empty, then a generated 8-character name | Yes — the room Host Game (and Host Multiplayer) hosts; the Multiplayer menu's Room name, the room it joins. Both transports |
| `Photon` / `Room Password` | empty (none) | Yes, at each join (5.9 part 2): the password the room this game hosts asks every joiner for, and the one this game offers when it joins; empty for none. Kept in plain text. A change updates a hosted room's listing a second after it stops. Both transports (`06-network-services.md`, The room password) |
| `Photon` / `Public Room` | `false` | Yes (5.9 part 3): the rooms this game hosts are listed in the room list of their region (public) or found by name only (private); a room hosted now changes at once (`03-connection-and-rooms.md`, Public rooms and the room list). Both transports |
| `Photon` / `Max Players` | `10` | Yes, when creating a room: 2 to 10, a list (a dropdown in the Mods tab); a saved value above 10 becomes 10. A change reaches the live `RealtimeConfig` at once (5.7; it was read only at start). Both transports. At most 10 (decided by Claude, review): every hobbit's movement goes to every other game about 10 times a second through the host |
| `Photon` / `Everyone Goes To Bed` | `false` | Yes (A-13): in a room this game hosts, the day ends when every player is in bed (G-19's rule) instead of when the host goes to bed (G-23's); the host's clock carries it to every game, so a client's own setting does nothing; a room hosted now changes at once (`15-clock-and-weather.md`, The night). Also the Multiplayer menu's toggle. Both transports |
| `Multiplayer` / `Chat Key` | `Enter` | Yes, every frame (5.4): the key that opens the chat field while the player walks about in a room (`20-chat.md`). An Input System key, a dropdown in the Mods tab |
| `Multiplayer` / `Network Metre` | `On` | Yes, at every redraw of the metre (5.10): `Off` (the ping only), `On` (the ping, the room and its player count, the host), `Full` (also the connection state, every player with their ping, a Photon client's estimated delay to the host, the test bots). An enum entry, so a dropdown in the Mods tab; a change applies at once (its `SettingChanged` redraws) |
| `Multiplayer` / `Appearance Save` | empty | Yes, at each join: the save (its name in the save list, the file name without `.tots`) whose hobbit this player looks like in a world it has not been in; empty = the save Continue would load (G-08, `10-remote-players.md`, Appearance); the wardrobe then opens (1.12). Both transports |
| `Multiplayer` / `Transport` | `Steam` | Yes, read once at plugin start: `Steam`, `Direct` (6.5) or `Photon` (see `02-transport-layer.md`); the test aid `--multiplayer-transport <name>` on the game's command line wins for that run (`Configs.TransportOverride`); the test aid `--multiplayer-host` (6.7's spike, `21-headless-server.md`) hosts the configured room once a world has loaded. **Steam by default, Photon for testing** (the user, 2026-11-26, after 6.4's licence check): the dropdown lists Steam first; a settings file that has the entry keeps its value (the harness's `game_transport` switches instance 1, instances 2 and up are always Photon) |
| `Direct` / `Port` | `7777` | Yes, when a room is created on the Direct transport (6.5): the UDP port the host listens on, and the default port of an address typed without one; a change applies to the next room (`RealtimeConfig.Port`). A number entry: a text field in the Mods tab |
| `Photon` / `Region` | `"USA, East"` | Yes, at every connect. A change moves the connection to the new region at once when the game is in no room, else once it is in none (5.9 part 3, `RegionSwitch`; `03-connection-and-rooms.md`, Regions). Photon only. `Fixed Region` until 5.7: an install's value under the old key is taken over and the old key removed (`Configs.Migrate`) |
| `Photon` / `App Id` | empty (use the built-in app) | Yes, read once at plugin start. Photon only |
| `Multiplayer` / `Player Id` | empty, then a generated GUID | Yes, at connect: the user ID Photon connects with, the key of the player's save data. Photon only (Steam uses the Steam ID) |
| `Debug` / `Trace Logging` | `false` | Yes — switches the detailed traces below on |
| `Debug` / `Spawn Test Bot` | `false` | Yes, when a world finishes loading, on the Photon and Direct transports (see `11-bots.md`) |
| `Debug` / `Host Streams For Remote Hobbits` | `true` | Yes, when a remote hobbit is created, on the host only: `false` stops the host loading areas around remote hobbits (a test aid for areas the host has not loaded; `14-authority-and-areas.md`). Clients never stream for remote hobbits |

`Transport` is an enum entry (`Configs.TransportType`), which ModdingTools' Mods tab shows as a dropdown in the game's settings. The network layer is built once at plugin start, so a change takes effect when the game is next started; `Plugin.ActiveTransport` is the one actually in use. `Player Name`, `Room Name`, `Max Players` and the other room settings stay in the `Photon` section although both transports use them: installs have their values there, and the test harness writes `Photon` / `Room Name` and `Photon` / `Player Name` (and `Multiplayer` / `Transport`, `Debug` / `Spawn Test Bot`) by those names.

### The Mods tab (5.7)

ModdingTools lists every entry under "Multiplayer v<version>", in the order `Configs.InitializeConfigs` binds them, each labelled with its **key alone** (no section, no description: `reference/MODDINGTOOLS.md`, Settings UI). So the entries are bound in the order a player needs them: the switch, then what a session needs (name, room, password, public, region, max players, the night's rule), then preferences (chat key, metre, appearance), then what is set once (transport, App Id, player ID), then the development aids; and each key reads on its own (`Fixed Region` became `Region`). Every entry is shown, the development ones too: ModdingTools has no way to hide one. Descriptions are for the file (and other config managers) and say when a change applies.

A change made in the tab applies as the descriptions say: what a text entry sets off (the name sent to the server, a hosted room's listing) waits until the typing has stopped for a second, since the tab sets the entry at every keystroke; `Max Players` reaches the live `RealtimeConfig`; a region change made from the pause menu (the game paused) completes there (BUG-81). A key renamed keeps an install's value: `Configs.Migrate` reads it from BepInEx's orphaned entries (the file's values nothing has bound) and removes the old key.

`Region` is restricted to the display names in the `regions` table (`Configs.PhotonRegions`, 18 since `ru` and `rue` were added in 5.9 part 3) and mapped to a Photon region code.

`Plugin.CreateRealtimeManager` copies these into a `RealtimeConfig` ScriptableObject together with 60-second empty-room and player TTLs (1 s until 2026-11-29: a dropped player is waited for 60 s on every transport, the user's decision). Commented-out properties in `Configs.cs` show the TTLs were meant to be configurable.

`Room Name` is generated on first run (and whenever it is empty or still the old shared default `My World`), so no two installs share a name by accident. Players who want to play together set the same name.

`Player Id` is generated on first run (and whenever it is empty) by `Configs.EnsurePlayerId`. It must differ between installs: Photon lets one actor per user ID into a room, and the host files per-player save data under it. A config file copied from another install carries that install's ID; emptying the entry makes a new one (and the player starts as a new player in every world). The harness's `game_launch` empties instance 2's when it equals instance 1's (`TESTING.md`). ModdingTools shows it in the Mods tab like every other entry.

## Diagnostics

- **`NetworkMetre`** (5.10) — a small panel in the top-right corner (screen-space canvas, sorting order 32767, scaled with the screen's height from 1080 lines), clear of the game's tale tracker (top left), clock (bottom left) and prompts (bottom right), and of the Lorebook's tabs: a TextMesh Pro text in the game's default font asset (the name tags' font) with a dark outline, on a faint dark band sized to the text. What it shows is the `Network Metre` setting, read at each redraw: every mode starts with this game's ping (`Ping 42 ms`, the number green to 120 ms, amber to 250, red above; "Not connected", "Reconnecting…", "Ping …" (Off, not measured yet) or, on a Steam host, "Hosting" when there is no number); `On` adds the room (`Room NAME (2/10)`) and the host (`Host: NAME` or `You are the host`), or "Reconnecting…" out of the room while reconnecting; `Full` adds the connection state and transport, a Photon client's estimate of its delay to the host (its own round trip plus the host's published one, both through the server: shown in Full only, decided by Claude, review), every player with their marks (host, you, away) and published ping (the local one live), and each test bot's state. Names are shown as typed (`<noparse>`). The text is rebuilt four times a second and set only when it changed. Hidden while multiplayer is off in the settings, offline (in no room and not reconnecting to one, `hiddenBecause` "offline: in no room"; the user, 2026-12-08: it said "Offline: in no room" there, in every mode, also in the main menu and a world played alone) and while this game plays a cutscene or the night (`CutsceneSync.LocalHoldsPlayer`, as the name tags). `multiplayer_status` `metre` reports it.
- **This game's ping** comes from the layer's optional `ILocalPing` (`RealtimeService`, `LocalPing.cs`): Photon's round trip to its server (`LoadBalancingPeer.RoundTripTime`, read live, in a room or not), a Steam client's to its host (`QuickStatus().Ping` on its host connection; -1 on the host, which has no peer of its own). The published `PING` player property (`02-transport-layer.md`, Ping) is unchanged and is what other players' pings in Full show.
- **Logging** — services and controllers log through `IRealtimeLayer.Log*`, which prefixes `[PhotonService][instanceID]` or `[SteamService][instanceID]`; that is how main-client and bot output are told apart. Every packet sent or received is still logged.
- **Trace logging** (`Debug` / `Trace Logging`, off by default):
  - `SaveGameManager_Patches` traces every step of the game's load operation, including one line per `LoadOperation.Update`.
  - `SaveExceptionLogging_Patches` is applied, logging exceptions that the game's save systems throw and the game swallows.
  - `PlayerManager_Patches` dumps the patched IL at startup.
  - `Plugin` adds a stack trace to its "active player changed" line.
  - `RemotePlayer` lists every component on a new remote hobbit and adds stack traces to its disable/destroy lines.

Runtime output goes to `$(TOTSPath)\BepInEx\LogOutput.log`.

## Known issues

- Installs that ran an older build have `Fixed Region = Asia` (now `Region`) in their config file: the old default (`"us"`) was not in the acceptable-values list, so BepInEx stored the first entry instead. The corrected default only applies to a fresh config; everyone in a session must pick the same region.
- The metre sits above the game's own menus and modals (as before 5.10); in its corner nothing of the game's was seen under it (the world, the Lorebook, the host-left notice, the main menu). The game's photo mode was not checked.
- Unless `Photon` / `App Id` is set, every install shares the built-in Photon app and its concurrent-user allowance.
