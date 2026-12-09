# Features

Every feature by ID, with where it stands (brought up to date 2026-11-30). "Seen" means observed working in a run recorded in `TEST-RUNS.md`, nearly always with two copies of the game on one machine; the backlog task named in the notes has the detail. Status:

- **Done** — built and seen in game.
- **Partial** — built and seen, with a piece missing (said in the notes).
- **Unseen** — built, never observed in game.
- **Stub** — types or hooks only, no behaviour.
- **Open** — not built.

IDs are kept from the first plan (other pages cite them); new ones were added in the free numbers of each group.

## Networking and sessions

| ID | Feature | Status | Notes |
|---|---|---|---|
| F-01 | Connect over a transport | Done | Steam (the default, 6.4), Direct (UDP to the host's address, 6.5) or Photon (for testing, a region picked in the menu, 5.9) |
| F-02 | Host a world | Done | Host Multiplayer in the pause menu, for the world loaded (5.8), a new game's once its opening is over; the main menu's Host Game (1.12) removed 2026-12-10 |
| F-03 | Join a room by name | Done | The Multiplayer menu: name, room name, password, the failure in words (5.9) |
| F-04 | Leave the room on quit | Done | |
| F-05 | Reconnect after a drop | Partial | 60 s of tries, then the host's world loaded again (4.4); seen on Photon and Direct; Steam's half compiled only |
| F-06 | Player list with host, ping and marks | Done | The Lorebook's Players tab (5.3) |
| F-07 | Room properties: max players, public or private, open | Done | `Max Players` 2 to 10, List my room publicly (5.9 part 3) |
| F-08 | Typed packets with authority and sequencing | Done | A client that misses one of the host's packets reloads the host's world (4.2). `Owned` authority not implemented, nothing needs it |
| F-09 | Join handshake: one snapshot, nothing lost after it | Done | G-02 |
| F-10 | Ping | Done | The network metre (Off, On, Full) and the Players tab (5.10) |
| F-11 | Transport abstraction (`IRealtimeLayer`) | Partial | Photon, Steam, Direct and a mock. A Steam client has never run (it needs two Steam accounts on two machines, 1.13); the mock is not wired in |
| F-15 | Multiplayer button on the main menu (Host Game too until 2026-12-10) | Done | 1.12, 5.9 |
| F-16 | Chat transport and history | Done | |
| F-17 | `!name` chat command | Unseen | Sent and kept, never shown in the chat |
| F-18 | Remove a player | Done | The host's Remove and Remove and block in the Players tab (5.5) |
| F-19 | Replicated network objects | Stub | Dormant, `systems/07-network-objects.md` |
| F-40 | A clean end when the host leaves | Done | Each client is told, saves its copy and chooses to play on, go to the menu or quit (4.4 case 5). No host migration, the user's decision (2026-11-29) |
| F-41 | Rejoin without losing progress | Done | A player's record (position, inventories, mail, progress, home) kept in the host's world (G-21, BUG-84) |
| F-42 | Version handshake: the mod, the game and every other mod must match | Done | 4.9 |
| F-43 | Packet rate limiting and size guards | Open | |
| F-44 | Host-side checks of what a client sends | Open | The host decides world actions against its own state, but does not check that a client's own inventory or look is plausible |
| F-50 | Room code | Done | The install's random room name, shown to the host, typed by joiners (5.1) |
| F-51 | Private rooms and passwords | Done | 5.9 parts 2 and 3 |
| F-52 | Room list and player list | Done | Open rooms before a join (5.9 part 3), the Players tab in a room (5.3) |
| F-54 | Remove and block from the UI | Done | The Players tab (5.5), as F-18 |
| F-55 | Connection messages in the game's own style | Done | `SessionNotice`, the menu's status line, the metre (5.6) |
| F-56 | Settings in ModdingTools' Mods tab | Done | Ordered as a player needs them (5.7) |
| F-57 | Steam friends: invites and Join Game | Partial | Join Game in Steam's friends list, Invite Steam friends in the Players tab, a friend's request taken on the main menu or in a world (5.11). Seen with one Steam account only |
| F-59 | Steam Deck | Unseen | Steam's on-screen keyboard for the menu and the chat, the README's Deck setup (6.8); never run on a Deck |

## Seeing each other

| ID | Feature | Status | Notes |
|---|---|---|---|
| F-14 | A hobbit for each remote player | Done | G-05 to G-08 |
| F-20 | Movement with interpolation | Done | 10 a second, played 0.15 s behind, warps at once (G-05) |
| F-21 | Animation | Done | Walking, tools in hand, generic animations (G-07), emotes (A-15), cooking (A-06) and fishing (A-07) poses. A remote player's fishing line and float are not shown |
| F-22 | Looks and clothing | Done | Each player's own look; a joiner's from one of their saves, then the wardrobe (G-08, 1.12, BUG-71) |
| F-23 | Name tags | Done | The hobbit's own name (A-17). No player colour |
| F-24 | Other players on the map | Done | A-16 |
| F-53 | Chat window and speech bubbles | Done | 5.4 |
| F-58 | Emotes | Done | A-15. No quick-chat |

## A shared world

| ID | Feature | Status | Notes |
|---|---|---|---|
| F-12 | The host's world sent to a joiner | Done | Deflated, in pieces, checked (G-03); areas loaded later come from the host's latest copy (G-12) |
| F-13 | Each player's own save data in the host's world | Done | Inventories and coins (G-14), mail (A-05), clubs and progress (A-11, A-03, BUG-84), tools and recipes (A-18b), home (A-18) |
| F-30 | One clock, weather and night | Done | G-10, G-19, G-23 (the host's bed ends the day), A-13 (everyone goes to bed, the host's choice), festivals (A-10) |
| F-31 | Shared stores, own backpack | Done | G-14, G-15; each home's own stores (A-18) |
| F-32 | Foraging, gardening and fishing | Done | G-13, G-17, A-07 |
| F-33 | Decorating and styling | Done | G-18, A-12 |
| F-34 | Shops, coins and mail | Done | A-04, G-14, A-05, the tales' letters to every player (A-18a) |
| F-35 | Story, villagers' friendship, clubs, cutscenes | Done | A-01 (one story, the host's), A-03, A-21 (friendship the household's), A-11, A-09 (story cutscenes watched together) |
| F-36 | Villagers, background villagers and animals run by the host | Done | A-02, A-14 |
| F-37 | Only the host saves the world | Done | G-20 |
| F-38 | Cooking and shared meals together | Done | A-06, A-08. A player joining during a meal does not see it |
| F-39 | Giving items to another player | Partial | Backpack items (G-16) and items in letters (A-19). No coins, no two-sided trade |
| F-45 | Saves stay compatible with the mod on, off or removed | Done | 4.11, 4.12, BUG-45 |
| F-60 | A home for each player in one world | Done | Chosen at the letterbox's People tab, made new or brought from a save, decided by the first player showing it, its owner choosing who may change it (A-18b to A-18f) |
| F-61 | Letters between players | Done | A-19 |
| F-62 | Inviting players to a shared meal | Done | A-20 |
| F-63 | Things picked up from the ground shared | Open | A pick-up's item may still show for others (the README's known problems) |

## Tooling

| ID | Feature | Status | Notes |
|---|---|---|---|
| F-90 | In-process test bots | Done | Photon and Direct, not Steam (one Steam identity per process) |
| F-91 | Network metre | Done | Off, On or Full (5.10) |
| F-92 | Save and load tracing | Done | `Debug` / `Trace Logging` |
| F-93 | Build, deploy and package | Done | A full build deploys and zips the release package (6.3) |
| F-94 | A debug menu in the game | Open | Its jobs (bots, a forced resync, the services' state) are control tools (F-98) |
| F-95 | Offline test harness on `MockRealtimeService` | Open | |
| F-96 | Unit tests for sequencing and serialisation | Open | |
| F-97 | Packet log with sizes and rates | Done | `multiplayer_perf`'s traffic per packet code (`TrafficCounter`) |
| F-98 | Control tools for AI agents | Done | About 70 tools for TOTS_Control (`systems/13-control-tools.md`) |
| F-99 | Two or three copies of the game on one machine | Done | `TESTING.md`; the TOTS_MCP bridge launches them (H-01) |
| F-64 | A headless server | Partial | Investigated with a spike (6.7, `systems/21-headless-server.md`); the real thing is 6.9, the user to decide |
