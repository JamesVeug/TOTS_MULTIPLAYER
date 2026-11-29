# TOTS Multiplayer — documentation

Written from a read-through of the source. Nothing here was verified in the running game unless a page says so; what has been seen working in the game is listed in [TEST-RUNS.md](TEST-RUNS.md) (first run 2026-11-15: host and one bot on Photon; first real client, a second game instance, 2026-11-19). In particular, the 41 bugs of the first review were fixed without running the game: where a page says something works and `TEST-RUNS.md` does not list it, read "is written and compiles". Claims about game behaviour marked "verified against game code" were checked against the decompiled game source in `Decompiled/Assembly-CSharp/` (see `CLAUDE.md`).

## Systems

| # | System | State |
|---|---|---|
| 01 | [Build and deploy](systems/01-build-and-deploy.md) | Working; deploy seen working |
| 02 | [Transport layer](systems/02-transport-layer.md) | Photon seen working for host and bot, unreliable packets included (G-05); Steam written, never run |
| 03 | [Connection and rooms](systems/03-connection-and-rooms.md) | Wired; reconnect policy undecided |
| 04 | [Network players](systems/04-players.md) | Wired; user IDs stable across connections and sessions (seen 2026-11-19) |
| 05 | [Packet and event pipeline](systems/05-packet-pipeline.md) | Wired; sync packets, chat and hobbit movement (10 a second, unreliable) seen going both ways |
| 06 | [Network services](systems/06-network-services.md) | Chat, the join handshake (nothing lost across a join), hobbit movement, looks, item ID slots, the shared clock, area claims and state, and world actions (picks) seen working; kick wired; no missing-packet recovery |
| 07 | [Network objects](systems/07-network-objects.md) | Dormant |
| 08 | [Session flow and game hooks](systems/08-session-flow.md) | Hosting on load, leaving on quit, and a client joining (second game instance) seen working; the Multiplayer button itself untested; errors go to the log only, no UI |
| 09 | [World sync and save data](systems/09-world-sync-and-save-data.md) | Seen working both ways: the host sends its world compressed and in pieces, a client loads it; each player makes item IDs in a range of their own (G-09); after the join, areas' state moves as players load them (G-12) and picks travel as world actions (G-13, page 16); each player's backpack, wardrobe, gardening, seed bag and coins are their own, mirrored on the host (G-14); the household's inventories are the host's, a client's moves to and from them decided by the host (G-15, page 16); only the host writes saves, after collecting every client's inventory and owned areas (G-20); a player who leaves keeps their record, place included, in the host's world and its saves, and joins again as they were (G-21); each player's mail is their own, a client's kept in its record on the host (A-05) |
| 10 | [Remote players](systems/10-remote-players.md) | A hobbit per player in the room, in its owner's look with their name over it (G-08), moving with its owner (0.375 s behind over Photon, warps at once; G-05); spawn (for bots and a real client, on both sides), movement, and removal when a bot leaves or we leave, seen working; animation and the tool in hand (G-07), and what the prefab must not do on a remote hobbit (the audit) |
| 11 | [Simulated players (bots)](systems/11-bots.md) | Opt-in debugging aid (config, or the control tools); spawn, removal and walking a path (seen moving on the host, H-02) seen working; Photon only |
| 12 | [Configuration and diagnostics](systems/12-config-and-diagnostics.md) | Settings (with the transport dropdown) and overlay seen in game |
| 13 | [Control tools (for AI agents)](systems/13-control-tools.md) | Seventeen tools registered with TOTS_Control when it is installed; all seen working, a successful join included |
| 14 | [Authority and areas](systems/14-authority-and-areas.md) | The host decides, areas (streamed scenes) the host has not loaded are decided by the first player there; implemented: the join rule (G-02), players owning their hobbit (G-05), the host loading the areas around every player's hobbit, decided and measured in G-06, item IDs per player (G-09), the host's clock for everyone (G-10), area claims: who decides each area, owners and replicas (G-11), and area state transfer: a player loads an area from the host's latest copy, owners snapshot to the host (G-12); world actions (G-13, page 16); the household's inventories decided by the host (G-15) |
| 15 | [Clock, calendar and weather](systems/15-clock-and-weather.md) | One clock, the host's (G-10): clients follow its time, speed, weather and season within half a game minute, their own changes are refused; it runs while any player is roaming; in a room no pause menu pauses the game. Seen working; the night is G-19 and G-23 (the host's bed ends the day for everyone, all pass out together at midnight); festivals are the host's for everyone (A-10) |
| 16 | [World actions](systems/16-world-actions.md) | The request, apply and broadcast round every world task uses (G-13): the area's authority acts, others ask it, the first request wins, every game with the area applies the result; an owner freezes an area the host takes over. Picking forageables seen working with two instances; global actions the host decides, the first being moves to and from the household's inventories (storage, pantry: G-15), seen the same way; gifts, gardening, decorating and forage spawners' refreshes since (G-16 to G-19), and the shops (A-04: purchases the host decides, the host's restock) and the home's styling (A-12: changes the host orders) and cooking (A-06: one cook per kitchen, the pantry's half of a meal) and fishing (A-07: the fish shadows run by the area's authority, a shadow claimed by the first fisher) and a reward's items for a household inventory (A-05), all seen; who talks to a villager (A-02, page 17); shared meals (A-08: the household's one meal and who runs it, the runner's table shown on the other games), seen; pick-ups are not actions yet |
| 17 | [Villagers (NPCs)](systems/17-npcs.md) | The host runs every named villager, clients show the host's (0.3 s behind, interpolated; A-02); the talking player's game drives the villager it talks to, one talker per villager (the host decides); a shared meal's runner drives its guests (A-08); no player's dialogue or menu freezes the villagers; the host animates villagers near remote hobbits. Seen working, through a night and a rejoin; the background villagers and animals are the host's too, placed around every player (A-14) |
| 18 | [Cutscenes](systems/18-cutscenes.md) | Each player watches their own game's cutscenes, the others carry on (A-09); no cutscene suppresses the villagers or sets the shared clock for the others; a cutscene manager scene hides the villagers and the other hobbits on the watcher's game only; the watcher's name tag says so on the others. Seen working with replays (the test aid); which story cutscenes everyone watches together is A-01's |
| 19 | [Quests and the story](systems/19-quests.md) | One story for the household, run by the host (A-01, first slice): a client's player moves it on through the host (a dialogue's end, a quest behaviour's step, a script), every game takes the host's changes and fingerprints keep them equal; what a quest does "to the player" (forced dialogues, story rewards, teleports, cutscenes, letters) happens on the game of the player who did the step. the story's quest cutscenes are watched together (every game at once, the story going on when everyone has watched). Seen working with dialogues and cutscenes both ways and a rejoin; quest behaviour steps by a client not seen, the cookbook's counts not done |
| 20 | [Chat](systems/20-chat.md) | Typed messages (5.4): the chat key opens a field (the game takes no input meanwhile), a log in the bottom-left corner under the senders' hobbit names, and a bubble like a villager's bark over a sender's hobbit within bark range. Seen working with two instances |
| 21 | [A headless server](systems/21-headless-server.md) | An investigation (6.7, 2026-11-26): a copy with no window and no GPU device hosted, a client joined and it saved, with a test aid (`--multiplayer-host`, batch mode's frame cap and skips); what a real server would need, and a recommendation |
| 22 | [A home for each player](systems/22-homes.md) | A-18's investigation (2026-11-27) and its work, complete 2026-11-29: each player's tools and recipes their own; homes kept in their owners' records, every game showing its player's choice; a new home or one brought from a save; editing in any home through its decider; who may change a home; beds, kitchens, shared meals and eggs per home |

## Reference

- [reference/GAME-CODE-MAP.md](reference/GAME-CODE-MAP.md) — guided tour of the game's own code: boot and states, events, the 33 save systems, the player, Steam.
- [reference/MODDINGTOOLS.md](reference/MODDINGTOOLS.md) — the ModdingTools APIs this plugin uses and their side effects.
- [reference/PHOTON-LICENCE.md](reference/PHOTON-LICENCE.md) — what Photon's licence terms say about shipping its SDK in this mod (backlog 6.4; a decision for the user).
- [reference/DECOMPILED.md](reference/DECOMPILED.md) — what is in `Decompiled/`, what was left out, how to regenerate it.

## Planning

- [TEST-RUNS.md](TEST-RUNS.md) — what has been seen working in the running game, and what each run did not cover.
- [BUGS.md](BUGS.md) — the open defects (two, both low), with locations and suggested fixes, and what each fixed one was. The 41 from the first review are fixed (mostly unverified in game).
- [BACKLOG.md](BACKLOG.md) — the ordered tasks toward the goal (two players playing a day together), one session each, with what to check in the game; then what comes after the goal, and the later milestones.
- [CHECKINS.md](CHECKINS.md) — the log of the 12-hourly scheduled check-ins and the sessions they start.
- [TESTING.md](TESTING.md) — how to run two copies of the game on one machine as host and client (seen working 2026-11-19), and the other test options.
- [FEATURES.md](FEATURES.md) — what exists and how complete it is; proposed features.
- [ALTERNATIVES.md](ALTERNATIVES.md) — ten design decisions with options and a recommendation each.

## Conventions

- `BUG-nn` IDs are defined in `BUGS.md`; `F-nn` IDs in `FEATURES.md`.
- Paths are relative to the repo root; `Example/…` is short for `TOTS_Multiplayer/Example/…`.
- When a bug is fixed, delete it from `BUGS.md` and update the status line of the affected system page.
