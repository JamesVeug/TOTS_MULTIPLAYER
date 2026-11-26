# Simulated players (bots)

**Status:** opt-in debugging aid (`Debug` / `Spawn Test Bot`, off by default, or the `multiplayer_bot_spawn` / `multiplayer_bot_move` / `multiplayer_bot_remove` control tools). Bots connect and join; they share the process, the game's singletons and a second connection (Photon, or Direct's to the room's address) with the real client. A bot can walk a hobbit of its own: it sends the movement packets a player's game sends, so the host shows it moving. **Photon transport only.** Seen working in game (`TEST-RUNS.md`): spawn on world load, connect, join, sync (2026-11-15); spawn and removal through the control tools (2026-11-19); walking a circle, points, a far point, warps and stopping, seen moving on the host (2026-11-19, H-02); two bots claiming one area at once, the first claim to reach the host granted (2026-11-19, G-11).

## Key files

- `TOTS_Multiplayer/Bot/LocalSimulatedPlayerManager.cs` — factory.
- `TOTS_Multiplayer/Bot/SimulatedPlayer.cs` and the `Simulated*` subclasses (namespace `Multiplayer`).
- `TOTS_Multiplayer/Bot/SimulatedHobbitMovementService.cs` — the bot's movement: receives, and walks its own hobbit along a path (namespace `RealtimeService`).
- `TOTS_Multiplayer/Bot/SimulatedPlayerLookService.cs` — the bot's look service: takes the snapshot part, sends no look and dresses no hobbit (G-08).
- `TOTS_Multiplayer/Bot/SimulatedAreaClaimService.cs` — the bot's area service: takes the area table, claims nothing by itself (it shares the host's scenes); `multiplayer_test_area_race` makes it claim (G-11).
- `TOTS_Multiplayer/Bot/SimulatedAreaStateService.cs` — the bot's area state service (G-12): loads and writes no area; asked for a snapshot of an area it was granted, it answers that it has none.
- `TOTS_Multiplayer/Example/Bot/SimulatedNetworkEventDispatcher.cs` — the only class used from `Example/Bot/`.
- `TOTS_Multiplayer/Example/Bot/*` — the original sample's versions (namespace `RealtimeService`); compiled but unused.

## Purpose

A bot is a second Photon client running inside the same game process, so two-player behaviour can be exercised on one machine.

## How it works

`LocalSimulatedPlayerManager.Create()` builds a second, smaller copy of the networking stack:

```
SimulatedPlayer (inactive while being built)
 ├ SimulatedPlayer, SimulatedNetworkEventDispatcher
 ├ SimulatedRealtimeConnectionController, SimulatedRoomManager, SimulatedPlayerManager
 ├ HostPacketService, SimulatedMessagingPacketService, SyncPacketService, SimulatedSaveGameManagerService,
 │ SimulatedHobbitMovementService, SimulatedPlayerLookService, SimulatedItemIdService, SimulatedClockService,
 │ SimulatedAreaClaimService, SimulatedAreaStateService
 └ PhotonService child: ConnectionHandler, PhotonService, PhotonPingServer
```

The object is activated only after every component is attached, which sidesteps the `Awake` ordering problem.

Because `NetworkEvents<T>` is a process-wide static bus, the `Simulated*` subclasses override the `Broadcast…` hooks to call back into `SimulatedPlayer` (or do nothing) instead of raising global events, and they do not subscribe to that bus. There is no `RealtimeManager` in a bot's stack, so the components wire themselves to the bot's own layer in `Awake`: `SimulatedPlayerManager` as player listener, `SimulatedRealtimeConnectionController` as connection and room listener, `SimulatedRoomManager` as room listener.

`SimulatedPlayer`:

- names itself `Bot_N`, connects with the user ID `<Player Id>-botN` (its own, since Photon lets one actor per user ID into a room, and the same in every session), and joins a named room, the previous room, or a random one;
- answers chat messages that `@mention` it and end in `?`;
- greets players who join and says goodbye to players who leave, as chat messages.

