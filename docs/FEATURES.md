# Features

Status reflects the code as read. "Seen in game" in the notes means the feature was observed working in a run recorded in `TEST-RUNS.md`; everything else has not been observed.

- **Built** — code path is complete.
- **Partial** — written, but blocked by a listed bug or missing a piece.
- **Stub** — types or hooks exist; no behaviour.
- **Missing** — nothing in the repo.

## Current

### Networking core

| ID | Feature | Status | Notes |
|---|---|---|---|
| F-01 | Connect to Photon in a configurable region | Built | seen in game |
| F-02 | Create a room when a save is loaded | Built | seen in game; loads offline if no room within 10 s (that part untested) |
| F-03 | Join a named room from the main menu | Built | name comes from the config (`Room Name`); the join itself seen in game from a second instance through `multiplayer_join`, which calls the same code (2026-11-19); the button has not been pressed |
| F-04 | Leave room on quit | Built | fire-and-forget; seen in game |
| F-05 | Auto reconnect / rejoin | Partial | no resync; recreates the room if it has gone |
| F-06 | Player list, host flag, player properties (name, colour, ping) | Built | main client only; a joiner appearing in the host's list seen in game |
| F-07 | Room properties (max players, visibility, open) | Built | no UI |
| F-08 | Typed packets with authority and sequencing rules | Partial | no recovery of a missing packet (`BACKLOG.md` 4.2); `Owned` not implemented; Host sequencing (chat) seen in game |
| F-09 | Late-join sync handshake per service | Built | asks at once, one snapshot instant for every service, parked packets replayed after the world load (G-02); seen in game with two instances |
| F-10 | Ping measurement | Built | transport round-trip time; untested in game |
| F-11 | Transport abstraction (`IRealtimeLayer`) with Photon, Steam and mock implementations; `Multiplayer` / `Transport` picks Photon or Steam | Built | Photon and the settings dropdown seen in game; Steam never run (needs two Steam accounts); mock not wired in |

### Game integration

| ID | Feature | Status | Notes |
|---|---|---|---|
| F-12 | Transfer the host's world to a joining client | Partial | deflated and sent in 16 KB pieces (G-03); seen in game: the largest local save (584 KB of snapshot, 83 KB sent) loaded by a client, and a lost or late piece failing the join cleanly (a second instance, 2026-11-19); nothing replicated after the join |
| F-13 | Multi-player save data (per-player inventories and hobbit data; household inventories stay with the game) | Partial | Player identity stable since G-01; personal inventories and coins mirrored on the host and kept across a rejoin, seen 2026-11-19 (G-14); only the host saves (G-20); absent players' records, with where they stood, kept in the host's world and its saves, and a rejoin after a save and reload seen 2026-11-19 (G-21) |
| F-14 | Spawn a hobbit for a remote player | Partial | follows the room; moves with its owner (F-20), animates (F-21: walking, skipping, tools, generic animations; G-07), wears its owner's look and a name tag (F-22, F-23; G-08); spawn and removal seen in game, on the host and on a real client |
| F-20 | Position and rotation sync with interpolation | Built | G-05: owner sends 10 a second unreliably, the host relays, receivers play back 0.15 s behind; seen in game 2026-11-19 (two instances: 0.375 s behind over Photon US East, warps at once); the Steam send is untested |
| F-15 | "Multiplayer" main-menu button | Built | no feedback while joining |
| F-16 | Text chat transport and history sync | Done | the chat window and bubbles are F-53 (5.4) |
| F-17 | `!name` chat command | Built | untested in game |
| F-18 | Kick player | Partial | routable; nothing triggers it yet; untested in game |
| F-19 | Replicated network objects | Stub | dormant, see `07-network-objects.md` |

### Tooling

| ID | Feature | Status | Notes |
|---|---|---|---|
| F-90 | In-process simulated players | Built | opt-in via config or the control tools (`multiplayer_bot_spawn` / `_remove`); Photon only; seen in game |
| F-91 | On-screen network overlay | Built | always on; seen in game, where it covers the quest tracker |
| F-92 | Save/load tracing patches | Built | off unless `Debug` / `Trace Logging` is on |
| F-93 | Build-and-deploy to the game folder, Nexus package folder | Built | deploys on every full build; seen working |
| F-98 | Control tools for AI agents (status, host, join, leave, configure, bots) | Built | registered with TOTS_Control (TOTS_MCP repo) when it is installed, unused without it; all seen in game, a successful join from a second instance included (`systems/13-control-tools.md`) |
| F-99 | Two game instances on one machine as host and client | Built | a recipe, not code (`TESTING.md`): Steam's launch environment and a second BepInEx folder; seen 2026-11-19; the TOTS_MCP bridge launches and tracks both copies since H-01 (`game_launch {instance: 2}`) |

