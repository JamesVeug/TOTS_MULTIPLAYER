# In-game test runs

What has actually been seen working in the running game, newest first. Everything else in these docs is from reading code. "Seen" means a line in `BepInEx\LogOutput.log` or something on screen; it does not mean the feature is finished.

## 2026-11-19 — two game instances, a real client joins, Photon, one machine

The first time a second copy of the game ran beside the first, and the first real client join. Driven by an agent through TOTS_Control on both copies (ports 8765 and 8766) and the installed TOTS_MCP bridge (`game_api`, `game_select_instance`). How it is done is in `TESTING.md`.

**Setup:** Multiplayer 0.1.0 (the build of commit 869926b), TOTS_Control and ModdingTools 0.4.0 as installed. Instance A: the normal `BepInEx` folder, its `Transport` switched from `Steam` to `Photon` and `Spawn Test Bot` from `true` to `false` for the run (both put back afterwards, the config files byte-identical to before). Instance B: `BepInEx_P2` (junctions to `core`, `plugins`, `patchers`; its own `config`: port 8766, Auto Continue off, `Player Name = Player2`, Photon, no bot), started with Steam's launch environment and `--doorstop-target-assembly`. Save "MrPlayer Tunnelly 04th Summer 1390, 09_30 AM"; saves backed up first (`20261119-020609-before-two-instances`), nothing was written during the run, 17/17 identical afterwards.

**What was done:** A: `game_quickstart` (Continue hosted `E9E4B322`). B: three launch attempts (below), then main menu, `POST /mods/multiplayer/join {room: E9E4B322}`, wait until the player can move. B walked 9 m. Both quit.

### Seen working

| What | Evidence |
|---|---|
| A second copy of the game on one machine, with its own BepInEx folder, log and control server | B's `BepInEx_P2\LogOutput.log`; `Control server listening on http://127.0.0.1:8766/`; both copies' `/state` answered |
| Both copies on Photon at once, each with its own connection | `Connected to Photon Master server.` in both logs |
| **A real client joining a hosted room** (F-03's code path, through `multiplayer_join`) | `joined: E9E4B322`, `localIsHost: false`, actor 2, both players listed on both copies |
| The late-join sync with a real client, all four services | `Service is now synced with the host.` four times on B |
| **A client receiving and loading the host's world** (F-12) | A: `SaveGameManagerService saved the world into 484854 bytes`; B: `received a world of 484854 bytes (save version 5) from the host`, `Multiplayer loading world`, then in the world with the player able to move, about 30 s after the join |
| The save system on the client: the host's player data read, a hobbit for the host | B: `[NetworkPlayerSaveDataManagerDone] ReadSaveGame`, `Remote Hobbit created`; B's `remoteHobbits` lists `Player` |
| A hobbit for the client on the host | A: `Player Player2 doesn't have data yet. So creating it.`, `Hobbit initialized: Player2` |
| The same quest, HUD and world on the client as on the host | B's screenshot: "Finding Your Feet", the same scenes loaded on both (`World_2_1` to `World_3_3`, `HouseInterior`, the additive scenes) |
| No exceptions on the client from the join and load | B's log: warnings only (the game's own collider and node-group warnings) |

### Problems seen