`SimulatedSaveGameManagerService.SnapshotWorld` sends an empty world, which the joiner refuses (a bot never hosts: it only joins its own game's room and leaves when the host does; BUG-49: it used to send the newest save file from disk, header and all, which `SyncFile` cannot read). Its `SyncUsingPacketDataFromHost` discards the world the host sends: a bot shares the host's process and `SaveGameManager`, so it must never load anything. It is always ready to take a world and loads none, so a bot's join handshake finishes as soon as every service has its snapshot.

A bot has a transport of its own, of the game's kind (`LocalSimulatedPlayerManager.Create`): a `PhotonService` on Photon, a `DirectService` on Direct (6.5), which connects to the room's address like any joiner (seen 2026-11-26: Bot_1 joined a Direct room, the host made its hobbit, and its 126 movement packets arrived, none late). On the Steam transport `Plugin.OnWorldLoaded` logs a warning and spawns nothing (`Plugin.TestBotPossible`): a process has one Steam identity, and a Steam room needs one per player. To test with a bot, set `Multiplayer` / `Transport` to `Direct` or `Photon` and restart the game.

With `Debug` / `Spawn Test Bot` on and the Photon or Direct transport active, `Plugin.OnWorldLoaded` creates one bot the first time a world finishes loading while the client is in a room, and has it join that room. It is not moved if the client later hosts a different room. `NetworkMetre` lists bots and their state.

## Walking (H-02)

A bot has no hobbit in its game (it runs in the host's game, whose hobbit is the host's), but the other games make one for it like for any player. `SimulatedHobbitMovementService` walks that hobbit by sending what a player's game would: it keeps a position of its own, moves it along a path every frame by its speed (real time, so it walks on while the game is paused), and hands it to `HobbitMovementService.SendIfDue`, the same send logic a player's game runs (10 a second while anything changed in the last 0.5 s, once a second standing, at once after a warp, a warp count, its own clock), to the room's host through the bot's own `PhotonService`. The host applies it to the bot's hobbit and relays it to the other players. Nothing is moved directly: the hobbit on screen moves only through the packets, as a real player's would.

- **Until it is first told to move** it sends nothing, and its hobbit stays where it was made. The first path starts where the bot's hobbit is shown in this game (else this game's hobbit).
- **Paths:** points walked in order (`loop` goes round again), a circle walked from its nearest point (`laps`, or until stopped; the angle runs from +z towards +x, so `clockwise` is seen from above), a warp (the next packet carries a new warp count, so every game puts the hobbit there without sliding), and standing (`stop`; a path's end also stands). Facing follows the direction walked.
- **Height:** the bot walks straight, through walls and over drops, and only its height follows the ground: a ray straight down from 1.5 m above its last height to 3 m below it, onto the highest collider that is not a hobbit (so it climbs onto what it crosses, and does not drop into a cellar under the square); without one, the navigation mesh beside the path, no steeper from the last ground than 1.5 m up per metre across; without either, it keeps its last height; where nothing is loaded at all, the path's own height. `ground: false` keeps the path's height.
- A new room (joined or left) forgets the path and the position.

`multiplayer_bot_move` (`13-control-tools.md`) drives it, and `multiplayer_status` shows each bot's `movement`. For G-06 and later checks with one instance: `multiplayer_bot_spawn`, then `multiplayer_bot_move {circle: {radius: 10}}` round this game's hobbit, or `{points: [{x: -141.75, y: 10.4, z: 35.6}], speed: 40}` to Day Dreamer's Orchard, `{warp: {...}}`, `{stop: true}`.

## Control tools

The control tools (`13-control-tools.md`) spawn a bot into the current room at any time (`SimulatedPlayer.JoinRoomAsync`, which returns whether it joined), walk it (above), and remove one or all: the bot is taken out of `SimulatedPlayers`, leaves its room, disconnects (a manual disconnect is not recovered from) and its object is destroyed. The host's remote hobbit for it goes when it leaves, and the areas it claimed are released (handed on if it owned them).

`multiplayer_test_area_race {scene}` (G-11) has two or more bots claim one area in the same frame, through their own connections, to check that the host grants it to the first claim to arrive. Which bot's claim arrives first is up to Photon: each connection sends at its own next service tick, so it is not always the first sent.

## Known issues

- A bot counts as a concurrent user against the Photon app's CCU allowance.

## Suggested direction

The control tools now spawn, move and remove bots at any time; a debug hotkey or menu would do the same for a human tester (F-94). A bot's hobbit has no animation and sends no look: it keeps the prefab's default look on the host, and a joiner dresses it from the host's record of it. It has a name tag like any remote hobbit (G-08). For logic tests that do not need Photon, `MockRealtimeService` + `MockRelayServer` already exist. See `ALTERNATIVES.md` §9.
