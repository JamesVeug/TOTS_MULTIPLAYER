# Testing two players on one machine

**Status:** works on Photon, seen 2026-11-19 (`TEST-RUNS.md`): two copies of the game ran side by side, the second joined the first's room through the Multiplayer mod and loaded its world. The Steam transport cannot be tested this way (both copies are the same Steam user).

The harness (TOTS_Control and the TOTS_MCP bridge, see `systems/13-control-tools.md`) drives both copies: instance A on port 8765, instance B on port 8766. Every "done means" in `BACKLOG.md` is written for this setup.

## Why the obvious way fails

`TotS.exe` is wrapped by Steam's DRM stub (it has a `.bind` section). Started directly, the stub asks Steam to start the game and exits:

- the game Steam starts has no command line (instance A's parent process was `steam.exe` and its command line was just the exe), so arguments given to `TotS.exe`, including the bridge's `game_launch {arguments}`, never reach the game;
- while one copy runs, Steam refuses a second: the stub exited with code 53 after 0.3 s, before Unity or BepInEx started.

## How

1. **Start the second copy with Steam's launch environment.** With `SteamAppId` and `SteamGameId` set to `2016460` (the run also set `SteamOverlayGameId=2016460`, `SteamClientLaunch=1` and `SteamEnv=1`; which of them the stub needs was not narrowed down), the stub runs the game in place instead of handing it to Steam, and command-line arguments arrive.
2. **Give it its own BepInEx folder.** Doorstop 4.5 (`winhttp.dll`) takes `--doorstop-target-assembly <path>`, and BepInEx takes its root folder from where the preloader is (two folders up). Pointing it at `BepInEx_P2\core\BepInEx.Preloader.dll` gives the copy its own `config\` and `LogOutput.log`. `core`, `plugins` and `patchers` in `BepInEx_P2` are directory junctions to the real ones, so a deploy reaches both copies and nothing is duplicated.
3. **Configure B differently** in `BepInEx_P2\config\`: `TOTS.Control.cfg` `Port = 8766`; `TOTS.ModdingTools.cfg` `Auto Continue Save = false` (B must stay at the main menu to join); `TOTS.Multiplayer.cfg` `Transport = Photon`, `Player Name = Player2`, `Spawn Test Bot = false`, the same `Room Name` as A.
4. **A needs Photon too.** The user's own config uses `Transport = Steam`: switch it for the run and put it back afterwards.

Setup, once (PowerShell; the game folder is writable by the user, no admin needed):

```powershell
$G = "C:\Program Files (x86)\Steam\steamapps\common\TOTS"; $P2 = "$G\BepInEx_P2"
New-Item -ItemType Directory -Force "$P2\config" | Out-Null
foreach ($d in 'core','plugins','patchers') { New-Item -ItemType Junction -Path "$P2\$d" -Target "$G\BepInEx\$d" | Out-Null }
Copy-Item "$G\BepInEx\config\*.cfg" "$P2\config\"
# then edit the four entries of step 3 in $P2\config\
```

A run:

1. Back up the saves (`save_backup`; both copies share the save folder).
2. Start A as usual: `game_quickstart` (Continue hosts the room).
3. Start B:

```powershell
$G = "C:\Program Files (x86)\Steam\steamapps\common\TOTS"; $env:SteamAppId = '2016460'; $env:SteamGameId = '2016460'; $env:SteamOverlayGameId = '2016460'; $env:SteamClientLaunch = '1'; $env:SteamEnv = '1'; Start-Process "$G\TotS.exe" -WorkingDirectory $G -ArgumentList '--doorstop-target-assembly', "`"$G\BepInEx_P2\core\BepInEx.Preloader.dll`""
```

4. `game_select_instance {port: 8766}`, `game_wait main_menu`, then `POST /mods/multiplayer/join` through `game_api` (or the bridge's `multiplayer_join`), then `game_wait player_can_move`. B is in A's world.
5. Switch between them with `game_select_instance` (8765 / 8766). B's log is `BepInEx_P2\LogOutput.log`; `read_log` only reads A's.
6. Roll back as usual: `save_discard_new` while the games run, quit both, `save_restore`, check 17/17.

`BepInEx_P2` was left in the game folder after the 2026-11-19 run. Deleting it (`Remove-Item` on the junctions removes the links, not the targets) undoes the setup.

## What to know

- **Shared save folder.** Both copies read and write `%USERPROFILE%\AppData\LocalLow\WetaWorkshop\TotS\` (saves, `UserPrefs.dat`, `SystemPrefs.dat`), synced by Steam Auto-Cloud. Joining wrote nothing to disk in the 2026-11-19 run, but until clients stop saving (backlog G-20) a night or a save on B writes into the same folder.
- **Memory.** The two copies used 5.1 GB and 4.3 GB; the 32 GB machine had 1.3 GB free with the user's other programs open.
- **Same Steam user.** Fine on Photon. The Steam transport needs a second Steam account on a second machine.
- **Harness gaps** (backlog H-01): `game_launch` and `game_quickstart` only start the game when no `TotS.exe` runs; `game_quit` on one copy reports "still running" while the other runs (it counts processes by name; the copy itself quits); `read_log` reads only A's log; arguments to `game_launch` are lost through the Steam relaunch.

## Other options

| Option | Verdict |
|---|---|
| **The in-process bot** (`systems/11-bots.md`, `multiplayer_bot_spawn`) | Keep for network-only checks: joining, leaving, the roster, a remote hobbit on the host, and (with H-02) moving remote hobbits. It shares the host's process and game, so it has no world: it can never load a world, act in one, or show the client's side. |
| **A copy of the game folder** | Not needed. It would be 2.9 GB (563 GB free); it does not get around the Steam stub on its own. |
| **Windows Sandbox, a second Windows user** | Not tried. Sandbox is not part of Windows 11 Home; a second user would need Steam signed in there too. |
| **Removing the DRM stub** (Steamless) | Not tried and not needed: third-party software that rewrites the exe. |
| **A second machine or Steam account** | Needed only for the Steam transport (`BACKLOG.md` 1.13). |
| **Unit tests** outside the game | Still worth having for packet serialization and sequencing (F-96); they cannot replace either of the above. |
