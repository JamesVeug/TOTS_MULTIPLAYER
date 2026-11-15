# Tales of the Shire Multiplayer

An unofficial mod that adds online multiplayer to Tales of the Shire.

**This is an early, unfinished prototype. It may not work, and it changes how saves are loaded and written. Back up your saves before using it.**

## Requirements

- [BepInEx 5](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.21) (5.4.21)
- The [ModdingTools mod](https://www.nexusmods.com/talesoftheshirealordoftheringsgame/mods/3/)

## Install

Extract the zip into the game folder (the one with `TotS.exe` in it), so that `BepInEx/plugins/Multiplayer/Multiplayer.dll` exists.

## Playing together

This is how it is meant to work:

1. Everyone uses the same **Room Name** and **Fixed Region** (see Settings). The room name is the invitation: anyone who has it can join.
2. The host loads a save with **Continue** or **Load Game**. That opens the room.
3. Everyone else presses **Multiplayer** on the main menu and is sent the host's world.

If the mod cannot reach its servers, your save still loads and you play offline.

## Settings

In `BepInEx/config/TOTS.Multiplayer.cfg`, or the Mods tab of the game's settings screen.

| Setting | What it does |
|---|---|
| Multiplayer / Active | Turn the online part of the mod off |
| Photon / Fixed Region | Server region. Everyone in a session needs the same one |
| Photon / Player Name | Your name as other players see it |
| Photon / Room Name | The room you host and the room you join. Generated for you; share it with the people you want to play with |
| Photon / Max Players | Player limit of the room you host |
| Photon / App Id | Advanced: use your own Photon app instead of the shared one |
| Debug / Spawn Test Bot | For mod development |
| Debug / Trace Logging | For mod development: much more detail in the log |

## Known limitations

- Other players' hobbits stand still and all look the same.
- The world is copied to a joining player once. Nothing either player does afterwards is shared.
- Nothing is remembered about a player between sessions.
- Errors are only written to `BepInEx/LogOutput.log`; nothing is shown in the game.
