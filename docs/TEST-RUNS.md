# In-game test runs

What has actually been seen working in the running game, newest first. Everything else in these docs is from reading code. "Seen" means a line in `BepInEx\LogOutput.log` or something on screen; it does not mean the feature is finished.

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
