# Backlog

Ordered by milestone. Each milestone is "done" when its exit test passes in the running game. Bug IDs refer to `BUGS.md`; feature IDs to `FEATURES.md`.

> Items struck through were done on branch `fix/bugs`. "Done" there means written and compiling. The first in-game run (2026-11-15, host and one bot on Photon; see `TEST-RUNS.md`) showed hosting, the bot joining, a remote hobbit spawning and the host's half of the world sync working. No milestone's exit test has been passed yet: M1's needs a real second client.

## M0 — Hygiene

Exit test: a clean clone builds, and a build does not surprise anyone.

| # | Item | Refs |
|---|---|---|
| 0.0 | ~~Stop the mod emptying shared inventories on vanilla saves~~ (done, untested in game). **Still back up saves before any test** | — |
| 0.1 | ~~Put the repo under git with a `.gitignore`~~ (done). Add a remote and push | — |
| 0.1b | ~~Declare the ModdingTools dependency~~ (done) | — |
| 0.2 | ~~Replace the copied README, CHANGELOG, manifest and csproj description with ones for this mod; single source for the version number~~ (done; manifest and changelog still carry the version by hand) | — |
| 0.3 | ~~Fix the `Photon3Unity3D` HintPaths; derive `BepInExPath` from `TOTSPath`~~ (done) | — |
| 0.4 | Make deploy opt-in (for example `-p:Deploy=true`) or a separate target | — |
| 0.5 | Add a debug config section (done); gate ~~trace patches and breadcrumb logs~~ (done) and `NetworkMetre` (still always on) behind it | — |
| 0.6 | ~~Honour `Multiplayer.Active`; never block a single-player load on Photon~~ (done, untested in game) | — |
| 0.7 | ~~Fix the default region~~ (done) | — |

## M1 — A second player can join a hosted world

Exit test: host loads a save; a second machine presses Multiplayer and ends up in the same world, with chat working both ways.

| # | Item | Refs |
|---|---|---|
| 1.1 | ~~Register network event types explicitly at plugin start~~ (done, untested in game) | — |
| 1.2 | ~~Stop running pre-send hooks on receive~~ (done, untested in game) | — |
| 1.3 | ~~Correct transport results: `CreateRoom`, disconnect-during-connect, `JoinRoom` retries, empty-payload packing~~ (done, untested in game) | — |
| 1.4 | ~~Add timeouts to every awaited transport operation and to the Multiplayer button~~ (done, untested in game) | — |
| 1.5 | ~~Host: return the real save bytes; drive the save operation without blocking~~ (done, untested in game) | — |
| 1.6 | ~~Client: load from the received bytes, reporting a valid save version~~ (done, untested in game) | — |
| 1.6b | ~~Log exceptions from this mod's own save-system methods~~ (done, untested in game) | — |
| 1.7 | Chunk (and probably compress) the world payload across several packets with a progress indicator | F-12, `ALTERNATIVES.md` §2 |
| 1.8 | ~~Send each service's own sequence table; clear `m_IsSynced` on leave~~ (done, untested in game) | — |
| 1.9 | Replace the fixed 5 s / 1 s sync delays with "request when ready" | — |
| 1.10 | ~~Remove automatic bot spawn; make the bot's save service a no-op; guard `OnWorldLoaded`~~ (done, untested in game) | — |
| 1.11 | ~~Decide what joining means when no room exists (error, not silent host)~~ (done: it is an error, shown only in the log) | — |
| 1.12 | Create a room for **New Game** too, or explicitly keep it offline (today it is offline) | — |
| 1.13 | ~~Steam transport as a second `IRealtimeLayer`, picked in the settings~~ (done, never run). Run this milestone's exit test on it with two Steam accounts | F-11, `02-transport-layer.md` |

## M2 — Players can see each other

Exit test: two players walk around and each sees the other's hobbit move, with the right look, and it disappears when they leave.

| # | Item | Refs |
|---|---|---|
| 2.1 | Per-player save data round-trips correctly; ~~one save system instance~~ (done); give players a stable identity (set Photon `AuthValues.UserId`; the Steam transport already has one) | BUG-42 |
| 2.2 | Settle inventory ownership: ~~vanilla owns shared inventories~~ (done); mod stores only additional players | `ALTERNATIVES.md` §6 |
| 2.3 | ~~Create hobbits for players already in the room on join; destroy on leave; clear on world unload~~ (done, untested in game) | — |
| 2.4 | Transform replication: unreliable, unsequenced, rate-limited, interpolated | F-20 |
| 2.5 | Animation state replication | F-21 |
| 2.6 | Appearance (character creator data, clothing) in player data and on join | F-22; BUG-44 |
| 2.7 | Audit which `Player` components a remote hobbit needs disabled (~~fix activation order~~ done) | `10-remote-players.md` |
| 2.8 | Name tag above remote hobbits | F-23 |

