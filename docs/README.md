# TOTS Multiplayer — documentation

Written from a read-through of the source. Nothing here was verified in the running game unless a page says so. Claims about game behaviour marked "verified against game code" were checked against the decompiled game source in `Decompiled/Assembly-CSharp/` (see `CLAUDE.md`).

## Systems

| # | System | State |
|---|---|---|
| 01 | [Build and deploy](systems/01-build-and-deploy.md) | Working |
| 02 | [Transport layer](systems/02-transport-layer.md) | Wired; untested in game since the fixes |
| 03 | [Connection and rooms](systems/03-connection-and-rooms.md) | Wired; reconnect policy undecided |
| 04 | [Network players](systems/04-players.md) | Works for the main client |
| 05 | [Packet and event pipeline](systems/05-packet-pipeline.md) | Wired; untested in game |
| 06 | [Network services](systems/06-network-services.md) | Chat and sync wired; sequencing half-built |
| 07 | [Network objects](systems/07-network-objects.md) | Dormant |
| 08 | [Session flow and game hooks](systems/08-session-flow.md) | Wired; no error handling or UI |
| 09 | [World sync and save data](systems/09-world-sync-and-save-data.md) | Transfer written, untested; save data unreliable |
| 10 | [Remote players](systems/10-remote-players.md) | Static hobbit per player in the room; untested |
| 11 | [Simulated players (bots)](systems/11-bots.md) | Opt-in debugging aid; untested since the fixes |
| 12 | [Configuration and diagnostics](systems/12-config-and-diagnostics.md) | Works |

## Reference

- [reference/GAME-CODE-MAP.md](reference/GAME-CODE-MAP.md) — guided tour of the game's own code: boot and states, events, the 33 save systems, the player, Steam.
- [reference/MODDINGTOOLS.md](reference/MODDINGTOOLS.md) — the ModdingTools APIs this plugin uses and their side effects.
- [reference/DECOMPILED.md](reference/DECOMPILED.md) — what is in `Decompiled/`, what was left out, how to regenerate it.

## Planning

- [BUGS.md](BUGS.md) — 5 defects found by code reading, with locations and suggested fixes.
- [BACKLOG.md](BACKLOG.md) — work ordered into milestones M0–M6, each with an exit test.
- [FEATURES.md](FEATURES.md) — what exists and how complete it is; proposed features.
- [ALTERNATIVES.md](ALTERNATIVES.md) — ten design decisions with options and a recommendation each.

## Conventions

- `BUG-nn` IDs are defined in `BUGS.md`; `F-nn` IDs in `FEATURES.md`.
- Paths are relative to the repo root; `Example/…` is short for `TOTS_Multiplayer/Example/…`.
- When a bug is fixed, delete it from `BUGS.md` and update the status line of the affected system page.
