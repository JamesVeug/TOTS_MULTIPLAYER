# Backlog

**The goal:** two players walk around a world together, forage, decorate, garden, share items, sleep to the next day, save, and come back. The tasks below get there one session at a time, in order.

How to read a task:

- **Needs** — tasks that must be done first. **Was** — the item or feature ID it replaces.
- **Game** — the game classes and events involved (in `Decompiled/Assembly-CSharp/TotS/`; read them before patching).
- **Authority** — who decides, per [systems/14-authority-and-areas.md](systems/14-authority-and-areas.md): the host for global state and for areas it has loaded; otherwise the area's owner (the first player who loaded it); each player for their own hobbit.
- **Done means** — a check in the running game with two instances on one machine ([TESTING.md](TESTING.md)): **A** is the host (port 8765), **B** the client (port 8766), both driven through the harness (TOTS_Control routes, bridge tools). A task is done when this has been seen and recorded in `TEST-RUNS.md`.

Task IDs: `G-nn` toward the goal, `H-nn` harness work (TOTS_MCP, or test aids in this mod), `A-nn` after the goal. `BUG-nn` refers to `BUGS.md`, `F-nn` to `FEATURES.md`. What has been seen working so far is in `TEST-RUNS.md`; on 2026-11-19 a second instance joined a host and loaded its world for the first time.

## Order at a glance

| # | Task | Phase |
|---|---|---|
| 1 | ~~H-01 Two-instance launch in the harness~~ (done 2026-11-19) | Test rig and blocking bugs |
| 2 | ~~G-01 Stable player identity (BUG-42)~~ (done 2026-11-19) | |
| 3 | ~~G-02 Join handshake: request when ready, lose nothing after the snapshot (BUG-43)~~ (done 2026-11-19) | |
| 4 | ~~G-03 Chunked, compressed world transfer~~ (done 2026-11-19) | |
| 5 | ~~G-04 Room bookkeeping fixes (BUG-46, 51, 52, 53)~~ (done 2026-11-19) | |
| 6 | ~~G-05 Remote hobbit movement~~ (done 2026-11-19) | Seeing each other |
| 7 | ~~H-02 Moving test bot~~ (done 2026-11-19) | |
| 8 | ~~G-06 Remote hobbits and streaming on the host~~ (done 2026-11-19) | |
| 9 | ~~G-07 Remote hobbit animation and component audit~~ (done 2026-11-19) | |
| 10 | ~~G-08 Appearance and name tags (BUG-44)~~ (done 2026-11-19) | |
| 11 | ~~G-09 Item ID ranges per player~~ (done 2026-11-19) | One clock, areas with owners |
| 12 | ~~G-10 Shared clock, calendar and weather~~ (done 2026-11-19) | |
| 13 | ~~G-11 Area claims for areas the host has not loaded~~ (done 2026-11-19) | |
| 14 | ~~H-03 Area inspection in the harness~~ (done 2026-11-19) | |
| 15 | ~~G-12 Area state transfer (host to loading player; owner snapshots in the fallback)~~ (done 2026-11-19) | |
| 16 | ~~G-13 Foraging~~ (done 2026-11-19) | Doing things together |
| 17 | G-14 Personal inventories and currency | |
| 18 | G-15 Shared storage | |
| 19 | G-16 Giving and trading items between players | |
| 20 | G-17 Gardening | |
| 21 | G-18 Decorating | |
| 22 | G-19 Sleeping and the day transition | Ending the day, saving, coming back |
| 23 | G-20 Saving: only the host writes | |
| 24 | G-21 Leaving and rejoining | |
| 25 | G-22 Goal acceptance run | |
| — | A-01 to A-11: quests, NPCs, relationships, shops, mail, cooking, fishing, shared meals, cutscenes, weather and festivals, unlocks and clubs | After the goal |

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

## Phase 1 — Test rig and the bugs that block the goal