## M3 — The world is shared

Exit test: an action by one player (plant, harvest, place, buy, cook, advance the day) is visible to the other and survives save/load by the host.

| # | Item | Refs |
|---|---|---|
| 3.1 | Choose the replication model (events vs state deltas vs network objects) | `ALTERNATIVES.md` §2, §3 |
| 3.2 | Time of day, calendar, weather, sleep/day transition rules | F-30 |
| 3.3 | Shared inventories and storage | F-31 |
| 3.4 | Garden, foraging, fishing spots | F-32 |
| 3.5 | Decoration / placeables | F-33 |
| 3.6 | Shops, currency, mail | F-34 |
| 3.7 | Quests, relationships, shared meals: decide shared vs per-player | F-35 |
| 3.8 | NPC position and schedule sync, host-simulated | F-36 |
| 3.9 | Only the host writes the world save; clients save nothing or only their own slice | F-37 |

## M4 — Robustness

| # | Item | Refs |
|---|---|---|
| 4.1 | ~~Widen sequence and actor IDs; fix the out-of-order drain~~ (done, untested in game) | — |
| 4.2 | Implement missing-packet recovery ("light sync" / "full sync") and correct replay of packets parked during sync (BUG-43), or drop custom sequencing in favour of the transport's ordering | `ALTERNATIVES.md` §3; TODOs in `ANetworkService.cs:77-81` |
| 4.3 | Host migration: hand over sequence state and world authority, or end the session cleanly | F-40 |
| 4.4 | Reconnect to the same room and resync; decide what happens when the room has gone | F-41 |
| 4.5 | ~~Enforce authority on send; verify original sender~~ (done, untested in game). Host-side validation of packet contents is F-44 | — |
| 4.6 | ~~Fix the transport callbacks that complete the wrong waiter~~ (done, untested in game) | — |
| 4.7 | Replace reflection dispatch with cached typed delegates | `05-packet-pipeline.md` |
| 4.8 | ~~Cheaper ping~~ (done, untested in game) | — |
| 4.9 | Mod and game version check on join | F-42 |

## M5 — Session UX

| # | Item | Refs |
|---|---|---|
| 5.1 | Room code shown to the host; code entry for joiners (rooms are already unlisted and joined by the configured name) | F-50 |
| 5.2 | Private rooms / password | F-51 |
| 5.3 | In-game lobby or player list panel | F-52 |
| 5.4 | Chat UI | F-53 |
| 5.5 | Kick from UI or chat command (the packet itself is routable now) | F-54 |
| 5.6 | Connection status and error messages in the game's own UI style | F-55 |
| 5.7 | Confirm the plugin's settings show up in the ModdingTools "Mods" tab; tidy labels and descriptions | F-56; `reference/MODDINGTOOLS.md` |

## M6 — Release

| # | Item |
|---|---|
| 6.1 | Decide on the network provider and its cost/limits for public use (`ALTERNATIVES.md` §1) |
| 6.2 | Player-facing install and troubleshooting guide |
| 6.3 | Nexus package contents and dependency declaration on ModdingTools |
| 6.4 | Licence check for redistributing the Photon SDK source and DLLs |

## TODOs already in the code

| Location | Note |
|---|---|
| `Example/Services/ANetworkService.cs`, above `m_NextSequenceID` | local and per-player sequence IDs; verify sequence; light sync; full sync |
| `ANetworkService.SyncUsingPacket` | drop parked packets already covered by a sync (BUG-43) |
| `Example/RealtimeConnectionController.cs`, `SendRequest` | sync state before sending a request |
| `Example/NetworkObjectCollection.cs`, `OnObjectDestroyed` and `OnObjectUpdated` | host rebroadcast of object destroy/update |
| `SaveData/NetworkPlayerData.cs`, `WriteSaveGame` and `ReadSaveGame` | local vs remote players when saving/loading |
| `RealtimeService/.../Mock/MockRealtimeService.cs` (four places) | mock layer gaps |
