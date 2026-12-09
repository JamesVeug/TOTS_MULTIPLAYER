# Tales of the Shire Multiplayer

An unofficial BepInEx 5 mod (`Multiplayer.dll`) that adds online multiplayer to *Tales of the Shire*: one player's game hosts the world and the others join it, over Steam (the default), a direct connection to the host's address, or Photon (for testing).

**Status: prototype, not released.** Two players can play the whole game together, seen in the running game with two copies on one machine (`docs/TEST-RUNS.md`): joining and leaving, seeing each other, the clock and the night, foraging, the household's stores, gifts, gardening, decorating and styling, shops, cooking, fishing, mail and letters to each other, the villagers, the story, festivals, shared meals, and a home of their own for each player in one world, with only the host saving. Known gaps: a Steam client has never run (it needs two Steam accounts on two machines), nor has the mod on a Steam Deck; more than two players are barely tried; there is no new host when the host leaves; and Photon's licence does not clearly allow shipping its DLLs (`docs/reference/PHOTON-LICENCE.md`). What is left: `docs/BACKLOG.md` and `docs/BUGS.md`. Back up your saves before running it.

For players: [`TOTS_Multiplayer/README.md`](TOTS_Multiplayer/README.md) is the guide that ships with the mod (setup, playing together, known problems), written for people who have never installed a mod.

## Layout

| Folder | Contents |
|---|---|
| `TOTS_Multiplayer/` | The plugin: game integration, Harmony patches, and this mod's network services and events (under `Example/`) on the shared framework |
| `SteamServiceLayer/` | Steam implementation of the transport interface (lobbies and Steam's relay network), the default |
| `UnityRealtimeNetworkService/` | **A git submodule** (`git submodule update --init`): the network code, in its own repository. The five projects below and `Framework/`, the framework for rooms, players and packets, compiled into the plugin |
| `UnityRealtimeNetworkService/DirectServiceLayer/` | Direct implementation: the players' games connect to the host's address over UDP (LiteNetLib), no service |
| `UnityRealtimeNetworkService/HostRelayLayer/` | The host-relay protocol Steam and Direct share: the host keeps the room and forwards packets |
| `UnityRealtimeNetworkService/RealtimeService/` | Transport-agnostic contracts (`IRealtimeLayer`, packets, players, rooms) and a mock |
| `UnityRealtimeNetworkService/PhotonServiceLayer/` | Photon implementation of the transport interface (for testing) |
| `UnityRealtimeNetworkService/Photon/` | Photon Realtime SDK (the parts a plugin needs) |
| `docs/` | Documentation: one page per system, known bugs, backlog, design alternatives |

Fixes for the game's own bugs are not here: they are in a separate mod, [Unofficial Patch](https://github.com/JamesVeug/TOTS_UNOFFICIALPATCH), which this mod does not need.

## Requirements

- *Tales of the Shire* (Steam) with the [BepInEx Pack for Tales of the Shire](https://www.nexusmods.com/talesoftheshirealordoftheringsgame/mods/6) installed from Nexus Mods: the build of BepInEx 5 made for this game, which every Tales of the Shire mod needs
- The [ModdingTools mod](https://www.nexusmods.com/talesoftheshirealordoftheringsgame/mods/3/), installed in the game; it is needed to build and to run

## Building

Create `Directory.Path.props` in the repository root with the path to your game install (see `docs/systems/01-build-and-deploy.md`), then:

```
dotnet build TOTS_Multiplayer\TOTS_Multiplayer.csproj -t:Compile   # compile only
dotnet build TOTS_Multiplayer.sln                                  # compile AND copy the mod into the game
```

A full build deploys into the game's `BepInEx\plugins\Multiplayer\` folder.

## Documentation

Start with `docs/README.md`. `CLAUDE.md` is a condensed guide to the architecture and conventions.

## Licence

MIT (`LICENSE`; `TOTS_Multiplayer/LICENSE`, the same text, ships in the download). It was LGPL 2.1 at the root, from the import, until 2026-12-10. The Photon SDK under `UnityRealtimeNetworkService/Photon/` has its own terms.
