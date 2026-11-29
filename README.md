# Tales of the Shire Multiplayer

An unofficial BepInEx 5 mod (`Multiplayer.dll`) that adds online multiplayer to *Tales of the Shire*, over Photon Realtime or Steam networking.

**Status: prototype.** Over Photon, two players can now play a day together, seen in the running game on 2026-11-19 with two copies of the game on one machine (`docs/TEST-RUNS.md`, the goal's run G-22): the host opens a room by loading a save and the other player joins it from the main menu; they see each other walk and work (looks, animation, the tool in hand, name tags); they share the host's clock and weather, the forageables, the pantry and the other household stores, gifts from one backpack to the other, the garden (planting, watering, growth, harvest) and decorating; they sleep through the night together; only the host saves, with every player's backpack and coins in its save; and a player who leaves, or whose host quits and loads again, comes back where they were with what they had. Since then the shops, the home's styling, cooking, fishing and unlocks are shared too, each player has their own mail, clubs, tutorials and friendship with the villagers (the village's "Become a Local" points shared), the host's bed ends the day for everyone: the other players are brought beside the bed and sleep with the host, and at midnight everyone falls asleep where they stand, and the villagers are the host's: everyone sees them in the same places, and the one a player talks to stops and turns to that player on every game, and a cutscene plays only for the player whose game started it, while the others carry on and see that player's name tag say so, and shared meals are the household's: anyone invites, the player who rings the bell hosts it, and everyone at the table gets the guests' friendship (2026-11-21). Since then the story (one tale for everyone, the host's), festivals, the background villagers and animals, emotes, the map, chat, and the Host Game, Multiplayer and Players menus have followed. Known gaps: the Steam transport has never run, more than one joining player has not been tried, there is no new host when the host leaves, and Photon's licence does not clearly allow shipping its DLLs (`docs/reference/PHOTON-LICENCE.md`, `docs/BUGS.md`, `docs/BACKLOG.md`). It is not released. Back up your saves before running it.

For players: [`TOTS_Multiplayer/README.md`](TOTS_Multiplayer/README.md) is the guide that ships with the mod (setup, playing together, known problems), written for people who have never installed a mod.

## Layout

| Folder | Contents |
|---|---|
| `TOTS_Multiplayer/` | The plugin: game integration, Harmony patches, and this mod's network services and events (under `Example/`) on the shared framework |
| `PhotonServiceLayer/` | Photon implementation of the transport interface |
| `SteamServiceLayer/` | Steam implementation of the transport interface (lobbies and Steam's relay network), the default |
| `UnityRealtimeNetworkService/` | **A git submodule** (`git submodule update --init`): the network code shared with the Against the Storm mod. The three projects below and `Framework/`, the framework for rooms, players and packets, compiled into the plugin |
| `UnityRealtimeNetworkService/DirectServiceLayer/` | Direct implementation: the players' games connect to the host's address over UDP (LiteNetLib), no service |
| `UnityRealtimeNetworkService/HostRelayLayer/` | The host-relay protocol Steam and Direct share: the host keeps the room and forwards packets |
| `UnityRealtimeNetworkService/RealtimeService/` | Transport-agnostic contracts (`IRealtimeLayer`, packets, players, rooms) and a mock |
| `Photon/` | Vendored Photon Realtime SDK |
| `docs/` | Documentation: one page per system, known bugs, backlog, design alternatives |
| `UnofficialPatch/` | A separate mod with its own solution: improvements to the game itself (bug fixes first), no multiplayer code (to move to its own repository) |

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
