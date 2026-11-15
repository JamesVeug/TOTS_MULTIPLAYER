# Features

Status reflects the code as read, not behaviour observed in the game.

- **Built** — code path is complete.
- **Partial** — written, but blocked by a listed bug or missing a piece.
- **Stub** — types or hooks exist; no behaviour.
- **Missing** — nothing in the repo.

## Current

### Networking core

| ID | Feature | Status | Notes |
|---|---|---|---|
| F-01 | Connect to Photon in a configurable region | Built | untested in game |
| F-02 | Create a room when a save is loaded | Built | loads offline if no room within 10 s; untested in game |
| F-03 | Join a named room from the main menu | Built | name comes from the config (`Room Name`); untested in game |
| F-04 | Leave room on quit | Built | fire-and-forget |
| F-05 | Auto reconnect / rejoin | Partial | no resync; recreates the room if it has gone |
| F-06 | Player list, host flag, player properties (name, colour, ping) | Built | main client only |
| F-07 | Room properties (max players, visibility, open) | Built | no UI |
| F-08 | Typed packets with authority and sequencing rules | Partial | sequencing recovery unfinished (`06-network-services.md`) |
| F-09 | Late-join sync handshake per service | Built | fixed 5 s / 1 s delays; untested in game |
| F-10 | Ping measurement | Built | transport round-trip time; untested in game |
| F-11 | Transport abstraction (`IRealtimeLayer`) with Photon and mock implementations | Built | mock not wired in |

### Game integration

| ID | Feature | Status | Notes |
|---|---|---|---|
| F-12 | Transfer the host's world to a joining client | Partial | untested in game; single packet |
| F-13 | Multi-player save data (per-player inventories and hobbit data; household inventories stay with the game) | Partial | no stable player identity; untested in game |
| F-14 | Spawn a hobbit for a remote player | Partial | follows the room; static, default look; untested in game |
| F-15 | "Multiplayer" main-menu button | Built | no feedback while joining |
| F-16 | Text chat transport and history sync | Partial | no UI |
| F-17 | `!name` chat command | Built | untested in game |
| F-18 | Kick player | Partial | routable; nothing triggers it yet; untested in game |
| F-19 | Replicated network objects | Stub | dormant, see `07-network-objects.md` |

### Tooling

| ID | Feature | Status | Notes |
|---|---|---|---|
| F-90 | In-process simulated players | Built | opt-in via config; untested in game |
| F-91 | On-screen network overlay | Built | always on |
| F-92 | Save/load tracing patches | Built | off unless `Debug` / `Trace Logging` is on |
| F-93 | Build-and-deploy to the game folder, Nexus package folder | Built | deploys on every full build |

## Proposed

Grouped to match `BACKLOG.md` milestones.

### Seeing each other (M2)

| ID | Feature |
|---|---|
| F-20 | Position and rotation sync with interpolation |
| F-21 | Animation sync (locomotion, tools, sitting, eating) |
| F-22 | Appearance and clothing sync |
| F-23 | Name tags; optional player colour |
| F-24 | Map markers for other players |

### Shared world (M3)

| ID | Feature |
|---|---|
| F-30 | Shared clock, calendar and weather; rule for sleeping/ending the day |
| F-31 | Shared storage and pantry; per-player backpack |
| F-32 | Shared garden, foraging and fishing state |
| F-33 | Shared home decoration and placeables |
| F-34 | Shops, currency and mail (shared or per player, to decide) |
| F-35 | Quests, relationships, clubs and shared meals (shared or per player, to decide) |
| F-36 | NPC movement and schedules driven by the host |
| F-37 | Host-owned world save; clients keep only their own character slice |
| F-38 | Co-op cooking and shared meals with several hobbits |
| F-39 | Trading / giving items between players |

### Robustness (M4)

| ID | Feature |
|---|---|
| F-40 | Host migration, or a clean "host left" ending |
| F-41 | Rejoin after a drop without losing progress |
| F-42 | Version handshake: mod version, game version, and content-mod list |
| F-43 | Packet rate limiting and size guards |
| F-44 | Host-side validation of client actions |

### Session UX (M5)

| ID | Feature |
|---|---|
| F-50 | Room code: host sees it, joiner types it (today the room name lives in the config / Mods tab) |
| F-51 | Private / password rooms |
| F-52 | Lobby and player list UI |
| F-53 | Chat window |
| F-54 | Kick / ban from the UI |
| F-55 | Connection status and error dialogs |
| F-56 | Settings in the ModdingTools "Mods" tab — ModdingTools already builds this from every plugin's BepInEx config entries, so it may only need confirming in game and tidying of labels |
| F-57 | Steam friend invites and "Join game" (depends on `ALTERNATIVES.md` §1) |
| F-58 | Emotes or quick-chat |

### Tooling

| ID | Feature |
|---|---|
| F-94 | Debug menu: spawn/remove bot, force resync, dump service state |
| F-95 | Offline test harness on `MockRealtimeService` |
| F-96 | Unit tests for sequencing and serialization (logic that needs no game) |
| F-97 | Packet log with sizes and rates |
