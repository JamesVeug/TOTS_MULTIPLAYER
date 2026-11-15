# Simulated players (bots)

**Status:** bots connect and join; they interfere with the real client in several ways and are spawned unconditionally.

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

Because `NetworkEvents<T>` is a process-wide static bus, the `Simulated*` subclasses override the `Broadcast…` hooks to call back into `SimulatedPlayer` instead of raising global events.

`SimulatedPlayer`:

- names itself `Bot_N`, connects, and joins a named room, the previous room, or a random one;
- answers chat messages that `@mention` it and end in `?`;
- has greeting/goodbye handlers for player status changes.

`SimulatedSaveGameManagerService.GetBytes` reads the newest save file from disk instead of running a save operation (used if a bot is host). Its `SyncUsingPacketDataFromHost` discards the world the host sends: a bot shares the host's process and `SaveGameManager`, so it must never load anything.

`Plugin.OnWorldLoaded` creates one bot per world load and has it join the current room. `NetworkMetre` lists bots and their state.

## Known issues

- BUG-11 — bots are created unconditionally in the shipping code path and never destroyed.
- BUG-26 — `SimulatedPlayerManager` is never registered as a player listener on the bot's own layer, so greetings never fire; some base-class paths still raise events on the global bus.
- A bot counts as a concurrent user against the Photon app's CCU allowance.
- If a bot were ever the host, `SimulatedSaveGameManagerService.GetBytes` would send the save file from disk including its file header, which a client's `SyncFile` does not skip. Bots only join rooms today, so this path is not reached.

## Suggested direction

Gate bots behind a config flag or debug hotkey. For logic tests that do not need Photon, `MockRealtimeService` + `MockRelayServer` already exist. See `ALTERNATIVES.md` §9.
