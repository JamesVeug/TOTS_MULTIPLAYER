# Decompiled reference code

`Decompiled/` holds ILSpy output for the assemblies this mod patches or depends on. It is **reference only**: git-ignored, never compiled, never shipped. Much of it is copyrighted by the game's developers.

## What is there

| Folder | Source DLL | Files | Why it is useful |
|---|---|---|---|
| `Assembly-CSharp/` | `TotS_Data\Managed\Assembly-CSharp.dll` | ~3,500 | The game. Everything under `TotS/` — managers, save systems, UI, player, NPCs. Start here. |
| `Assembly-CSharp-firstpass/` | `Managed\Assembly-CSharp-firstpass.dll` | 92 | Third-party plugins compiled with the game (UniStorm weather, DOTween glue, light probes) and a little `TotS`/`WW` code. Rarely needed. |
| `ModdingTools/` | `BepInEx\plugins\ModdingTools\ModdingTools.dll` | 123 | The ModdingTools mod this plugin depends on: `ModdedSaveManager`, the in-game Mods settings tab, hotkeys, helpers. See [MODDINGTOOLS.md](MODDINGTOOLS.md). |
| `WW.Core.Runtime/` | `Managed\WW.Core.Runtime.dll` | 18 | Studio utility attributes (`AutoPopulate…`) and error reporting used throughout game code. |
| `WDebugCore/` | `Managed\WDebugCore.dll` | 8 | `WDebug<T>` logging base class. The game declares a nested `WDebug` in most managers; the plugin's `UnityRealtimeNetworkService/Framework/Util/WDebug.cs` is a stand-in for it. |
| `ArticyRuntime/` | `Managed\ArticyRuntime.dll` | 166 | The Articy dialogue runtime: the global variables' storage and change notification (`Articy/Unity/BaseGlobalVariables.cs`, `ArticyNotificationManager.cs`), forecasts (shadow states), the flow player. Decompiled for A-01. |
| `Facepunch.Steamworks.Win64/` | `Managed\Facepunch.Steamworks.Win64.dll` | 542 | The Steam wrapper the game ships and initialises. Shows exactly which Steam APIs are available for a Steam transport (`ALTERNATIVES.md` §1). |

Each folder is an ILSpy "project" export: one file per type, directories by namespace, plus a generated `.csproj` that is not part of the solution.

## What was left out, and why

| DLL | Reason |
|---|---|
| `Photon3Unity3D.dll` | Closed-source part of the Photon SDK. Use Photon's public documentation; the open part is already in `UnityRealtimeNetworkService/Photon/PhotonRealtime/`. |
| `UniTask*.dll`, `DOTween.dll`, `protobuf-net.dll`, `Newtonsoft.Json.dll` | Public libraries with public source and docs. |
| `UMA_Core.dll`, `UMA_Content.dll` | Open-source avatar system (UMA). Worth decompiling when working on appearance sync (`DynamicCharacterArt` wraps it), not before. |
| `Unity*.dll`, `System*.dll`, `Mono*.dll` | Engine and framework. |
| `BepInEx\core\*.dll` | BepInEx and Harmony have public docs. |
| `ModdingTools\Editor\TOTS_Editor.dll` | Companion editor tool, not loaded by this plugin. |

## Regenerating

Run from the repo root after a game or ModdingTools update. `ilspycmd` is a .NET global tool (`dotnet tool install -g ilspycmd`).

```powershell
$g = 'C:\Program Files (x86)\Steam\steamapps\common\TOTS'   # same as TOTSPath
$m = "$g\TotS_Data\Managed"
ilspycmd -p --nested-directories -r $m -o Decompiled\Assembly-CSharp            "$m\Assembly-CSharp.dll"
ilspycmd -p --nested-directories -r $m -o Decompiled\Assembly-CSharp-firstpass  "$m\Assembly-CSharp-firstpass.dll"
ilspycmd -p --nested-directories -r $m -o Decompiled\WW.Core.Runtime            "$m\WW.Core.Runtime.dll"
ilspycmd -p --nested-directories -r $m -o Decompiled\WDebugCore                 "$m\WDebugCore.dll"
ilspycmd -p --nested-directories -r $m -o Decompiled\Facepunch.Steamworks.Win64 "$m\Facepunch.Steamworks.Win64.dll"
ilspycmd -p --nested-directories -r $m -o Decompiled\ArticyRuntime              "$m\ArticyRuntime.dll"
ilspycmd -p --nested-directories -r $m -r "$g\BepInEx\core" -o Decompiled\ModdingTools "$g\BepInEx\plugins\ModdingTools\ModdingTools.dll"
```

Delete a folder first if types were removed upstream; ILSpy does not clean stale files.

## Using it well

- **Search by type name.** One file per type, so `Glob` for `**/PlayerManager.cs` beats grepping.
- **Private members are real.** The plugin compiles against a publicized `Assembly-CSharp`, so anything visible here can be called or patched directly.
- **Transpilers need IL, not C#.** Decompiled C# hides branch targets. Dump IL with `ilspycmd -il "<Managed>\Assembly-CSharp.dll" > out.il` (the `-t` filter is ignored in IL mode; search the output for the method).
- **Empty `catch` blocks are real.** The game swallows exceptions in many places (notably every save-system callback). If something silently does nothing, look for one.
- **`[RuntimeInitializeOnLoadMethod]` works for the game, not for plugins.** Do not copy that pattern.
- **Line numbers drift.** Docs cite decompiled files by path and member name, not line.

For a guided tour of the game code, see [GAME-CODE-MAP.md](GAME-CODE-MAP.md).
