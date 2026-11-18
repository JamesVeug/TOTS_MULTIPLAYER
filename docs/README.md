# TOTS Multiplayer — documentation

Written from a read-through of the source. Nothing here was verified in the running game unless a page says so; what has been seen working in the game is listed in [TEST-RUNS.md](TEST-RUNS.md) (first run 2026-11-15: host and one bot on Photon; first real client, a second game instance, 2026-11-19). In particular, the 41 bugs of the first review were fixed without running the game: where a page says something works and `TEST-RUNS.md` does not list it, read "is written and compiles". Claims about game behaviour marked "verified against game code" were checked against the decompiled game source in `Decompiled/Assembly-CSharp/` (see `CLAUDE.md`).

## Systems

| # | System | State |
|---|---|---|
| 01 | [Build and deploy](systems/01-build-and-deploy.md) | Working; deploy seen working |
| 02 | [Transport layer](systems/02-transport-layer.md) | Photon seen working for host and bot; Steam written, never run |
| 03 | [Connection and rooms](systems/03-connection-and-rooms.md) | Wired; reconnect policy undecided |
| 04 | [Network players](systems/04-players.md) | Wired; user IDs stable across connections and sessions (seen 2026-11-19) |
| 05 | [Packet and event pipeline](systems/05-packet-pipeline.md) | Wired; sync packets and chat seen going both ways |
| 06 | [Network services](systems/06-network-services.md) | Chat and the join handshake seen working (nothing lost across a join); kick wired; no missing-packet recovery |
| 07 | [Network objects](systems/07-network-objects.md) | Dormant |
| 08 | [Session flow and game hooks](systems/08-session-flow.md) | Hosting on load, leaving on quit, and a client joining (second game instance) seen working; the Multiplayer button itself untested; errors go to the log only, no UI |
| 09 | [World sync and save data](systems/09-world-sync-and-save-data.md) | Seen working both ways: the host sends one 485 KB packet, a client loads it; nothing is replicated after the join |
| 10 | [Remote players](systems/10-remote-players.md) | Static, default-look hobbit per player in the room; spawn (for bots and a real client, on both sides), and removal when a bot leaves or we leave, seen working |
| 11 | [Simulated players (bots)](systems/11-bots.md) | Opt-in debugging aid (config, or the control tools); spawn and removal seen working; Photon only |
| 12 | [Configuration and diagnostics](systems/12-config-and-diagnostics.md) | Settings (with the transport dropdown) and overlay seen in game |
| 13 | [Control tools (for AI agents)](systems/13-control-tools.md) | Seven tools registered with TOTS_Control when it is installed; all seen working, a successful join included |
| 14 | [Authority and areas](systems/14-authority-and-areas.md) | Decision only: the host decides, areas (streamed scenes) the host has not loaded are decided by the first player there; nothing implemented |

## Reference

- [reference/GAME-CODE-MAP.md](reference/GAME-CODE-MAP.md) — guided tour of the game's own code: boot and states, events, the 33 save systems, the player, Steam.
- [reference/MODDINGTOOLS.md](reference/MODDINGTOOLS.md) — the ModdingTools APIs this plugin uses and their side effects.
- [reference/DECOMPILED.md](reference/DECOMPILED.md) — what is in `Decompiled/`, what was left out, how to regenerate it.

## Planning

- [TEST-RUNS.md](TEST-RUNS.md) — what has been seen working in the running game, and what each run did not cover.
- [BUGS.md](BUGS.md) — 11 open defects, with locations and suggested fixes, and one unexplained error seen in game (BUG-50). The 41 from the first review are fixed (mostly unverified in game).
- [BACKLOG.md](BACKLOG.md) — the ordered tasks toward the goal (two players playing a day together), one session each, with what to check in the game; then what comes after the goal, and the later milestones.
- [TESTING.md](TESTING.md) — how to run two copies of the game on one machine as host and client (seen working 2026-11-19), and the other test options.
- [FEATURES.md](FEATURES.md) — what exists and how complete it is; proposed features.
- [ALTERNATIVES.md](ALTERNATIVES.md) — ten design decisions with options and a recommendation each.

## Conventions

- `BUG-nn` IDs are defined in `BUGS.md`; `F-nn` IDs in `FEATURES.md`.
- Paths are relative to the repo root; `Example/…` is short for `TOTS_Multiplayer/Example/…`.
- When a bug is fixed, delete it from `BUGS.md` and update the status line of the affected system page.
