# Tales of the Shire Multiplayer

An unofficial BepInEx 5 mod (`Multiplayer.dll`) that adds online multiplayer to *Tales of the Shire*, using Photon Realtime.

**Status: early prototype.** The code paths for hosting a world and joining it exist, but none of it has been confirmed working in the running game. It is not ready for players. Back up your saves before running it.

## Layout

| Folder | Contents |
|---|---|
| `TOTS_Multiplayer/` | The plugin: game integration, Harmony patches, and the networking framework (under `Example/`) |
| `PhotonServiceLayer/` | Photon implementation of the transport interface |
| `RealtimeService/` | Transport-agnostic contracts (`IRealtimeLayer`, packets, players, rooms) and a mock |
| `Photon/` | Vendored Photon Realtime SDK |
| `docs/` | Documentation: one page per system, known bugs, backlog, design alternatives |

## Requirements

- *Tales of the Shire* (Steam) with BepInEx 5 installed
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

See `LICENSE` and `TOTS_Multiplayer/LICENSE`. The Photon SDK under `Photon/` has its own terms.
