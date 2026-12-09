# Build and deploy

**Status:** working. Library projects verified to build; the plugin project deploys on build, and the deployed mod has been seen loading in the game (`TEST-RUNS.md`).

## Key files

- `TOTS_Multiplayer.sln` — seven projects (`HostRelayLayer` and `DirectServiceLayer` since 6.5, 2026-11-26). Since 2026-11-30 three of them (`RealtimeService`, `HostRelayLayer`, `DirectServiceLayer`), since 2026-12-09 five (with `Photon` and `PhotonServiceLayer`, this mod's own copies removed), and the framework's game-free sources (`Framework/`, compiled into the plugin) are in the `UnityRealtimeNetworkService/` git submodule (its own repository): run `git submodule update --init` after a clone. The root `Directory.Build.props` names this game for it (`GameManaged`, `UnityModulesVersion`).
- `Directory.Build.props` → imports `Directory.Path.props`, which defines `TOTSPath` (game install folder).
- `NuGet.Config` — adds the BepInEx NuGet feed.
- `TOTS_Multiplayer/TOTS_Multiplayer.csproj` — plugin, `Deploy` target.
- `SteamServiceLayer/` — the library project here; `UnityRealtimeNetworkService/RealtimeService/`, `.../HostRelayLayer/`, `.../DirectServiceLayer/`, `.../Photon/`, `.../PhotonServiceLayer/` — library projects in the submodule.

## How it works

All projects target `net48`. Dependency order:

```
Photon  ←  PhotonServiceLayer  ←  TOTS_Multiplayer (Multiplayer.dll)
RealtimeService  ←┘                 ↑
RealtimeService  ←  SteamServiceLayer ┤
RealtimeService  ───────────────────┘
```

`SteamServiceLayer` references the game's own `Facepunch.Steamworks.Win64.dll` from `$(TOTSPath)\TotS_Data\Managed\`. It is not copied anywhere: the game already has it loaded.

Game assemblies are referenced straight from `$(TOTSPath)\TotS_Data\Managed\`. `Assembly-CSharp.dll` and `ArticyRuntime.dll` are publicized by `BepInEx.AssemblyPublicizer.MSBuild`, so private game members compile as if public. `Assembly-CSharp-firstpass.dll` (UniStorm, the weather) is referenced unpublicized; its private methods are patched by name.

`TOTS_Multiplayer` also references `$(TOTSPath)\BepInEx\plugins\ModdingTools\ModdingTools.dll`. ModdingTools must be installed in the game to build and to run; the plugin declares it with `[BepInDependency("TOTS.ModdingTools", "0.5.0")]` (the version it was built and tested against; BepInEx refuses to load the plugin, naming the dependency, without it or with an older one) and lists it in `manifest.json`'s `dependencies` as `JamesVeug-ModdingTools-0.5.0`, beside the BepInEx pack.

### Deploy target

Runs after every build of `TOTS_Multiplayer`:

1. Deletes `bin\<Config>\net48\NexusMods\`.
2. Copies `Multiplayer.dll`, `Photon.dll`, `Photon3Unity3D.dll` (Photon's Unity build, copied beside `Photon.dll` by the submodule's `Photon` project; the netstandard2.0 build until 2026-12-09), `PhotonServiceLayer.dll`, `RealtimeService.dll`, `SteamServiceLayer.dll`, `HostRelayLayer.dll`, `DirectServiceLayer.dll`, `LiteNetLib.dll` (NuGet, copied into `DirectServiceLayer`'s bin by `CopyLocalLockFileAssemblies`), `CHANGELOG.md`, `README.md`, `manifest.json`, `icon.png`, `THIRD-PARTY-NOTICES.txt` (Photon's maker and terms, LiteNetLib's MIT licence), `LICENSE` (the mod's, MIT; since 2026-12-10) into `NexusMods\Mod\BepInEx\plugins\Multiplayer\`. The README's screenshots (`images\`) went with it until the user deleted them, 2026-12-10.
3. Zips `NexusMods\Mod` into `NexusMods\Multiplayer-<Version>.zip` (6.3): the download for players, whose top level is the `BepInEx` folder, copied into the game folder as the README's setup guide says.
4. Copies the plugin tree into `$(BepInExPath)\plugins\`, i.e. the live game install.

The package ships Photon's client DLLs, which Photon's current terms do not clearly allow (`../reference/PHOTON-LICENCE.md`); the user decided on 2026-12-10 that the release ships them (backlog 6.4).

`BepInExPath` is `$(TOTSPath)\BepInEx\`.

## Commands

| Goal | Command |
|---|---|
| Build + deploy to game | `dotnet build TOTS_Multiplayer.sln` |
| Compile-check everything, **no deploy** | `dotnet build TOTS_Multiplayer\TOTS_Multiplayer.csproj -t:Compile` |
| Compile-check libraries only | `dotnet build PhotonServiceLayer\PhotonServiceLayer.csproj` |
| Runtime log | `$(TOTSPath)\BepInEx\LogOutput.log` |

`-t:Compile` builds the referenced projects and compiles the plugin but stops before the `Build` target, so the `Deploy` target never runs. Verified: 0 errors, nothing copied to the game.

There are no tests and no linter.

## Making a release

1. **Version**, in three places by hand: `<Version>` in `TOTS_Multiplayer.csproj`, `version_number` in `manifest.json`, and a `# <version>` section at the top of `CHANGELOG.md` in the player README's plain words (what a player of the last release will notice).
2. **ModdingTools:** `[BepInDependency("TOTS.ModdingTools", ...)]` in `Plugin.cs`, `manifest.json`'s `dependencies`, the README and the changelog name the version built and tested against.
3. **Build Release:** `dotnet build TOTS_Multiplayer.sln -c Release`. The download is `TOTS_Multiplayer\bin\Release\net48\NexusMods\Multiplayer-<version>.zip`; the build also deploys it into the game.
4. **Check the zip:** its top level is `BepInEx\plugins\Multiplayer\`, holding the nine DLLs, `CHANGELOG.md`, `README.md`, `manifest.json`, `icon.png`, `LICENSE` and `THIRD-PARTY-NOTICES.txt`. Start the game on that build: the Mods tab shows the Multiplayer settings, and two copies host and join (`TESTING.md`). Record it in `TEST-RUNS.md`.
5. **Commit, tag** `v<version>` and push the tag.
6. **Nexus Mods page:** upload the zip; its requirements are the BepInEx Pack for Tales of the Shire (Nexus mod 6) and ModdingTools (mod 3); the description from the README. Once the page exists, put its address in `manifest.json`'s `website_url`.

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

- `LangVersion` is declared twice in `TOTS_Multiplayer.csproj` (`7.3` then `latest`); `latest` wins. The six library projects really are C# 7.3.
- The version lives in the csproj (`<Version>`, which `Plugin.PLUGIN_VERSION` picks up through the generated `PluginInfo` class) and again, by hand, in `manifest.json` and `CHANGELOG.md`.
- `manifest.json` has no `website_url` (the mod has no page yet).
- `icon.png` was copied from another project and still needs replacing or confirming. `TOTS_Multiplayer/LICENSE` (MIT) names the user (JamesVeug) since 2026-12-09; it is not in the package.
- Photon's licence (`BACKLOG.md` 6.4, `../reference/PHOTON-LICENCE.md`): no express right to ship its client DLLs, and its SDK source (`Photon/`) must stay out of any public repository.
