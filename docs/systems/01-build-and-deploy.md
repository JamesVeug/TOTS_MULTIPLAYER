# Build and deploy

**Status:** working. Library projects verified to build; the plugin project deploys on build.

## Key files

- `TOTS_Multiplayer.sln` — four projects.
- `Directory.Build.props` → imports `Directory.Path.props`, which defines `TOTSPath` (game install folder).
- `NuGet.Config` — adds the BepInEx NuGet feed.
- `TOTS_Multiplayer/TOTS_Multiplayer.csproj` — plugin, `Deploy` target.
- `Photon/`, `RealtimeService/`, `PhotonServiceLayer/` — library projects.

## How it works

All projects target `net48`. Dependency order:

```
Photon  ←  PhotonServiceLayer  ←  TOTS_Multiplayer (Multiplayer.dll)
RealtimeService  ←┘                 ↑
RealtimeService  ───────────────────┘
```

Game assemblies are referenced straight from `$(TOTSPath)\TotS_Data\Managed\`. `Assembly-CSharp.dll` and `ArticyRuntime.dll` are publicized by `BepInEx.AssemblyPublicizer.MSBuild`, so private game members compile as if public.

`TOTS_Multiplayer` also references `$(TOTSPath)\BepInEx\plugins\ModdingTools\ModdingTools.dll`. ModdingTools must be installed in the game to build and to run.

### Deploy target

Runs after every build of `TOTS_Multiplayer`:

1. Deletes `bin\<Config>\net48\NexusMods\`.
2. Copies `Multiplayer.dll`, `Photon.dll`, `Photon3Unity3D.dll` (netstandard2.0 build), `PhotonServiceLayer.dll`, `RealtimeService.dll`, `CHANGELOG.md`, `README.md`, `manifest.json`, `icon.png` into `NexusMods\Mod\BepInEx\plugins\Multiplayer\`.
3. Copies that tree into `$(BepInExPath)\plugins\`, i.e. the live game install.

`BepInExPath` is hardcoded in the csproj and does not derive from `TOTSPath`.

## Commands

| Goal | Command |
|---|---|
| Build + deploy to game | `dotnet build TOTS_Multiplayer.sln` |
| Compile-check everything, **no deploy** | `dotnet build TOTS_Multiplayer\TOTS_Multiplayer.csproj -t:Compile` |
| Compile-check libraries only | `dotnet build PhotonServiceLayer\PhotonServiceLayer.csproj` |
| Runtime log | `$(TOTSPath)\BepInEx\LogOutput.log` |

`-t:Compile` builds the referenced projects and compiles the plugin but stops before the `Build` target, so the `Deploy` target never runs. Verified: 0 errors, nothing copied to the game.

There are no tests and no linter.

## First-time setup

`Directory.Path.props` is git-ignored because it is a per-machine path. Create it in the repo root:

```xml
<Project>
    <PropertyGroup>
        <TOTSPath>C:\Program Files (x86)\Steam\steamapps\common\TOTS</TOTSPath>
    </PropertyGroup>
</Project>
```

The game must have BepInEx 5 and ModdingTools installed. `Decompiled/` is also git-ignored; regenerate it with the commands in `docs/reference/DECOMPILED.md`.

## Known issues

- Two `Photon3Unity3D` HintPaths point at folders that no longer exist (`RealtimeService.csproj`, `TOTS_Multiplayer.csproj`). The build survives because the DLL arrives transitively. See BUG-33.
- `LangVersion` is declared twice in `TOTS_Multiplayer.csproj` (`7.3` then `latest`); `latest` wins. The three library projects really are C# 7.3.
- Packaging copies a `README.md`, `CHANGELOG.md` and `manifest.json` that describe a different mod (ModdingTools). See BUG-33.
- `PLUGIN_VERSION` in `Plugin.cs` (`0.1.0`) and `<Version>` in the csproj (`0.1.2`) disagree.
- `BepInExPath` in the csproj is hardcoded rather than derived from `TOTSPath`, so the deploy step only works for the default Steam location.
