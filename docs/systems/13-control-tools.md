# Control tools (for AI agents)

**Status:** nine tools, registered with TOTS_Control when it is installed. Seen working in game on Photon (`TEST-RUNS.md`, 2026-11-19): status, host, leave, configure, bot spawn and removal, and a join refused or failing as it should. A join that succeeds was seen on 2026-11-19 from a second game instance on port 8766 (`TESTING.md`), and the client loaded the host's world. `multiplayer_chat` (a single message, a 20-message series, the history) and the status's `sync` section were seen working on both instances the same day (G-02); the status's `remoteHobbits[].motion` and `movement` sections, the bots' `hobbitMovesReceived` and `multiplayer_test_remote_hobbit` on 2026-11-19 too (G-05).

## Key files

- `TOTS_Multiplayer/ControlTools.cs` — the tools
- `TOTS_Multiplayer/Plugin.cs` — `RegisterControlTools`, the method TOTS_Control looks for
- `TOTS_Multiplayer/Patches/FrontEndMainMenuPage_Patches.cs` — `JoinRoom`, shared by the Multiplayer button and the join tool

## What TOTS_Control is

TOTS_Control is a development tool in the separate TOTS_MCP repository: a BepInEx plugin that serves a JSON HTTP API on `127.0.0.1:8765` so an AI agent (through an MCP bridge) can drive the game. It is not part of this mod and players do not have it.

Other plugins can add tools to it. TOTS_Control looks through the BepInEx chainloader for a plugin class with a method named `RegisterControlTools(Action<IDictionary<string, object>> addTool)` and calls it once on the main thread. Each `addTool` call passes a dictionary: `name`, `description`, `handler` (a `Func<string, string>` or `Func<string, Task<string>>` taking the arguments as JSON and returning JSON), `inputSchema` (a JSON Schema string) and `readOnly`. The convention uses BCL types only:

- this mod has no reference to TOTS_Control (`Multiplayer.dll` references neither it nor any contract assembly), so it builds without it;
- without TOTS_Control nothing calls `RegisterControlTools`, so `ControlTools` is never touched.

TOTS_Control serves each tool at `/mods/multiplayer/<name>` and the agent sees it as `multiplayer_<name>`. Handlers run on Unity's main thread. An `ArgumentException` reaches the agent as a 400, an `InvalidOperationException` as a 409, anything else as a 500 with the exception in TOTS_Control's log. TOTS_Control waits 30 s for an answer, so every network call here waits at most 25 s (`timeout`, default 20) and then answers `pending: true` while the attempt carries on.

## The tools