### H-01 — Two-instance launch in the harness — done 2026-11-19
- **Done:** seen in the game on 2026-11-19 (`TEST-RUNS.md`), TOTS_MCP commit a2ea37e. `game_launch {instance: 2}`, per-instance `game_quit` / `read_log` / `game_status` / `game_wait`, `instance` on `game_quickstart`, `game_api` and `mod_call`, and `game_transport`; `TESTING.md` uses them. The installed bridge is current: its build now moves the locked DLL aside. Not yet run: launching A while B runs, `arguments`, a third instance.
- **Needs:** nothing. **Repo:** TOTS_MCP (`TOTS_McpBridge/Game.cs`, `Tools.cs`).
- **What:** turn the manual recipe in `TESTING.md` into tools. `game_launch {instance: 2}` creates or refreshes `BepInEx_P2` (junctions; config with port 8766, Auto Continue off, a player name, Photon) and starts `TotS.exe` with Steam's launch environment and `--doorstop-target-assembly`. Track each instance's process and port: `game_quit` quits the selected instance and reports that instance's exit (today it counts every `TotS.exe`), `read_log` reads the selected instance's log, `game_quickstart {join_multiplayer: true}` works on instance 2. A helper switches the Multiplayer `Transport` to Photon for a run and back.
- **Was blocked on:** the installed bridge (`TOTS_McpBridge\bin\Release`) being locked by running Claude sessions. Solved without closing them: Windows lets a loaded DLL be renamed, so the build moves it into `stale\` first. Sessions opened before a rebuild keep their old tools.
- **Done means:** from no game running, `game_quickstart` (A), then `game_launch {instance: 2}` and `game_quickstart {join_multiplayer: true}` (B) leave both in the world, each listing the other in `multiplayer_status`. `game_quit` on B leaves A running and says B quit. `read_log` on B shows B's join.

### G-01 — Stable player identity
- **Needs:** nothing. **Was:** 2.1 (part); BUG-42.
- **Game / code:** `PhotonService.ConnectToServer` (`AuthValues.UserId`), `Configs` (a per-install ID generated once and kept in the config). B's ID lives in `BepInEx_P2`'s config, so the two instances differ.
- **Harness:** `game_launch {instance: 2}` keeps B's existing config entries, but a fresh `BepInEx_P2` starts from a copy of A's config files, ID included. Make the bridge's `Game.PrepareInstance` (TOTS_MCP) clear the ID for instance 2 and up, or have the mod regenerate a duplicate.
- **Authority:** none (identity).
- **Done means:** A hosts, B joins: the user IDs in `multiplayer_status` on both are the configured ones. B leaves and joins again: same ID. A `multiplayer_leave` then `multiplayer_host`: same ID (on 2026-11-19 it changed).
- **Done 2026-11-19** (`TEST-RUNS.md`): all three seen. The rejoin also needed `PhotonService` to point a returning player's record at their new actor. Keeping an absent player's record is BUG-55, in G-21.

### G-02 — Join handshake: request when ready, lose nothing after the snapshot — done 2026-11-19
- **Done:** seen in game on 2026-11-19 (`TEST-RUNS.md`). B asked for the snapshot 0.001 s after joining; A's 20 messages, sent across B's join, all reached B in order (one skipped as already in the snapshot, 15 replayed after the world load); chat both ways; a rejoin from inside the world lost nothing either. The rule is in `systems/06-network-services.md` (Join handshake): the snapshot is taken for every service in the game's save write step, and a replayed packet is skipped when its sequence ID is below the snapshot's next ID for its sender. `multiplayer_chat` is the new tool; `multiplayer_status` has a `sync` section. Not seen: `Sender` and `None` packets during a join (none registered yet), a failed handshake.
- **Needs:** nothing. **Was:** 1.9, BUG-43 (and the replay half of 4.2).
- **Game / code:** `SyncPacketService` (fixed 5 s and 1 s waits), `ANetworkService.OnReceivePacket` / `Update` / `SyncUsingPacket`, `SaveGameManagerService`; the joiner's load (`SaveGameManager.LoadGame`, `LoadingWorldCompletedEvent`).
- **Authority:** host. Every later world-sync task relies on this rule: from the moment the joiner asks for the snapshot it parks every incoming world event, and once its world has loaded it replays, in order, those the snapshot does not contain.
- **Done means:** add a `multiplayer_chat` control tool. A sends 20 numbered chat messages, one a second, starting just before B joins; B's message history ends up with all 20 in order. Chat works both ways afterwards (the old M1 exit test). B asks for the sync as soon as it is in the room, not after 5 s (log timestamps).

### G-03 — Chunked, compressed world transfer — done 2026-11-19
- **Done:** seen in game on 2026-11-19 (`TEST-RUNS.md`). A hosted "Elgantine Greenhand 08th Summer"; its snapshot (583,764 bytes, every service's part in one block) was deflated to 83,111 bytes (14 %) and sent as 6 pieces of up to 16 KB; B logged each piece with its progress, the same byte counts and SHA-256 as A, had the whole snapshot 1.17 s after asking (4.3-4.6 s for the uncompressed 485 KB one before) and loaded the world. With the new test aid `multiplayer_test_snapshot_fault` on A, a dropped piece failed B's join at the next piece and a held-back piece after 15 s; each time B left the room, loaded nothing and could join again. A rejoin with 40 chat messages sent across it kept all 40 in order. How it works: `systems/06-network-services.md` (Join handshake) and `systems/09-world-sync-and-save-data.md`. Not seen: the Steam transport, a save large enough to need many pieces, two joiners at once.
- **Needs:** G-02. **Was:** 1.7, F-12, `ALTERNATIVES.md` §2.
- **Game / code:** `SaveGameManagerService.GetSyncPacketData` / `SyncUsingPacketDataFromHost`; the transports' send paths (the Steam layer already splits frames over 256 KB).
- **Authority:** host.
- **Done means:** A loads the largest save on the machine ("Elgantine Greenhand 08th Summer", 570 KB on disk; the 2026-11-19 save went through as one 485 KB event) and hosts; B joins and loads it. B's log shows the chunks, a byte count equal to A's, and progress; a chunk lost or late does not load a broken world (the join fails cleanly instead).

### G-04 — Room bookkeeping fixes — done 2026-11-19
- **Done:** seen in game on 2026-11-19 (`TEST-RUNS.md`), on the build that was committed. With B joined, `room.playerCount` was 2 on both, and 1 on A after B left (`Room.PlayerCount` now counts the layer's live player list). A join of a room nobody hosts failed after one request in 0.31-0.35 s (was about 5 s), as permanent (`Result.IsPermanent`, not retried), and left the state `Connected`. With Auto Continue on, A's log has one Photon connect at boot; it had finished before Auto Continue fired. The overlap itself was forced on B by a join sent while B's boot connect was still running: B logged `A connect is already running. Waiting for it instead of starting another.`, one connect, then the join. BUG-56 fixed too: on B, UniStorm had picked the host's hobbit (its `Collider` child) and was moved to the local hobbit's; a leave from inside the world then threw nothing (about 300 errors in G-03's run). How it works: `systems/03-connection-and-rooms.md`, `02-transport-layer.md` (Photon `JoinRoom`), `10-remote-players.md` (UniStorm). Not seen: the Steam layer's permanent failures, a join refused as full or closed, a rejoin as an inactive player, and the overlap with Auto Continue (the connect was always faster than the menu).
- **Needs:** nothing. **Was:** BUG-46, BUG-51, BUG-52, BUG-53.
- **Code:** `RoomManager` / `Room` (player count), `PhotonService.JoinRoom` (its own three retries), `RealtimeConnectionController` (state after a failed request, overlapping connects at boot).
- **Done means:** with B joined, `room.playerCount` is 2 on both (A said 1 on 2026-11-19). A join of a room nobody hosts fails in under 2 s and leaves the state `Connected`. With Auto Continue on, A's log shows one Photon connect at boot.

## Phase 2 — Seeing each other

### G-05 — Remote hobbit movement — done 2026-11-19
- **Done:** seen in game on 2026-11-19 (`TEST-RUNS.md`), on the build that was committed, over Photon (region USA, East; ping about 210 ms). B walked 42.6 m: on A its hobbit trailed B by 0.375 s (median of 711 samples; max 0.40 s) and ended 0.0 m from B. A walked 39.8 m: on B, 0.375 s (max 0.395 s), ended 0.0 m off. A `player_warp` on B showed on A 0.26 s later, with no position in between. 9.9 packets a second while walking, 1 a second standing still; the host relayed a client's packets to a third player (a test bot). Screenshots on A show B's hobbit on the route. The trail is the network's one-way delay (about 0.22 s through Photon US East) plus the 0.15 s playback delay. How it works: `systems/10-remote-players.md` (movement), `05-packet-pipeline.md` (`HobbitMove`, unreliable sends), `06-network-services.md` (`HobbitMovementService`). Seen on the way, for G-06: B warping 165 m away made A load six more world tiles around B's hobbit. Not seen: the Steam layer's unreliable send, two real clients relayed to each other.
- **Needs:** G-02. **Was:** 2.4, F-20.
- **Game:** the hobbit's transform; `PlayerMovement` (the local player's movement, pathfinding and warps); the remote hobbit is the player prefab with `RemotePlayer` and must be moved without fighting its own movement components.
- **Authority:** each player owns their hobbit: position and facing sent unreliably and unsequenced (`SequencedType.None`), about 10 a second, relayed by the host, interpolated on arrival.
- **Done means:** B walks a 30 m route (`player_walk_to`). Sampled during the walk, B's hobbit on A (`multiplayer_status` `remoteHobbits`) trails B's own position (`player_info` on B) by under 0.5 s and ends within 0.5 m of it; a screenshot on A shows B's hobbit on the route. The same with A walking. A `player_warp` on B moves its hobbit on A at once.

### H-02 — Moving test bot — done 2026-11-19
- **Done:** seen in game on 2026-11-19 (`TEST-RUNS.md`) with one instance over Photon. `multiplayer_bot_move` walked `Bot_1` round a 10 m circle round A's hobbit: on A its hobbit stayed 10.0 m from A, went round in 20.8 s at 3 m/s and trailed the bot by 1.14 m (0.38 s); 10 packets a second; two screenshots on A show it at two places on the circle. Also seen: walking onto the circle from 49 m away, a far point straight there at 40 m/s (172 m), a warp, `stop`, `laps`, a looping relative path, eight wrong calls refused, removal while walking. The tool: `systems/13-control-tools.md`; how a bot walks: `systems/11-bots.md`. The bot walks straight through walls and climbs what it crosses (its height comes from the colliders under it). Seen on the way, for G-06: the bot at Day Dreamer's Orchard made A load the same six tiles as B did in G-05.
- **Needs:** G-05 (its packet). **Repo:** this mod (`Bot/SimulatedPlayer`, `ControlTools`).
- **What:** `multiplayer_bot_move {name, points | circle}` makes a bot send G-05's movement packets along a path, so movement and streaming on the host can be checked with one instance (and cheaply, in every later session).
- **Where to start:** a bot already has a movement service, `Bot/SimulatedHobbitMovementService` (it receives, sends nothing and moves no hobbit). Give it a path and have it send `HobbitMoveNetworkEvent`s the way `HobbitMovementService.LateUpdate` does (its own clock, a warp count, 10 a second), to the host through its own `PhotonService`.
- **Done means:** with one instance, a bot walking a 10 m circle around A's hobbit is seen moving on A (`remoteHobbits` positions change; screenshot).

### G-06 — Remote hobbits and streaming on the host — done 2026-11-19
- **Done:** seen in game on 2026-11-19 (`TEST-RUNS.md`), on the build that was committed. **Decision: the host keeps streaming for every remote hobbit; clients stream for none.** Measured with test bots on A alone: one bot at the orchard took A from 4 to 10 tiles, three bots in far corners from 4 to 16 (in 1.85 s), for +78 MB working set (+188 MB private), 52 → 51.4 fps and no CPU change. With a real B: B's warp to the orchard loaded its six tiles on A within 1.8 s, B's scenes no longer followed A's hobbit (A warped to Old Noakes' Smial: no change on B), and B leaving from the orchard unloaded them on A within 0.7 s. Found and fixed on the way: **BUG-57**, a remote hobbit removed inside streaming zones kept their scenes loaded for good (12 tiles after three bots left); it now leaves its zones as it goes. Also: remote hobbits are left out of the game's "real player" test for barks and quest signs, `multiplayer_status` `remoteHobbits[].streaming`, and the test aid `Debug` / `Host Streams For Remote Hobbits` (`multiplayer_configure {hostStreamsForRemoteHobbits: false}`: seen, a bot then loaded nothing on A). The decision, the numbers and the cases where the owner rule still applies are in `systems/14-authority-and-areas.md` (Streaming); G-11 and G-12 below are shrunk to match. **Follow-up, seen 2026-11-19** (`TEST-RUNS.md`, G-06's open items): *barks and quest signs*: the world has no `BarkTrigger` and no live quest placeholder sign (35 of 36 tiles searched; two inactive developer test objects), so those patches guard nothing a player meets; what does make barks near a player is the prefab's `BarkerProximityTrigger`, which a remote hobbit carried: **BUG-59** fixed (a remote hobbit's NPCs no longer become this game's proximity barkers), and **BUG-58** fixed (a remote hobbit's `PlayerBarker`, with the local player's speaker ID, unregistered the host player's barker when it went; reproduced with the fix switched round). With B walking 30 s among the Ivy Bush villagers: on A every trigger event from B's hobbit skipped, no bark, no Ivy Bush bark layer, no camera change; on B the same walk counted, played 5 barks; A walking in then counted and barked. *Memory* read inside the game (`multiplayer_perf`: Unity's allocator, GC, private bytes): B's six far tiles cost A +27 MB allocated and +44 MB private, given back when B returned; B joining cost A +34 MB allocated, +326 MB private. *GPU time* is readable (FrameTimingManager on D3D11): A 9-10 ms with B near or far, 60 fps vsync throughout; the two games' shared GPU moves it more than B's tiles do. *A paused host* (Lorebook open, `timeScale` 0, about 70 s): B's hobbit moved on A at once, but A's scenes stayed as they were (4 tiles, the hobbit still in its old zones); 1.6 s after resuming A had B's six orchard tiles; nothing broke on either side. That was case 1 of the owner rule; G-10 then decided that in a room no pause menu pauses the game, and a host in its pause menu was seen loading those tiles.
- **Needs:** G-05; H-02 (done) gives a far-away moving remote hobbit with one instance: `multiplayer_bot_spawn`, then `multiplayer_bot_move {points: [{x: -141.75, y: 10.4, z: 35.6}], speed: 40}` (Day Dreamer's Orchard), or `{warp: {...}}`, `{circle: {...}}`, `{stop: true}`.
- **Game:** `PlayerCollider.m_StreamingAgent` (on the player prefab, so on every remote hobbit), `StreamingTrigger`, `StreamingZone`, `StreamingManager`; `CameraCollider` (the other agent).
- **Authority:** decides how often the owner rules of `14-authority-and-areas.md` apply.
- **Seen in G-05 (2026-11-19):** yes, it does. A stood near the Ivy Bush with `World_2_2` to `World_4_3` loaded; B warped to Day Dreamer's Orchard (165 m); within 8 s A's `/state` `scenes` also had `World_0_2`, `World_0_3`, `World_0_4`, `World_1_2`, `World_1_3`, `World_1_4`, still loaded 10 s later. Memory and frame rate were not measured.
- **Do:** find out whether a moving remote hobbit makes the host load scenes, and at what cost. Then either switch the agent off on remote hobbits (the default: the host streams only for its own player, and the owner rules apply) or keep it (the host streams for everyone; revise `14-authority-and-areas.md` and shrink G-11 and G-12). Record the decision there.
- **Done means:** B warps far from A (`player_warp {place: "Day Dreamer's Orchard"}`, 165 m). A's `/state` `scenes` (or H-03's route) show whether B's tiles loaded on A, with A's memory and frame rate before and after. After the change, A's scene list follows the decision as B moves.

### G-07 — Remote hobbit animation and component audit — done 2026-11-19
- **Done:** seen in game on 2026-11-19 (`TEST-RUNS.md`), three two-instance runs over Photon; the last build is the one committed. Each player now sends their hobbit's animation state in the movement packet's animation block (`HobbitAnimationState`: move mode, the speed asked for, the hold and use animations, the tool in hand by item type, the tool's hold/use blend, pouring, the first generic animation), and a remote hobbit's own `CharacterAnimator` runs on it (`RemoteHobbitAnimation` feeds the switched-off `PlayerMovement`'s velocity, move mode and ground slope, and hands the hold, use and generic animations to the animator); the tool is a renderers-only copy of the tool's prefab placed in the hand each frame. Seen on A, B's hobbit: walking (the game's locomotion blend at 3 m/s, arms swinging, `g07_walk_*.jpg` in the session notes), skipping (the skip clips), holding the can standing, walking and skipping (`Hold_WaterCan`, `_Walk`, `_Run` layers), pouring with water coming out of the can (`g07_water_*.jpg`), and bending to pick a Sperage (`Gardening_HarvestHand`, a generic animation; the can put away and taken back). A holding Use with its own can (A pours) left B's hobbit on A in its plain hold pose; B saw A pour. No exception from a remote hobbit in either log over 12 and 5 minutes. The "tilted pose" of G-05 is gone (it was the idle hobbit with nothing feeding its animator). **Audit** (what the player prefab does on a remote hobbit, `systems/10-remote-players.md`), fixed: its use-animation events reached this game's `InputManager`; its `AreaVisitor`s entered this game's areas (map locations: the location toast and unlock; "player in area" quest conditions; object enablers; location music), seen after the fix: A's location stayed "Player's Home" with no toast while B's hobbit walked into Ivy Bush; the global grass-bending position, a second `AudioListener` and a rain-ambience loop (seen switched off); camera volumes reacting to any `Player`-tagged collider (seen in G-06's follow-up: a bot and B walking through the Ivy Bush's camera volumes changed nothing on A, A's own hobbit there changed A's view); NPCs walking into remote hobbits (a non-carving `NavMeshObstacle` of the agent's size; seen in G-06's follow-up: a villager sent through B's hobbit on A passed it at 0.40 m, and straight through, 0.02 m, with the obstacle switched off). **BUG-54** reproduced at every client quit and fixed: the remote hobbit is destroyed with `DestroyImmediate` inside the game's script-update loop, which then reached its destroyed animator; a destroyed animator now reports "do not run". Not done: emotes, the tool's hand rig (`DynamicRig`), what a remote hobbit carries that is not a tool, the look (G-08). Its `PlayerBarker` and `BarkerProximityTrigger`, which this audit kept on, were found to act on the host's game in G-06's follow-up (BUG-58, BUG-59): now off and skipped.
- **Needs:** G-05. **Was:** 2.5, 2.7, F-21.
- **Game:** `PlayerHub` (`Animator`), `CharacterAnimator`, `Player.Activate` (subscribes the hobbit's use animations to `InputManager`), `PlayerHandManager` (the held tool, local player only). `RemotePlayer.SetPlayer` logs the prefab's components (trace logging).
- **Authority:** each player owns their hobbit's animation state and held tool, sent with the movement.
- **Done means:** B walks, skips (`player_walk_to {run: true}`) and waters with the can (`garden_water`): screenshots on A show B's hobbit walking, running and holding the can, not sliding. A pressing Use does not animate B's hobbit on A. A 5-minute session shows no exceptions from remote hobbits in either log.

### G-08 — Appearance and name tags — done 2026-11-19
- **Done:** seen in game on 2026-11-19 (`TEST-RUNS.md`), three two-instance runs over Photon; the last on the build that was committed. **Decision:** a joiner's look comes from one of their own saves, read from disk when they join: the save the new config entry `Multiplayer` / `Appearance Save` names, or the one Continue would load when it is empty; with no save, the game's default hobbit, never the host's. A character creator on first join is left for later. The look (the game's three UMA recipe strings, the personality and the hobbit's name, `PlayerLook`) is read from the save's `Player` block without loading it or changing which save Continue loads. **BUG-44** fixed: on a join `PlayerManager_Patches.WearJoinerLook` swaps the look in the game's record for the player's own, from two places, because on a join the game's post-read ran before this mod had made the hobbit (seen in the log). A new `PlayerLookService` (packet `PlayerLook`, Host-sequenced) carries each player's look: a joiner sends its own once its world has loaded, the host keeps it in that player's record and passes it on, the join snapshot carries every look; every game dresses that player's remote hobbit (`RemotePlayer.Dress`). `RemoteHobbitNameTag` shows the player's room name over each remote hobbit (a screen-space TextMesh Pro label, the game's font). Seen, with B's look from `Elgantine Greenhand` and then (after a forced rejoin) `[AutoSave]Balbo Smallburrow`, A from Continue (`MrPlayer Tunnelly`): on A, B's hobbit wearing B's look (recipe hashes equal to B's own hobbit's), with the tag `Player2`; on B, B's own hobbit wearing its save's look and, in the last run, its save's hobbit name, and A's hobbit A's look with the tag `Player`; a test bot's undressed hobbit beside B's for comparison. Screenshots `g08_*.jpg` in the session notes. No exception in either log in the final run, B's quit included. A look changed at a wardrobe is sent again: seen in G-06's follow-up (B's wardrobe hash changed, A redressed B's hobbit in it); and **BUG-60** fixed (seen 2026-11-19, `TEST-RUNS.md`): the wardrobe's slots were never filled from the hobbit with this mod (on the host as on a joiner, because the mod makes the hobbit after the game's save read), so a joiner's first wardrobe visit stripped it to its underwear and took its hair; they are now filled when a wardrobe opens, and B changed clothes keeping its hair on both screens. Not done: a remote hobbit wears the default look until its owner's arrives; no player colour; a test bot has no look of its own.
- **Needs:** G-05. **Was:** 2.6, 2.8, F-22, F-23; BUG-44.
- **Game:** `DynamicCharacterArt` (`Get/SetDNAJSON`, `Get/SetWardrobeJSON`, `Get/SetColorJSON`, `SetPersonalityName`), `PlayerManager.PlayerData`, `PlayerManager.PostReadSaveGame` (applies the save's look to the local hobbit: the cause of BUG-44).
- **Authority:** each player owns their look; the host keeps it in that player's `NetworkPlayerData`.
- **Decide:** where a joiner's look comes from (their own last save read before loading the host's world, or a character creator on first join). Both instances share one save folder, so a config entry naming the save to take the look from is the testable form.
- **Done means:** B takes its look from another save than A's. On A, B's hobbit has B's look; on B, B's own hobbit has B's look (not A's) and A's hobbit has A's. Each remote hobbit has a name tag with the player's name.

## Phase 3 — One clock, areas with owners

### G-09 — Item ID ranges per player — done 2026-11-19
- **Done:** seen in game on 2026-11-19 (`TEST-RUNS.md`), two instances over Photon, on the build that was committed. Every game makes item IDs in a range of its own: `ID = slot × 2^32 + number`; the host and an offline game use slot 0 (where every ID of an unmodded game lies), and the host gives each joiner the next free slot when it takes their join snapshot (`ItemIdService`, the slot table is its snapshot part; by user ID, kept while it hosts the room). After the game reads a world's items, a postfix moves its counter (`ItemManager.m_NextItemId`, which a save does not store) one past the highest ID of the game's own range. Every way of making an item uses that counter, so a scene's initial items land in the range of the game that loads the scene first (`systems/09-world-sync-and-save-data.md`, section 3). Seen: B joined and got slot 1; `debug_give {item: Carrot}` made 1973 on A and 4294967296 (slot 1 #0) on B, as `/inventory {ids: true}` showed; A's save afterwards held 1969 items under 1969 distinct IDs, and after both reloaded (A from that save, B joining again) neither game had an ID in two places (`multiplayer_item_ids`, the new check tool). B kept slot 1 across a rejoin; a test bot got slot 2 and left A's counter alone. Harness (TOTS_MCP): `/inventory {ids: true}` and `debug_give`'s `ids`. Not seen: a scene's initial items made on a client (every tile reached already had a buffer in A's save; they use the same counter), more than one real joiner. Until G-14 and G-12 send items, a client's items never reach the host, so after a rejoin it can make the same numbers again; no save holds both.
- **Needs:** G-01. 
- **Game:** `ItemManager.m_NextItemId`, `NextItemId`, `CreateItem`, `CreateItemAndAttach` (a scene's initial items on first load); how the counter is saved (`ItemManager` save block).
- **Authority:** host assigns each player a range at join (for example a player slot in the top bits); an ID is never reused in a save.
- **Done means:** B joins; A and B each `debug_give {item: Carrot}`. The new item IDs (`/inventory`) differ and B's is in its range. After A saves and both reload, no ID is shared by two items (a check over `ItemManager`, as a debug route or in the task's log).

### G-10 — Shared clock, calendar and weather — done 2026-11-19
- **Done:** seen in game on 2026-11-19 (`TEST-RUNS.md`), two instances over Photon, on the build that was committed. **Decision** (`systems/15-clock-and-weather.md`, and `14-authority-and-areas.md`, Time): the host's clock is everyone's; it runs while at least one player's own game would run it (roaming), and stops for the host's story-wide stops (`OverrideEnableTiming(false)`) and the host's night; a player's menus, shops, dialogue and cutscenes, host or client, only take away their own vote (each client sends `ClockVote`). **In a room with another player no pause menu or pausing modal pauses the game** (`timeScale` stays 1), which answers 14's open question: a paused host no longer stops streaming. The host sends its clock (`Clock`: time, speed, running, weather and season with overrides, a counter) at every change and every 2 s, and in the join snapshot; a client runs its own at the host's speed and corrects when half a game minute off; a client's own clock, weather and season changes, nights and falling asleep are refused (`ClockService`, `DateTimeManager_Patches`). Seen: after B joined, the two clocks agreed within 0.34 game minutes (mean 0.14) over 5 min 40 s, 18 samples, through a stop and restart, with no correction needed after the join's; `debug_time {hour: 20}` on A showed 8 PM on B 0.43 s later (and 9 AM back, 0.31 s); B in a dialogue with Young Tom Cotton: B voted stop, both clocks ran ("the host is roaming"); A in its pause menu and B in dialogue: both stopped; B out of it: both ran again ("Player2 is roaming"), A's `timeScale` 1 throughout and A loaded the six orchard tiles when B warped there; `debug_time {weather: Rainy}` on A: rain on B (screenshots `g10_B_*.jpg` in the session notes); season and speed overrides followed; `debug_time` on B (hour, weather, speed, pause) refused or overridden, and B's debug next day started no night. Not seen: midnight and the night (G-19), a client's cutscene, festival or day-jumping quest (refused; A-09, A-10, A-01), more than one client, Steam.
- **Needs:** G-02. **Was:** 3.2 (part), F-30.
- **Game:** `DateTimeManager` (`SetCurrentDateTime`, `OverrideTimeWithoutSleepSequence`, `OverrideEnableTiming`, `OnTimeStateChanged`, `GameHourDurationInRealTimeSeconds`), `WeatherController` (weather from the date; `SetWeatherConditionOverride`), `SetSeasonOverride`; the tick, period, season and weather events.
- **Authority:** host. Clients follow and never change the date themselves (G-19 does that). Decide which clock stops count (the host's game states, story-wide stops such as `QuestStopGameTimeWhileQuestPlaying`; a client's menus and dialogue do not).
- **Done means:** after B joins, `/time` on A and B agree within one game minute (21 minutes apart on 2026-11-19) and stay so for 5 minutes. `debug_time {hour: 20}` on A: B shows 8 PM within 2 s. B in a dialogue does not stop A's clock. `debug_time {weather: Rainy}` on A: rain on B (screenshot). `debug_time` on B is refused or overridden.

### G-11 — Area claims for areas the host has not loaded — done 2026-11-19
- **Done:** seen in game on 2026-11-19 (`TEST-RUNS.md`), two instances over Photon and two test bots, on the build that was committed. `AreaClaimService` (packets `ClaimArea` and `ReleaseArea`, client to host; `AreaTable`, host to everyone at each change and in the join snapshot): a client claims every area it loads (a scene of the streamed world holding state, once its `LoadEnd` has run) and releases it when it starts unloading it; the host refuses a claim while its own `LoadCount` is above zero, otherwise grants the first claim to arrive after 1 s, takes an area over when its `LoadCount` rises, and hands an area on to the earliest other holder when the owner lets go or leaves, or 3 s after the host itself lets go. The table is in `multiplayer_status` (`areas`: per area its authority, owner, holders with roles and claim numbers, and the host's decision log) for H-03. Seen: with streaming on, B's warps and walks (orchard, home, 96 m) made 27 claims, all refused at once with A as authority; with `hostStreamsForRemoteHobbits: false`, B's warp to the orchard gave B the six tiles A lacked (1.1-1.4 s after each claim), A's warp there made A the authority and B a replica within one check, B's warp home took B off them; A leaving tiles B held handed them back to B 2.9 s later; two bots claiming one tile in the same frame (`multiplayer_test_area_race`): the first claim to reach the host was granted, the other a replica (four races, claims 0-17 ms apart). How it works: `systems/14-authority-and-areas.md`, Area claims. Not seen: a client's camera or cutscene loading a tile the host lacks (never happened with streaming on), two real clients, an owner's process killed. No state moves (G-12), and the host takes an area over before its own load: G-12 must hold that load for the owner's snapshot.
- **Needs:** G-06 (decided: the host streams for every remote hobbit, so this is the fallback), G-02.
- **Shrunk by G-06:** the host already has every area around a player's hobbit loaded. A claim is needed only in the cases listed in `14-authority-and-areas.md` (Streaming): a host saving or quitting (since G-10 its pause menu and modals no longer pause it in a room), scenes a client loads with its camera or for a cutscene, and the test aid. So no full registry of who has what: the host's own `LoadCount`s say what it has, and it records owners only for the areas it grants. Seen for the paused host (2026-11-19): during a 70 s pause the host's scenes did not follow a client who warped 165 m away; 1.6 s after resuming they did. The host's network keeps running while paused (packets in and out, its own position sent), so it could answer a claim during a pause.
- **Game:** `StreamingScene` (`LoadEnd`, `UnloadStart`, `UnloadEnd`; path as key), `StreamingWorldScene.LoadCount`, `StreamingManager.m_Scenes`.
- **Authority:** a client sends `ClaimArea` when it loads a scene. The host refuses it when its own `LoadCount` for that scene is above zero (loaded or queued), after giving its own load a short time to start (the client's claim can arrive before the host's copy of the hobbit has entered the zone: one network delay plus 0.15 s playback); otherwise it grants the first claim it receives and records the owner (`14-authority-and-areas.md`, Handoffs). No state moves yet.
- **Done means:** with streaming on, B walks and warps to the orchard: no claim is granted (A loaded the tiles) and `multiplayer_status` shows A as authority. With `multiplayer_configure {hostStreamsForRemoteHobbits: false}` on A before B joins (A's pause menu no longer works for this since G-10): B warps to the orchard and A lists B as owner of the orchard tiles A has not loaded. A warps there: the owner becomes A, B is listed as a replica. B warps home: B is no longer listed there. Two claims of one scene arriving together are granted to the first (an automated test or a log of the order).

### H-03 — Area inspection in the harness — done 2026-11-19
- **Done:** seen in game on 2026-11-19 (`TEST-RUNS.md`), two instances over Photon, on the builds that were committed (TOTS_MCP only; this mod is unchanged). TOTS_Control's `GET /world/streaming` (bridge tool `world_streaming`, with `instance`) lists every `StreamingScene` in `StreamingManager.m_Scenes`: name, key, path, loader and its state, loaded, whether Unity lists it (as `/state` `scenes`), the streaming zones' summed `LoadCount`, grid tile, whether it holds world state, its live item counts while loaded, and its buffer (`m_Buffer`, read without game code: bytes, bytes used, dynamic items, items with an item ID and how many per ID slot, static items, optional hash); totals, `notAsUnitySays` and `unityOnly`. The area table was already in `multiplayer_status` `areas` (G-11: owner, replicas, holders, version), so nothing was added there; **a buffer version per area waits for G-12**, which makes one. The new bridge tool `areas_compare` reads the area table and streaming list of every running copy in parallel and says whether the tables agree (version, areas, who decides, owner, holders with role and claim number), whether each client's loaded areas are its holdings in the host's table, and which world scenes a client has loaded that the host has not; it reads again for up to `settle` seconds while they differ. Seen: on A, the 36 `World_x_y` tiles listed, the 4 loaded ones (and every other loaded streaming scene) exactly those of `/state` `scenes`; `areas_compare` agreeing with B joined (v13), after B's warp to the orchard with streaming on (v22), and with A's streaming for remote hobbits off (v37, B owner of the six orchard tiles A lacked, listed as loaded on B and not on A); one read caught B a version behind as A took the tiles over, the next agreed.
- **Needs:** G-11 for the owner part. **Repo:** TOTS_MCP (TOTS_Control, bridge), and this mod's `multiplayer_status`.
- **What:** `GET /world/streaming` in TOTS_Control: every `StreamingScene` with its path, loaded or not, `LoadCount`, buffer size and item count. `multiplayer_status` adds the area table (owner, replicas, buffer version). The bridge gets an `instance` argument on `game_api` (or a compare tool) so one call can read A and B.
- **Done means:** on A, `/world/streaming` lists the `World_x_y` tiles with load states matching `/state` `scenes`; one call returns the area tables of both instances, and they agree.

### G-12 — Area state transfer: host to loading player, owner snapshots in the fallback — done 2026-11-19
- **Done:** seen in game on 2026-11-19 (`TEST-RUNS.md`), two instances over Photon and two test bots, on the build that was committed. `AreaStateService` (packets `AreaStateRequest`, `AreaStateChunk`, `AreaSnapshotRequest`; `AreaState`, `StreamingScene_Patches`): a client asks the host for an area's copy the moment the scene is queued to load, and its load waits after Unity has loaded the scene and before `StreamingScene.LoadEnd` reads the buffer until the copy is in (at most 20 s). The host answers from its live scene (written as an unload writes it, PreWrite's GPU read-back included), after its own load if it is loading it, or after 1 s for that load to start; else with its stored buffer, after a fresh snapshot from the owner if a client owns the area. A copy is the buffer plus the `ItemManager` records of the items it refers to (dynamic items, forage spawners' items, item finders' targets, the bed of a planted plant); the receiver makes the items it lacks and updates the others unless they are shown in a loaded scene. Owners (the fallback) send a snapshot every 5 s while it changes, a final one as they unload the area, and one when the host asks: another player loading it, the host loading it (its own load waits for that snapshot, at most 10 s), a player joining (the join snapshot waits for every owner, at most 5 s). The host stores each as the scene's buffer, merges the item records and counts a version per area (`multiplayer_status` `areas`: each entry's `version`, and `state` with the copies, counters and log). **Where forage state lives (answered):** per tile. `World_Additive_Foraging` holds nothing (no static or dynamic items, a 28-byte buffer); each forage spawner (`ItemSpawnerLocation` + `ItemSpawner`) is a static item of a `World_x_y` tile (90-120 static items per tile), its shown forageables are that tile's dynamic items, and the spawner keeps the IDs of its items, hidden ones included. Seen: (1) A picked a Chanterelle and a Penny Bun in the orchard, went home; B warped there: B's six tiles waited 0.5-1.2 s for A's copies (A reloaded them for B's hobbit) and B showed 17 usable forageables within 40 m, A's 19 less the 2 picked. (2) A picked a Hops and a Pepperwort by the Green Dragon and stayed; B (whose copy of that tile was its own, written when it left at the join) warped there: A's live copy in 0.46 s, both plants gone on B. (3) Streaming off: B owned the orchard tile `World_1_3` (handed to it when A left), picked a Penny Bun and a Sperage: A's copy went from v3 to v4 by B's periodic snapshot (45 item records, 2 fewer); B warped home (final snapshot, same content); A warped there: both plants gone on A. (4) B, owner of its home tiles, picked twice (both reached A by periodic snapshots, `World_3_2` v7) and a third time, and was killed 0.25 s later: A logged `its owner Player2 left the room; the host keeps its last copy (v7 … 33.9 s old)`, the areas unowned; A loading the tile showed the first two picks gone and the third plant back (lost, as designed). (5) Two bots joined while B owned two tiles: before each join snapshot the host asked B and had both snapshots in 0.46-0.47 s. Found and fixed in the run: an owner's final snapshot can arrive before its release, and the host then waited 5 s for a snapshot it had (its own load of that area held); seen gone on the committed build. Not seen: three real players (an owner other than the loader), the Steam transport, a client's camera or cutscene loading a tile the host lacks, gardens and decorations (their items travel the same way; G-17, G-18). Left for G-13, and closed there: an owner did not freeze its area while it sent a snapshot, a replica's own changes to an area it did not decide were not sent (they were overwritten at its next load), and changes the authority made after a copy was sent did not reach a replica that had the area loaded.
- **Needs:** G-09, G-11; H-03 helps.
- **Seen in G-09 (2026-11-19):** B's first visit to Day Dreamer's Orchard after joining refreshed its forage spawners on both games, with different results: two Wild Beef on A (which loaded the orchard for B's hobbit) and one on B, each in its own ID range. A client loading an area from its own copy makes its own random draws; it has to load the host's state.
- **Shrunk by G-06:** the common path is one direction: a client about to load an area gets the host's latest state of it (the host writes it from its live scene when loaded, else sends its buffer) and holds `LoadEnd` until it has it. Owner snapshots to the host, the freeze when the host arrives, and periodic snapshots are needed only for the fallback areas of G-11.
- **Game:** `StreamingScene.Write` / `Read` / `m_Buffer` (a buffer stores items by `ItemID`, so the `ItemManager` records of those items travel with it), `StreamingScene.LoadEnd` (a load must wait for the latest buffer), `StreamingManager` load queue.
- **Authority:** the host's copy is canonical and goes to every player loading the area; owners (fallback only) snapshot to the host; the host stores, versions and relays; handoffs as in `14-authority-and-areas.md`.
- **Done means:** A picks forageables in the orchard with the game's own interaction (`gather`) while B is elsewhere; B then warps there: the picked plants are gone on B too (B loaded A's state, not its own buffer). The same for an area A has loaded and B has not visited since the join. Fallback, with A's streaming switched off (G-11): B owns the orchard, picks there and warps home: A's copy of the orchard (H-03) has a new version, and when A warps there the plants are gone on A too. B killed mid-change while owning (process killed): A keeps the last periodic snapshot and the area becomes unowned. A join while B owns an area: the joiner's world has B's latest changes.

## Phase 4 — Doing things together

### G-13 — Foraging — done 2026-11-19
- **Done:** seen in game on 2026-11-19 (`TEST-RUNS.md`), two instances over Photon. Built the shared request, apply and broadcast helper the next tasks reuse: `WorldActionService` (packets `WorldActionRequest`, `WorldActionResult` (Host-sequenced), `WorldActionRefused`; `WorldAction`, `IWorldActionHandler`; `systems/16-world-actions.md`). Foraging is its first handler (`ForagePickHandler`, `ForageableItem_Patches`): the game deciding the plant's area (the host, or the owner in the fallback) picks with the game's own code and announces it; any other game's Use asks it instead and picks nothing until the answer, then runs the game's own pick for its player (backpack, "item gained" prompt, club XP, `ForageablePicked`). The first request to reach the authority wins; a refusal plays the game's failed-pick sound (the backpack-full prompt for no room). An owner freezes an area from the moment the host asks for its take-over snapshot (its own picks there become requests). Seen: (1)-(2) A and B by four Hedge Mustards; B `gather`: `pending` at Use, picked 0.50 s later; A's list lost the plant when A decided it (within B's 0.50 s round trip), B's backpack 1 → 2, A's unchanged. (3) Both picked one plant in the same millisecond (`multiplayer_test_pick {at}`): A, the authority, got it; B's request reached A 0.25 s later and was refused (`gone`), B's backpack unchanged; with B firing 0.3 s first, B got it and A's own pick found the plant gone. (4) B picked a Penny Bun and a Sperage in the orchard, which A had loaded only for B's hobbit (A 135 m away); B went home (A unloaded the orchard), A warped there: both gone (15 → 13 forageables). (5) A's streaming off, B rejoined and owned the four orchard tiles; B picked a Puffball and a Chanterelle as owner (announced; A applied both to its item records, its copy v3 by B's periodic snapshot); A warped in: B froze the four tiles at the take-over request, B's next pick went to A as a request (granted in 0.46 s); both games then listed the same 10 forageables, all three of B's picks gone. Also: A's pick reached B (which had the tile loaded) within 0.8 s; a raspberry bush picked by B left the bush empty on both and a Raspberry in B's backpack. TOTS_MCP: `gather` waits for a pick another game has to confirm (`pending`). G-12's three open items are closed (a replica's pick, the authority's pick reaching a replica, the freeze). Not seen: a request the host holds during its own load, a request passed on to an owner (needs a third player), the failed-pick sound itself (logged since the run), the Steam transport. Not done: pick-ups (`CollectibleInteractionHandler`) are not world actions; a replica's own spawner refresh at a date change (BUG-61, G-19).
- **Needs:** G-12. **Was:** 3.4 (part), F-32.
- **Seen in G-12 (2026-11-19):** forage state is per tile: each spawner is a static item of a `World_x_y` tile and keeps its items' IDs; its shown forageables are that tile's dynamic items (`World_Additive_Foraging` holds nothing). A player loading a tile gets the authority's copy (G-12), so G-13 only has to carry picks made while both have the tile loaded. Until then a pick on a replica stays local and is undone at its next load of the tile, and a pick by the authority does not reach a replica that has the tile loaded.
- **Game:** `ForageableItem.Interact`, `InteractableItem`, `ItemSpawner` / `ItemSpawnerLocation` (refresh), `ForagingManager.NewForageablePickedEvent`, `QuestBehaviourPickSpecificForageable`, `BackpackCapacityPrompt.BackpackFull`.
- **Authority:** the area's authority decides each pick (first request wins); the picked item goes to the picker's backpack; the plant goes for everyone with the area loaded. This task builds the shared request, apply and broadcast helper the next tasks reuse.
- **Done means:** A and B stand by the same forageables. B `gather {item: "Hedge Mustard", count: 1}`: A's `world_forageables` loses it within 1 s, B's backpack gains it, A's does not. Both pick the same plant at once: one gets it, the other is refused in the game's own words. B picks in an area A is not in (A has it loaded through B's hobbit, G-06): A, arriving later, sees B's picks. In a B-owned area (fallback, A's streaming switched off) the same.

### G-14 — Personal inventories and currency
- **Needs:** G-09 (done), G-02. **Was:** 2.2, 3.3 (part), F-31 (part), F-13.
- **Seen in G-09 (2026-11-19):** a joiner's backpack is read from the host's save, so B's held A's items under A's IDs (A's Carrot 1973 among them), each game with its own copy. Items B makes are in its own range (slot 1), so mirroring them on the host cannot clash with the host's.
- **Game:** `InventoryManager` (`Backpack`, `Wardrobe`, `Gardening`, `SeedBag`; `AddCurrency` / `SubtractCurrency`), `ItemManager` records; this mod's `NetworkPlayerData`.
- **Authority:** each player acts on their own; the host mirrors them (with the item records) as the copy it saves.
- **Done means:** B `debug_give` 3 Carrots and `debug_money {add: 100}`: A's `multiplayer_status` (new per-player summary) shows B's backpack and money; A's own backpack and money are unchanged. B picks and sells (G-13, `shop_sell`): the mirror follows.

### G-15 — Shared storage
- **Needs:** G-14. **Was:** 3.3 (part), F-31.
- **Game:** `InventoryManager` household inventories (`Storage`, `Pantry`, `ChickenTrough`, …) and `InventoryManager.Transfer`; `StorageUIScreen`, `StorageAspect.ValidInventories`.
- **Authority:** host; a client's move is a request the host checks against what is still there.
- **Done means:** B `storage_move`s 2 items from its backpack into the pantry: A's `inventory` shows them within 1 s. A takes one out: B's storage screen shows it gone. Both take the last one at once: one gets it, no copy appears.

### G-16 — Giving and trading items between players
- **Needs:** G-14. **Was:** F-39.
- **Game:** no player-to-player exchange exists in the game. Candidates: an interaction on a remote hobbit opening the backpack grid; delivery through the game's own mail (`MailManager.QueueGenericMail`) or rewards (`RewardsManager.QueueReward`). Decide in the task; a control tool comes first either way.
- **Authority:** host moves the item between the two players' inventories (both mirrors) and checks the giver has it.
- **Done means:** A gives B 2 Carrots (`multiplayer_give`, then the in-game way): A's backpack has 2 fewer, B's 2 more, same item IDs. B gives one back. Giving more than you have, or to a full backpack, is refused.

### G-17 — Gardening
- **Needs:** G-13, G-14, G-10. **Was:** 3.4 (part), F-32.
- **Since G-13:** planting, watering and harvesting are world actions (`systems/16-world-actions.md`, "Adding a world action"): one `IWorldActionHandler` each, patched where the game does them; the harvest's `Grant` gives the harvester the item as `ForagePickHandler.Grant` does.
- **Game:** `GardenManager`, `GrowthMedium` / `GrowthMediumAspect`, `Gardenable` / `GardenableAspect` (`UpdatePlantGrowth`, `GrowOneDay`), `Plantable`, `SoilCollider`, `ToolWateringCan` / `WateringCanAspect`, `PlantingDecorationMode`, `Placeable.CheckPlantValidity`; `QuestBehaviourPlantSeeds` / `WaterPlants` / `HarvestPlant`.
- **Authority:** the garden's area authority (the host when it is at home); seeds come from the planter's seed bag, the harvest goes to the harvester's backpack, each player's can holds its own water.
- **Done means:** B plants a lettuce in the garden (`garden_plant`): A's `garden_status` shows it. A waters it: B's shows it watered. After a night (G-19, or `debug_next_day` on A: since G-10 B's clock jumps to A's new morning) both show the same growth stage. B harvests: the lettuce is in B's backpack and gone on A.

### G-18 — Decorating
- **Needs:** G-12, G-15. **Was:** 3.5, F-33.
- **Since G-13:** place, move and stash are world actions (`systems/16-world-actions.md`); taking the item out of shared storage is the host's half, which the helper does not do yet for a client-owned area (add the two-step there).
- **Game:** `DecorationManager` (`CanEnterDecor`, `HomesteadBoundary`), `Placeable` (`CheckMoveValidity`, `DoOnValidPlacement`), `DecorationUtils.UnstashAndDecorate`, `InventoryManager.DoStashedPlaceable`, `HomeDecorDecorateGameState`; `StylingManager` (home styling, global).
- **Authority:** the area's authority places, moves and stashes; taking the item out of shared storage is the host's half (two steps when the area is client-owned).
- **Done means:** B places a chair from storage in the garden (`decorate_place`): it appears on A at the same position and rotation and the storage count drops on both. A moves it (`decorate_move`): B sees it move. B stashes it: gone on A, back in storage. Both in decorate mode at once: no item lost or doubled.

## Phase 5 — Ending the day, saving, coming back

### G-19 — Sleeping and the day transition
- **Needs:** G-10. **Was:** 3.2 (part), F-30.
- **Seen in G-13 (from the game code):** forage spawners refresh on each game's own date change (BUG-61). At the end of the shared night a replica must not refresh the spawners of areas it does not decide; it needs the authority's refresh (the new forageables' items) instead.
- **Game:** `DayTransitionTrigger` (the bed), `DateTimeManager.DoDayTransition`, `DayTransitionController`, `DayTransitionGameState` (`TransitionConfirmation`, `NightCutScene`, `DaySummary`, `SequenceToRoamingFade`), `PlayerSleepController` (`Drowsy`, `FallingAsleep`, `PassedOut`), `DayTransitionEvent`; the autosave after the night.
- **Since G-10** (`systems/15-clock-and-weather.md`): a client in a room starts no night (bed, passing out, debug next day: refused before a `DayTransitionController` is made) and is never drowsy or falls asleep (`PlayerSleepController.UpdatePlayerSleepState` skipped); while the host's night runs the shared clock stops, and at its end the client's clock jumps outright to the host's morning (its date events fire, no night of its own). This task replaces those refusals with the shared night. Not yet seen at midnight.
- **Authority:** host. Proposed rule: a player who confirms the bed waits in bed ("waiting for the others"); when everyone in the room waits, the host starts the night everywhere with one target date. Passing out follows the host's clock, so everyone passes out together. Each game plays its own night; only the host saves.
- **Done means:** A goes to bed (`sleep`): A waits, B's clock keeps running. B goes to bed: both nights start within 1 s and end on the same date at the same time (`/time`). B's game wrote no save file; A's autosave holds both players. Late at night without beds: both pass out together and wake on the same morning.

### G-20 — Saving: only the host writes
- **Needs:** G-12, G-14. **Was:** 3.9, F-37.
- **Game:** `SaveGameManager` (`SaveOperation`, autosaves and their rotation, manual saves from the menu), `StreamingManager`'s block; this mod's `NetworkPlayerSaveDataManager`.
- **Authority:** host. Before writing, it collects fresh area snapshots (G-12) and player data (G-14). A client in a room never writes a world save, and its menus say the host saves.
- **Seen (2026-11-19, G-06's follow-up):** on a client, the wardrobe's "Save Changes & Exit" writes an autosave of the host's world into the save folder, named after the client's hobbit (`[AutoSave]Balbo Smallburrow …`), and the autosave rotation deletes one of the player's old autosaves to make room. Another path this task must close.
- **Done means:** B tries a save (`/saves/save`, and the menu): refused, no file appears. A saves: the file holds both players' records and the changes made in a B-owned area. A quits, loads that save alone: the changes are there.

### G-21 — Leaving and rejoining
- **Needs:** G-01, G-14, G-20. **Was:** 2.1 (rest), 4.4 (part), F-41; BUG-48.
- **Game / code:** `NetworkPlayerSaveDataManager` (`SyncRemotePlayersWithRoom`, `WriteSaveGame` drops absent players today: BUG-55), `PlayerStatusNetworkEvent` (BUG-48), `RealtimeConnectionController.RejoinRoom`. Photon refuses a join while the player's previous actor is still in the room (32746), which a killed process leaves behind until Photon times it out.
- **Authority:** host keeps absent players' records; areas the leaver owned are handed on (G-12).
- **Done means:** B leaves (`multiplayer_leave`): its hobbit goes on A and its areas are handed on. B joins again: its backpack, money, look and position are as they were. A saves, quits, reloads and hosts; B rejoins: the same. B's process killed: A shows B inactive and then gone, never as a new join.

### G-22 — Goal acceptance run
- **Needs:** all of the above.
- **Done means:** one session on two instances, recorded in `TEST-RUNS.md`: B joins A; both walk to the orchard and forage; A gives B items; B stores some in the pantry; both plant and water; B places furniture; both sleep to the next day; they harvest; A saves and quits; A loads and hosts again; B rejoins; everything is where it was, both inventories intact.

## After the goal

Same format, to be detailed when they come up. Each starts by deciding shared or per player.

| # | Task | Game | Likely authority |
|---|---|---|---|
| A-01 | Quests and the story | `QuestManager` (every Articy global), quest steps, dialogue choices | Host; one shared story, steps done by any player count (F-35, was 3.7) |
| A-02 | NPCs | `NPCManager` (spawns and schedules every villager), `NPCMovement`, dialogue with one NPC by two players | Host simulates, clients mirror positions (F-36, was 3.8) |
| A-03 | Relationships and fellowship | `RelationshipManager` (friendship per NPC, village points), `NPCKnownInfoLookup` | Per player for friendship, shared for village points (to decide) |
| A-04 | Shops | `ShopStockHandler`, `BuySell` screens | Host for stock; money per player (G-14) (F-34, was 3.6) |
| A-05 | Mail | `MailManager`, rewards mailed when the backpack is full | Per player (F-34) |
| A-06 | Cooking | the kitchen stations, `Cooking` minigames, meals as new items (G-09) | The player cooking; stations in the home's area (F-38) |
| A-07 | Fishing | `FishingManager` (per-player bad-luck counters), fishing spots | The player fishing; spots per area |
| A-08 | Shared meals with several hobbits | `SharedMealManager`, seats, invitations | Host (F-38, was 3.7) |
| A-09 | Cutscenes | `CutsceneManager`, `QuestCutSceneGameState`, night scenes | Host decides who watches; the other player is held or carries on |
| A-10 | Weather and festivals | `SetWeatherConditionOverride`, festival day periods (`ApplyFestivalChanges`) | Host (beyond G-10) |
| A-11 | Unlocks, clubs, tutorials | `UnlockManager` (global), `ClubManager`, `ClubMissionController`, `TutorialManager` (local) | Host; tutorials stay local |

## Later milestones

### M4 — Robustness

| # | Item | Refs |
|---|---|---|
| 4.2 | Missing-packet recovery ("light sync" / "full sync"), or drop custom sequencing in favour of the transport's ordering (the replay of parked packets was done in G-02; a gap in the host's IDs is now logged and applied anyway) | `ALTERNATIVES.md` §3; TODOs in `ANetworkService.cs` |
| 4.3 | Host migration: hand over sequence state, world authority and area buffers, or end the session cleanly | F-40 |
| 4.4 | Reconnect to the same room and resync; decide what happens when the room has gone (rejoin itself is G-21) | F-41 |
| 4.7 | Replace reflection dispatch with cached typed delegates | `05-packet-pipeline.md` |
| 4.9 | Mod and game version check on join | F-42 |

### M5 — Session UX

| # | Item | Refs |
|---|---|---|
| 1.12 | Create a room for **New Game** too, or explicitly keep it offline (today it is offline) | — |
| 5.1 | Room code shown to the host; code entry for joiners (rooms are already unlisted and joined by the configured name) | F-50 |
| 5.2 | Private rooms / password | F-51 |
| 5.3 | In-game lobby or player list panel | F-52 |
| 5.4 | Chat UI | F-53 |
| 5.5 | Kick from UI or chat command (the packet itself is routable now) | F-54 |
| 5.6 | Connection status and error messages in the game's own UI style | F-55 |
| 5.7 | Confirm the plugin's settings show up in the ModdingTools "Mods" tab; tidy labels and descriptions | F-56; `reference/MODDINGTOOLS.md` |

### M6 — Release

| # | Item |
|---|---|
| 1.13 | The Steam transport (a second `IRealtimeLayer`, picked in the settings) is written and has never run: run the goal's checks on it. **Needs the user:** two Steam accounts on two machines (one machine's two instances share one Steam identity) |
| 6.1 | Decide on the network provider and its cost/limits for public use (`ALTERNATIVES.md` §1) |
| 6.2 | Player-facing install and troubleshooting guide |
| 6.3 | Nexus package contents and dependency declaration on ModdingTools |
| 6.4 | Licence check for redistributing the Photon SDK source and DLLs |

## Done before this plan

Written and compiling on `fix/bugs`; the ones seen in game are in `TEST-RUNS.md`.

| # | Item |
|---|---|
| 1.1 | Register network event types explicitly at plugin start |
| 1.2 | Stop running pre-send hooks on receive |
| 1.3 | Correct transport results: `CreateRoom`, disconnect-during-connect, `JoinRoom` retries, empty-payload packing |
| 1.4 | Timeouts on every awaited transport operation and on the Multiplayer button |
| 1.5 | Host: return the real save bytes; drive the save operation without blocking (seen 2026-11-15) |
| 1.6 | Client: load from the received bytes, reporting a valid save version (seen 2026-11-19) |
| 1.6b | Log exceptions from this mod's own save-system methods |
| 1.8 | Send each service's own sequence table; clear `m_IsSynced` on leave |
| 1.10 | Remove automatic bot spawn; make the bot's save service a no-op; guard `OnWorldLoaded` |
| 1.11 | Joining when no room exists is an error, shown only in the log (seen 2026-11-19) |
| 2.2 | Vanilla owns the household inventories |
| 2.3 | Hobbits for players already in the room on join; destroyed on leave; cleared on world unload (seen 2026-11-19) |
| 2.7 | Remote hobbit activation order |
| 3.1 | Replication model: decided in `systems/14-authority-and-areas.md` |
| 4.1 | Widen sequence and actor IDs; fix the out-of-order drain |
| 4.5 | Enforce authority on send; verify original sender (host-side validation of contents is F-44) |
| 4.6 | Fix the transport callbacks that complete the wrong waiter |
| 4.8 | Cheaper ping |

## TODOs already in the code

| Location | Note |
|---|---|
| `Example/Services/ANetworkService.cs`, above `m_NextSequenceID` | local and per-player sequence IDs; verify sequence; light sync; full sync |
| `Example/RealtimeConnectionController.cs`, `SendRequest` | sync state before sending a request |
| `Example/NetworkObjectCollection.cs`, `OnObjectDestroyed` and `OnObjectUpdated` | host rebroadcast of object destroy/update |
| `SaveData/NetworkPlayerData.cs`, `WriteSaveGame` and `ReadSaveGame` | local vs remote players when saving/loading |
| `RealtimeService/.../Mock/MockRealtimeService.cs` (four places) | mock layer gaps |