- **The game's Steam DRM stub stops a plain second launch.** `TotS.exe` started directly (as the bridge does) hands the launch to Steam, which starts the game without its command line (A's parent was `steam.exe`, its command line just the exe) and refuses a second copy while one runs: the second attempt exited with code 53 after 0.3 s, before Unity wrote a log; the first had gone the same way. Starting it with Steam's launch environment variables works (`TESTING.md`). The bridge's `game_launch {arguments}` therefore never reaches the game.
- **The clocks are not shared.** Read within a second of each other after the join, A showed 12:54 PM and B 12:33 PM: B started from the time in the snapshot and both then ran on their own, 21 game minutes apart (backlog G-10).
- **Remote hobbits stand where they appeared.** B walked 9 m; A still had B's hobbit at the spawn point (-1.49, 4.49, -30.62). Expected: there is no movement sync (G-05).
- **Both local hobbits started at the same spot.** B's own hobbit and its copy of A's hobbit both appeared at the spawn point by the pond, while A's real hobbit stood at the Ivy Bush. Where a joiner's and the remote hobbits' first positions come from is part of G-05 and G-21.
- **`room.playerCount` was 1 on A** with two players (BUG-51); 2 on B, which joined after both were there.
- **Harness:** `game_quit` on B said the game was still running after 20 s although B had quit (it counts every `TotS.exe`; A was still up). `read_log` only reads A's log.
- **Memory:** A used 5.1 GB, B 4.3 GB; 1.3 GB of 32 GB was left free with the user's other programs open.

### Not exercised

- The Multiplayer button itself (the join tool calls the same `JoinRoom`).
- Chat, a second join, leaving with the world loaded on the client, the client quitting to the main menu.
- Anything done by one player reaching the other: no world events are synced yet.
- The Steam transport (both copies are the same Steam user).

## 2026-11-19 — control tools, host and bots, Photon, one machine

The first run of the control tools (`systems/13-control-tools.md`), driven by an agent through TOTS_Control and a scratch build of the TOTS_MCP bridge over stdio.

