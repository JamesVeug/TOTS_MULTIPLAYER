# Simulated players (bots)

**Status:** opt-in debugging aid (`Debug` / `Spawn Test Bot`, off by default, or the `multiplayer_bot_spawn` / `multiplayer_bot_remove` control tools). Bots connect and join; they share the process, the game's singletons and a second Photon connection with the real client. **Photon transport only.** Seen working in game (`TEST-RUNS.md`): spawn on world load, connect, join, sync (2026-11-15); spawn and removal through the control tools (2026-11-19).

## Key files

- `TOTS_Multiplayer/Bot/LocalSimulatedPlayerManager.cs` — factory.
- `TOTS_Multiplayer/Bot/SimulatedPlayer.cs` and the `Simulated*` subclasses (namespace `Multiplayer`).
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
 ├ HostPacketService, SimulatedMessagingPacketService, SyncPacketService, SimulatedSaveGameManagerService
 └ PhotonService child: ConnectionHandler, PhotonService, PhotonPingServer
```

The object is activated only after every component is attached, which sidesteps the `Awake` ordering problem.

Because `NetworkEvents<T>` is a process-wide static bus, the `Simulated*` subclasses override the `Broadcast…` hooks to call back into `SimulatedPlayer` (or do nothing) instead of raising global events, and they do not subscribe to that bus. There is no `RealtimeManager` in a bot's stack, so the components wire themselves to the bot's own layer in `Awake`: `SimulatedPlayerManager` as player listener, `SimulatedRealtimeConnectionController` as connection and room listener, `SimulatedRoomManager` as room listener.

`SimulatedPlayer`:

- names itself `Bot_N`, connects with the user ID `<Player Id>-botN` (its own, since Photon lets one actor per user ID into a room, and the same in every session), and joins a named room, the previous room, or a random one;
- answers chat messages that `@mention` it and end in `?`;
- greets players who join and says goodbye to players who leave, as chat messages.

`SimulatedSaveGameManagerService.SnapshotWorld` reads the newest save file from disk instead of running a save operation (used if a bot is host). Its `SyncUsingPacketDataFromHost` discards the world the host sends: a bot shares the host's process and `SaveGameManager`, so it must never load anything. It is always ready to take a world and loads none, so a bot's join handshake finishes as soon as every service has its snapshot.

A bot always uses its own `PhotonService`, so it can only join a Photon room. On the Steam transport `Plugin.OnWorldLoaded` logs a warning and spawns nothing: a process has one Steam identity, and a Steam room needs one per player. To test with a bot, set `Multiplayer` / `Transport` to `Photon` and restart the game.

With `Debug` / `Spawn Test Bot` on and the Photon transport active, `Plugin.OnWorldLoaded` creates one bot the first time a world finishes loading while the client is in a room, and has it join that room. It is not moved if the client later hosts a different room. `NetworkMetre` lists bots and their state.

The control tools (`13-control-tools.md`) spawn a bot into the current room at any time (`SimulatedPlayer.JoinRoomAsync`, which returns whether it joined) and remove one or all: the bot is taken out of `SimulatedPlayers`, leaves its room, disconnects (a manual disconnect is not recovered from) and its object is destroyed. The host's remote hobbit for it goes when it leaves.

## Known issues

- A bot counts as a concurrent user against the Photon app's CCU allowance.
- BUG-49 — if a bot were ever the host, `SimulatedSaveGameManagerService.SnapshotWorld` would send the save file from disk including its file header, which a client's `SyncFile` does not skip. Bots only join rooms today, so this path is not reached.

## Suggested direction

The control tools now spawn and remove bots at any time; a debug hotkey or menu would do the same for a human tester, and moving bots is still missing (F-94). For logic tests that do not need Photon, `MockRealtimeService` + `MockRelayServer` already exist. See `ALTERNATIVES.md` §9.
