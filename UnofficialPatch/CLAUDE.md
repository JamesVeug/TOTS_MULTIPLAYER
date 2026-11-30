# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this folder.

## What this is

A BepInEx 5 plugin (`UnofficialPatch.dll`, GUID `TOTS.UnofficialPatch`) that improves the game *Tales of the Shire* itself: fixes for its defects (errors the unmodded game throws, behaviour it evidently did not mean), and changes or additions to it. Nothing multiplayer.

It lives inside the TOTS_Multiplayer repository for now and will move to its own repository (github.com/JamesVeug/TOTS_UNOFFICIALPATCH, created empty 2026-11-30): it must stay independent of everything outside this folder. No reference to the multiplayer projects (`TOTS_Multiplayer`, `RealtimeService`, the service layers) or to ModdingTools, and they none to it. A game defect found while working on the multiplayer belongs here, with its fix removed from the multiplayer.

## Build

```
dotnet build UnofficialPatch\UnofficialPatch.csproj -t:Compile   # compile only, no deploy
dotnet build UnofficialPatch.sln                                 # build AND deploy into the game
```

- A full build deploys: its `Deploy` target packages the DLL, `README.md`, `CHANGELOG.md` and `manifest.json` into `bin\<Config>\net48\NexusMods\` and copies them into the game's `BepInEx\plugins\UnofficialPatch\`. Those three files are player-facing.
- The game's install path `TOTSPath` comes from the nearest `Directory.Path.props` at or above this folder (git-ignored; for now the multiplayer repository's root one):
  ```xml
  <Project><PropertyGroup><TOTSPath>C:\Program Files (x86)\Steam\steamapps\common\TOTS</TOTSPath></PropertyGroup></Project>
  ```
- `Assembly-CSharp.dll` is referenced with `Publicize="true"`, so private members are directly accessible. Add other game assemblies from `$(TOTSPath)\TotS_Data\Managed\` only when a patch needs them.
- `LangVersion=latest`, target `net48`. The version is `<Version>` in the csproj; update `manifest.json` and `CHANGELOG.md` by hand.
- No tests. Verification is running the game and reading `$(TOTSPath)\BepInEx\LogOutput.log`; say plainly when a fix is compiled but not seen working in the game. A defect counts as the game's only when it has been seen with every other mod that patches the code involved removed.

## Backlog

`BACKLOG.md` (this folder, not shipped) lists the planned changes in order, `U-nn` each, with what was found in the game and what is left for the user to decide. A task done and seen in the game leaves it for the README and the changelog.

## Conventions

- **Every change to the game is noted in `UnofficialPatch/README.md`**, in the same change as the code: a new patch, a patch that changes what it does, or one removed. The README is player-facing (it ships in the package), so it must always list exactly what this mod changes in the game. Its "Changes" is one simple bullet list (the user, 2026-11-30): each bullet one short, plain sentence said to a player (no class or method names), starting with **Added** (something the game did not have), **Changed** (game behaviour made different on purpose) or **Fixed** (a defect), in that order. Every bullet is relative to the game without any mods, never to an earlier version of this mod: when a patch changes, rewrite its bullet. Settings go in the README's "Settings" list, not in the bullets.
- Every Tales of the Shire mod's README recommends installing the [BepInEx Pack for Tales of the Shire](https://www.nexusmods.com/talesoftheshirealordoftheringsgame/mods/6) from Nexus Mods to play mods (the user, 2026-11-30); keep it in any README or install step written here.
- `CHANGELOG.md` is the version history: under each version, the same kind of list (Added, Changed, Fixed), holding only what that version changed, with short bullets too.
- One file per game area, `Patches/<Area>_Patches.cs`, static `[HarmonyPatch]` classes applied in bulk by `Plugin.Awake`.
- Read the game's code before writing a patch: ILSpy output is in the multiplayer repository's `Decompiled/` (git-ignored, copyrighted: never commit it or copy game code here). For a transpiler, check real IL.
- Prefer fixing the cause over hiding the error. Silence an error only when it is harmless and the cause cannot be reached.
- Each patch class's summary says what the player saw, the cause in the game's code and what the fix does.
- Log through `Plugin.Log`, once per kind of event, not per frame.
- A save written with this mod must still load without it. Anything the game alone cannot read back (a placed ingredient has no placeable without this mod, and its scene's load would stall) is written so the game skips it (`FoodDecor_Patches`: the item's type ID gets an alias the game does not know), and the README's "Removing the mod" says what is lost.
- The running game keeps the plugin it started with (BepInEx does not lock the DLL, so a deploy succeeds): restart the game after deploying.
- Settings are BepInEx config entries bound in `Plugin.Awake`; each one is in the README's "Settings" list, saying what turning it off does.

## Control tools and the menu pictures

- `ControlTools.cs` registers tools for TOTS_Control, the localhost control server AI agents drive the game through (a separate development tool, the TOTS_MCP repository). TOTS_Control finds the private `Plugin.RegisterControlTools` by name; this mod has no reference to it and must keep it that way. The tools appear as `unofficial_patch_*`: `menu_record` (render the game camera to a JPG with hobbits, animals, fish shadows and ripples, the guide bird, the sparkles on things to use and UI hidden), `menu_background` (what the main menu picked and why, or what a place and time would get), `area_floor` (a game area's outline as boxes), `stores` (the physical stores loaded, their screens and tabs, and the woodpile store's contents, allowed items and save block), `decorate_reach` (U-03: the decorating boundary in use, the placed decorations reaching over or standing outside it; `{fix: false}` turns the fix off to compare), `firepit` (U-04: each fire pit's burn time, the loaded ones' fire and prompt; test aids to set a burn time and tune the fire's look), `inspect` (a scene object's or an item's prefab's children and components).
- The main menu's background (`MenuBackground_Patches`) prefers the Continue save's own picture (`SavePictures`: taken when the game's `SaveGameManager.SaveGame` runs, or once the player is free again for a save made under a menu or a night; kept in `<game data>/UnofficialPatch/SavePictures/`, pruned at the menu), else the shipped pictures. Settings: `Main Menu` / `Place Background` (all of it), `Picture Each Save`.
- The shipped pictures are `UnofficialPatch/MenuBackgrounds/*.jpg` with `index.json` (per location: where the player stood, an interior's floor boxes, one picture per time of day). The `Deploy` target ships the folder. They are re-recorded with `Tools/MenuBackgrounds/record.py` (needs the game running with TOTS_Control; `locations.json` holds each location's player spot and camera): `record [slug...]`, then `index`. Do not save the game afterwards: the script moves the player and the clock. About 20 MB at 1600x900; seasons are not recorded (summer only).