| Tool | What it does | Refused when |
|---|---|---|
| `multiplayer_status` (read-only) | Transport (and the one after a restart, if the config differs), region, connection state, world state, the room (name, player count (everyone in the room now, this player included), max, open, visible, whether this player hosts), the local player, the join handshake (`sync`: phase and `failReason`, the snapshot `transfer` (pieces and bytes received, piece count, packed and raw bytes, compressed, percent, seconds from first to latest piece), a pending `testFault` on the host, seconds from joining to asking for the snapshot / asking to having it / joining to synced, packets parked now, packets replayed and skipped at the end of the last join, each service's synced flag and parked count), every player in the room (name, user id, actor id, host, local, active, ping, bot), the bots (with `hobbitMovesReceived`: movement packets received, by whose hobbit), the remote hobbits (user id, `position` and `rotationY` as shown now, and `motion`: packets applied, `lastPacketAgeSeconds`, what the owner sent last (`latestPosition`, `latestRotationY`, `latestSpeed`), `bufferedSeconds` (the owner's seconds of packets beyond the moment shown; negative while carried past the newest), `extrapolating`, `interpolationDelaySeconds`, `warps`, `lastWarpAgeSeconds`, `late`), the local hobbit's `movement` (packets `sent`, `lastSentAgeSeconds`, `received` and `receivedByOwner`, `relayed` (host), `withoutHobbit`, `droppedWhileJoining`, `warps`, `clockSeconds`: the clock its packets carry), the config (room name, player name, `playerId`, max players, test bot) | never |
| `multiplayer_host {room?, force?, timeout?}` | `Connection.CreateRoom` now, under the given name or the config's | in a room; a join running; no world loaded unless `force` |
| `multiplayer_join {room?, force?, timeout?}` | `FrontEndMainMenuPagePatches.JoinRoom`, as the Multiplayer button: join, then wait in the background (120 s, or until the room is left: a failed handshake leaves it) for the host's world to load | in a room; a join running; not at the main menu unless `force` |
| `multiplayer_chat {send?, count?, interval?, last?}` | Without `send`: this player's chat history (`index`, `from`, `userId`, `text`, oldest first; the `last` n only if given) and the `sync` section. With `send`: `MessageNetworkEvent.Broadcast`, as chat typed in a game would. With `count` > 1: sends `<send> 1` to `<send> <count>`, the first at once and then one every `interval` s (default 1) in the background, and answers at once; the series stops if the player leaves the room. On a client the message goes to the host and comes back, so it reaches the history a round trip later | `send` empty; `count` outside 1-200; `interval` outside 0.05-60; not in a room; still joining (not synced) |
| `multiplayer_leave {timeout?}` | `Connection.LeaveRoom`. The world stays loaded | not in a room |
| `multiplayer_configure {roomName?, playerName?, maxPlayers?}` | Sets the config entries (saved to the file). The player name is sent to the server at once when connected. Max players is also written into the live `RealtimeConfig`, which the transport reads when it creates a room | nothing given; an empty name; max players outside 1-250 |
| `multiplayer_bot_spawn {room?, timeout?}` | `LocalSimulatedPlayerManager.Create`, then `SimulatedPlayer.JoinRoomAsync` into the current room (or the one named) | not on Photon; not in a room and no room named |
| `multiplayer_test_snapshot_fault {mode?, piece?, delaySeconds?, count?}` | TEST AID, on the host: `drop` leaves one piece of the next join snapshot out, `delay` holds it and the rest back (default 30 s); `piece` from 1 (default the middle one), `count` snapshots (default 1; 0 = until `mode: off`). In memory only (`SnapshotTransfer.Fault`). Without `mode`: the current setting | bad arguments |
| `multiplayer_test_remote_hobbit {component?, enabled?, components?}` | TEST AID: what the remote hobbits are made of, beside the local hobbit: position, layer, parent, the art (`ArtRoot`: path, position, local position), the renderers (counts enabled / visible / forced off; for each skinned one its bones (where they are against the hobbit), materials and shader floats, rendering layer mask), the animators, the rigidbodies, and where the main camera sees the hobbit (`mainCamera.viewport`: x and y from 0 to 1 are on screen, from the bottom left; z below 0 is behind the camera). `components` (default true) lists every behaviour, renderer, collider and rigidbody with whether it is on. With `component` and `enabled`: first switches every component of that type name on every remote hobbit on or off (in memory). For G-07's component audit; it found B's hobbit on A's screen in G-05 | only one of `component` / `enabled` given |
| `multiplayer_bot_remove {name?}` | Takes the bot (or every bot) out of the list, leaves its room, disconnects (a manual disconnect is not recovered from), destroys its object | no such bot |

Every answer that changes something includes the status after the change.

TOTS_Control's own `/state` (and the bridge's `game_status`) uses `multiplayer_status` for its multiplayer section when the mod registers it, so both report the same thing. For builds of this mod from before the tools, TOTS_Control falls back to reading `RealtimeManager` by reflection.

## Changes made for the tools

- `RealtimeManager.Layer` exposes the local player's `IRealtimeLayer` (the bots have their own, under their own objects, so `GetComponentInChildren` from outside could find the wrong one).
- `SimulatedPlayer.JoinRoomAsync` returns the join's result; `JoinRoom` still fires and forgets.
- `NetworkManager.GetLocalPlayerProperties` is `internal static`, so the configure tool can send a new name.
- The Multiplayer button's join became `FrontEndMainMenuPagePatches.JoinRoom(roomName)`, which returns the join result and runs the wait for the host's world in the background; `IsJoining` covers both.
- `HobbitMovementService.Local` and its counters feed the status's `movement` section, `RemoteHobbitMotion` the remote hobbits' `motion` (G-05).
- `MessagingPacketService.History` exposes the chat; `ANetworkService.IsSynced` / `ParkedCount` and `SyncPacketService.Phase`, `FailReason`, `Transfer` and its timings feed the status's `sync` section.
- `NetworkPlayerSaveDataManager` listens to `RoomStatusChangedNetworkEvent`: leaving a room with the world loaded raised no player events, so the other players' hobbits stayed (seen 2026-11-19, fixed the same day).

## Known issues

None open. Until 2026-11-19 (G-04) `room.playerCount` stayed at its value from the join (BUG-51), a failed join or create left the state at `JoiningRoom` / `CreatingRoom` (BUG-53), and a join of a room nobody hosts took about 5 s (BUG-52; now about 0.3 s).