**Setup:** Multiplayer 0.1.0 (this date's build), `Transport` switched from `Steam` to `Photon` for the run and back afterwards, `Spawn Test Bot = true` (already set), ModdingTools with Auto Continue Save on, TOTS_Control with mod tools. Save "MrPlayer Tunnelly 04th Summer 1390, 09_30 AM". Two game starts; the saves were backed up first and are byte-identical afterwards (17/17).

**What was done:** the game started, ModdingTools pressed Continue, the mod hosted `E9E4B322` and the config's bot `Bot_1` joined. Then, through the tools: remove `Bot_1`; leave; try to join in the world; host `MCPT1119A`; rename the player; spawn a bot; read the status; try bad arguments; leave with the bot still in the room; remove the bot. After the fix below, a second start: leave with `Bot_1` in the room, remove it; force a join of a room that does not exist.

### Seen working

| What | Evidence |
|---|---|
| TOTS_Control finding and registering the tools | `Mod tools: Multiplayer 0.1.0 added 7 under /mods/multiplayer/: status, host, join, leave, configure, bot_spawn, bot_remove` |
| `multiplayer_status`, and TOTS_Control's `/state` using it | room, host flag, both players with user and actor ids, `bot: true` on the bot, the bot's state, its hobbit's position; `game_status` showed the same with `source: multiplayer_status` |
| Removing a bot while in the room, and its hobbit going (F-14 removal) | `removed: [Bot_1]` in 0.3 s; the next status had no remote hobbit |
| Leaving a room with the world loaded | `left: E9E4B322`, state `Connected` |
| Hosting a room from inside a world (`multiplayer_host`) | `hosted: MCPT1119A`, `localIsHost: true` |
| Sending a new player name to the room | `multiplayer_configure {playerName: AgentHost}`: the player list showed `AgentHost` |
| Spawning a bot into the hosted room | `bot: Bot_2, joined: true` in 3 s; 5 s later its hobbit was in the world |
| Refusals | join while in the world: 409; host while in a room: 409; `maxPlayers: 999`: 400; GET on a tool that changes things: 405 |
| The other players' hobbits going when we leave (after the fix below) | `left: E9E4B322` with `Bot_1` still in the room: `remoteHobbits: []` in the same answer |
| A join of a room nobody hosts failing cleanly (the Multiplayer button's code path) | 409 `couldn't join room 'NOSUCHROOM-7f3a91c2e8': 32758: ... Game does not exist` |

### Problems seen

- **Leaving the room left the remote hobbits in the world.** The first leave with `Bot_2` in the room kept its hobbit after the leave and after the bot was removed: nothing re-checked the hobbits when the room was left. Fixed the same day (`NetworkPlayerSaveDataManager` listens for the room being left) and seen working on the second start.
- **`room.playerCount` stayed 1 with two players in the room** (BUG-51).
- **A failed join tries three times and leaves the state at `JoiningRoom`** (BUG-52, BUG-53).
- **The local player's user ID changed** when it left `E9E4B322` and hosted `MCPT1119A` (`847da480…` to `e4bd4b89…`): BUG-42 within one session.

### Not exercised

- A join that succeeds, and the joiner loading the host's world: it needs a second client hosting (another machine, or a second game instance on Photon).
- The Steam transport.
- The mod with TOTS_Control absent. Nothing references it (`Multiplayer.dll`'s references were listed), so nothing changes there.

## 2026-11-15 — host and one bot, Photon, one machine

The first time the mod was run after the 41 review fixes and the Steam transport were written.

**Setup:** Multiplayer 0.1.0 (this date's build, `SteamServiceLayer.dll` deployed), `Multiplayer` / `Transport` = `Photon`, ModdingTools 0.4.0, a few JSON content mods, a save that had never been written by this mod.

**What was done:** start the game → load the save (bot off) → quit to the main menu → open Settings → Mods and turn on `Spawn Test Bot` → load the save again.

### Seen working

| What | Evidence |
|---|---|
| Deploy target, and the game loading all five DLLs | `Loading [Multiplayer 0.1.0]`, `Loaded TOTS Multiplayer!` |
| Connect to Photon at startup (F-01) | `Connected to Photon server successfully.` |
| Hosting a room when a save is loaded, twice in one session (F-02) | `Created room: E9E4B322`, then the world loaded |
| Leaving the room on quit to the main menu (F-04) | `Leaving room...` / `Left room successfully.` |
| The save system registering on world load, and the local player being made from the game's own data on a save without mod data | `ReadEmptySaveGame`, `Making the local player from the game's own save data`, `TotS.Player changed from  to Player(Clone)` |
| The settings in the Mods tab, with `Transport` as a dropdown | `Config entry: Transport (Multiplayer.Configs+TransportType)`, `Setting dropdown value for Transport to 0` |
| The bot: second Photon connection, join by room name (F-90) | `[Bot_1] [Bot] Joined room: E9E4B322` |
| Player list and unique ID for a joiner (F-06) | `Setting unique ID 1 for player Bot_1`, `Player status changed: Bot_1 status: Joined` |
| A hobbit spawned for a remote player (F-14) | `Remote Hobbit created: Player(Clone)`, `Hobbit initialized: Bot_1`; on screen next to the local hobbit, default look, standing still |
| The late-join sync handshake, all four services (F-09) | `RequestSyncServices` received by the host; `Service is now synced with the host.` four times on the bot |
| The host serialising the whole world and sending it (host half of F-12) | `SaveGameManagerService saved the world into 484882 bytes`; the `ServiceSync` carrying it arrived at the bot as one Photon event |
| The on-screen overlay (F-91) | visible, listing `Player` and `Bot_1` |

### Not exercised

- A real second client: the Multiplayer button, receiving and **loading** the host's world (the bot discards it by design), the joiner's own hobbit.
- The Steam transport. Nothing of it has run.
- Chat, kick, reconnect, playing offline when the network is unreachable.
- The remote hobbit being removed when its player leaves.
- A save written with the mod's data in it being read back.

### Problems seen

- **19 `NullReferenceException`s from the game's guide-bird code** (`TotS.Navigation.NavigationBird.Initialise` → `Animator.SetInteger`), all with the same stack. Recorded as BUG-50; the cause is not established.
- **The overlay covers the quest tracker** in the top-left corner. It is always on (`BACKLOG.md` 0.5).

### Numbers

- This save serialises to 484,882 bytes. That went through Photon as a single event here. It is just under Steam's 512 KB per-message limit, which the Steam layer does not depend on (it splits frames over 256 KB).