## Proposed

Grouped to match `BACKLOG.md` milestones.

### Seeing each other (M2)

| ID | Feature |
|---|---|
| F-21 | Animation sync (locomotion, tools, sitting, eating): locomotion, tools and generic animations done (G-07, seen 2026-11-19); emotes, sitting and eating not yet |
| F-22 | Appearance and clothing sync: done (G-08, seen 2026-11-19); a joiner new to a world takes its look from one of their own saves (`Multiplayer` / `Appearance Save`) and gets the game's wardrobe to change it (1.12, 2026-11-26), one coming back wears the look its record there holds; a change at the wardrobe shows on the other games (BUG-71, seen 2026-11-21: weight, hair, clothes, colours, skin, personality; the host's own hobbit wears its save's look) |
| F-23 | Name tags; optional player colour: name tags done (G-08, seen 2026-11-19); since A-17 the tag shows the hobbit's own name, and a rename shows on the other games within about 0.6 s (seen 2026-11-22); no player colour |
| F-24 | Map markers for other players |

### Shared world (M3)

| ID | Feature |
|---|---|
| F-30 | Shared clock, calendar and weather; rule for sleeping/ending the day (done: the clock G-10, the shared night G-19, both seen 2026-11-19; the host's bed ends the day for everyone and everyone passes out together at midnight G-23, seen 2026-11-21; everyone-in-bed as a room option is A-13; festivals, the host's for everyone, A-10, seen 2026-11-22) |
| F-31 | Shared storage and pantry; per-player backpack (done: per-player backpack G-14, the storage screen's moves and trash decided by the host G-15, both seen 2026-11-19; decorating's take and stash decided by the host G-18; purchases decided by the host A-04, seen 2026-11-21; cooking and rewards still change a client's copy only; the pantry's own screen opened on both games after an orchard walk and three shared nights, a client storing and taking out through it, seen 2026-11-21: G-22's BUG-66 was the test harness's) |
| F-32 | Shared garden, foraging and fishing state (done: foraging G-13, forage refreshes G-19, gardening G-17, all seen 2026-11-19; fishing A-07, seen 2026-11-21: each location's fish shadows run by the area's authority and mirrored, a shadow claimed by the first fisher whose lure it notices, the catch in the fisher's backpack, each player's "times not caught" counters in their record, the fisher's poses shown) |
| F-33 | Shared home decoration and placeables (done: furniture and decorations taken, placed, moved and put away, G-18, seen 2026-11-19; home styling: walls, floors, colours and shapes, each change ordered by the host, A-12, seen 2026-11-21) |
| F-34 | Shops, currency and mail (done: the stock is the host's and every purchase is decided by the host, only the host restocks, the coins are each player's, A-04 and G-14, seen 2026-11-21; mail is each player's, a client's kept in its record on the host, a reward's household items the household's, A-05, seen 2026-11-21) |
| F-35 | Quests, relationships, clubs and shared meals (clubs done, A-11, seen 2026-11-21: each player's club XP, levels, missions and tutorials their own, a client's kept in its record on the host; unlocks the household's, shared at once. Relationships done, A-03, seen 2026-11-21: what each player knows of the villagers and the rewards waiting for them in a villager's dialogue their own, a client's kept in its record on the host; the village points, the fellowship meter, the household's, shared at once; friendship the household's too, A-21, seen 2026-11-27 (the user's decision): one value for everyone, each level's reward for every player with its village point once, a joiner given the rewards of the levels reached since. Cutscenes done, A-09, seen 2026-11-21 with replays: each player watches their own game's cutscenes and the others carry on, a watcher's name tag says so; no cutscene suppresses the villagers or sets the shared clock for the others; which story cutscenes everyone watches together is A-01's. Shared meals done, A-08, seen 2026-11-21: the household's one queued meal (any player invites, the host decides), run by the player who rings the bell, whose game drives the guests; the others see the guests, the table and the players at it, and the guests' friendship, the household's, is added once. Quests: first slice done, A-01, seen 2026-11-22: one story for the household, run by the host; a client's steps (a dialogue's end, a quest behaviour, a script) asked of the host, every game takes the host's changes, fingerprints keep them equal; what a quest does to "the player" (forced dialogues, story rewards, teleports, cutscenes, letters) on the acting player's game; story cutscenes for everyone and the cookbook's counts still to do) |
| F-36 | NPC movement and schedules driven by the host (done: A-02, seen 2026-11-21: the host runs every named villager, clients show the host's interpolated; the talking player's game drives the villager it talks to, one talker per villager; the host animates villagers near remote hobbits; background villagers and animals are the host's too, placed around every player, A-14, seen 2026-11-25) |
| F-37 | Host-owned world save; clients keep only their own character slice |
| F-38 | Co-op cooking and shared meals with several hobbits (cooking done: one cook per kitchen, the pantry's ingredients and meals decided by the host, the cook's poses shown, A-06, seen 2026-11-21; shared meals done, A-08, seen 2026-11-21: the household's one meal, run by the player who rings the bell, the dishes on every game, the household's pantry dishes eaten everywhere, the friendship the household's, added once, A-21, the thank-you letters the runner's) |
| F-39 | Trading / giving items between players (giving done: G-16, seen 2026-11-19: the backpack screen next to another player's hobbit, or `multiplayer_give`; the host decides; no coins, no two-sided trade) |

### Robustness (M4)

| ID | Feature |
|---|---|
| F-40 | Host migration, or a clean "host left" ending (the clean ending done 2026-11-29, 4.4 case 5: every client leaves the room when the host leaves, on every transport, is asked whether to save its copy, and goes to the main menu; no migration, the user's decision the same day) |
| F-41 | Rejoin after a drop without losing progress (a player who leaves or drops and joins again from the main menu keeps their record: G-21; an automatic in-world rejoin after a drop is `BACKLOG.md` 4.4) |
| F-42 | Version handshake: mod version, game version, and content-mod list (done 2026-11-22 as 4.9: the mod, the game and every other mod must match, the user's decision) |
| F-43 | Packet rate limiting and size guards |
| F-44 | Host-side validation of client actions |

### Session UX (M5)

| ID | Feature |
|---|---|
| F-50 | ~~Room code: host sees it, joiner types it~~ (done by earlier work, closed 2026-11-26: the install's random room name, shown to the host in Host Game, the hosting message, the metre and the Lorebook's Players tab, typed in the Multiplayer menu; `BACKLOG.md` 5.1) |
| F-51 | Private / password rooms |
| F-52 | ~~Lobby and player list UI~~ (done: the open rooms before a join, 5.9 part 3, 2026-11-23; the Lorebook's Players tab in a room, 5.3, 2026-11-26) |
| F-53 | ~~Chat window: typed messages and speech bubbles over nearby hobbits~~ (done 2026-11-25, `BACKLOG.md` 5.4, `systems/20-chat.md`) |
| F-54 | ~~Kick / ban from the UI~~ (done 2026-11-26: the Lorebook's Players tab's Remove and Remove and block, the block until the host's room ends; `BACKLOG.md` 5.5) |
| F-55 | ~~Connection status and error dialogs~~ (done by earlier work, closed 2026-11-26: `SessionNotice`, the Multiplayer menu's failures in words, the metre; `BACKLOG.md` 5.6) |
| F-56 | Settings in the ModdingTools "Mods" tab — ModdingTools already builds this from every plugin's BepInEx config entries, so it may only need confirming in game and tidying of labels |
| F-57 | Steam friend invites and "Join game" (first slice done 2026-11-30, backlog 5.11: Join Game in the friends list, Invite Steam friends in the Players tab, a friend's invite or Join Game taken on the main menu or in a world; seen with one Steam account only, `systems/02-transport-layer.md`, Steam friends) |
| F-58 | Emotes or quick-chat |

### Tooling

| ID | Feature |
|---|---|
| F-94 | Debug menu: spawn/remove bot, force resync, dump service state |
| F-95 | Offline test harness on `MockRealtimeService` |
| F-96 | Unit tests for sequencing and serialization (logic that needs no game) |
| F-97 | Packet log with sizes and rates |
