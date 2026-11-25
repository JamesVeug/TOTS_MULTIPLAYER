# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this folder.

## What this is

A BepInEx 5 plugin (`UnofficialPatch.dll`, GUID `TOTS.UnofficialPatch`) that fixes defects in the game *Tales of the Shire* itself: errors the unmodded game throws, and behaviour it evidently did not mean. It adds no features and changes no game rules.

It lives inside the TOTS_Multiplayer repository for now and will move to its own repository: it must stay independent of everything outside this folder. No reference to the multiplayer projects (`TOTS_Multiplayer`, `RealtimeService`, the service layers) or to ModdingTools, and they none to it. A game defect found while working on the multiplayer belongs here, with its fix removed from the multiplayer.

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

## Conventions

- **Every change to the game is noted in `UnofficialPatch/README.md`** (its Fixes table: the area, what the player saw, what the fix does), in the same change as the code: a new patch, a patch that changes what it does, or one removed. The README is player-facing (it ships in the package), so it must always list exactly what this mod changes in the game. Add a `CHANGELOG.md` line too.

- One file per game area, `Patches/<Area>_Patches.cs`, static `[HarmonyPatch]` classes applied in bulk by `Plugin.Awake`.
- Read the game's code before writing a patch: ILSpy output is in the multiplayer repository's `Decompiled/` (git-ignored, copyrighted: never commit it or copy game code here). For a transpiler, check real IL.
- Prefer fixing the cause over hiding the error. Silence an error only when it is harmless and the cause cannot be reached.
- Each patch class's summary says what the player saw, the cause in the game's code and what the fix does.
- Log through `Plugin.Log`, once per kind of event, not per frame.
