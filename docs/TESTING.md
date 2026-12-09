# Testing two players on one machine

**Status:** works on Photon, seen 2026-11-19 (`TEST-RUNS.md`): two copies of the game ran side by side, the second joined the first's room through the Multiplayer mod and loaded its world. Since H-01 (the same day) the TOTS_MCP bridge launches and tracks both copies itself. The Steam transport cannot be tested this way (both copies are the same Steam user).

The harness (TOTS_Control and the bridge, see `systems/13-control-tools.md`; `UNITY_BUILD_MCP`'s `tots` branch, worktree `C:\GitProjects\UNITY_BUILD_MCP-tots`, since 2026-12-01, on the core every game's harness shares; it was the TOTS_MCP repository, now read-only) drives both copies: instance A (bridge instance 1) on port 8765, instance B (instance 2) on port 8766. Every "done means" in `BACKLOG.md` is written for this setup. The bridge's README, "Two copies of the game", describes the tools in full.

## Why the obvious way fails

`TotS.exe` is wrapped by Steam's DRM stub (it has a `.bind` section). Started directly, the stub asks Steam to start the game and exits:

- the game Steam starts has no command line (instance A's parent process was `steam.exe` and its command line was just the exe), so arguments given to `TotS.exe`, including the bridge's `game_launch {arguments}`, never reach the game;
- while one copy runs, Steam refuses a second: the stub exited with code 53 after 0.3 s, before Unity or BepInEx started.

## How

1. **Start the second copy with Steam's launch environment.** With `SteamAppId` and `SteamGameId` set to `2016460` (the bridge also sets `SteamOverlayGameId=2016460`, `SteamClientLaunch=1` and `SteamEnv=1`; which of them the stub needs was not narrowed down), the stub runs the game in place, in the started process, instead of handing it to Steam, and command-line arguments arrive.
2. **Give it its own BepInEx folder.** Doorstop 4.5 (`winhttp.dll`) takes `--doorstop-target-assembly <path>`, and BepInEx takes its root folder from where the preloader is (two folders up). Pointing it at `BepInEx_P2\core\BepInEx.Preloader.dll` gives the copy its own `config\` and `LogOutput.log`. `core`, `plugins` and `patchers` in `BepInEx_P2` are directory junctions to the real ones, so a deploy reaches both copies and nothing is duplicated.
3. **Configure B differently** in `BepInEx_P2\config\`: `TOTS.Control.cfg` `Port = 8766`; `TOTS.ModdingTools.cfg` `Auto Continue Save = false` (B must stay at the main menu to join); `TOTS.Multiplayer.cfg` `Transport = Photon`, `Player Name = Player2`, `Spawn Test Bot = false`, the same `Room Name` as A, and its own `Player Id` (Photon refuses a second actor with the same user ID: B's join fails with 32746). A `Player Id` copied from A has to be emptied; the mod makes a new one when B starts.
4. **A needs Photon too.** The user's own config uses `Transport = Steam`: switch it for the run and put it back afterwards.

`game_launch {instance: 2}` does steps 1 to 3 on every launch: it creates `BepInEx_P2` or refreshes it (junctions checked, config files A has and B lacks copied, the step-3 entries set, a `Player Id` equal to A's emptied, B's other entries kept) and starts B. `game_transport` does step 4.

A run (bridge tools):

1. `save_backup` (both copies share the save folder).
   - **A headless host** (6.7's spike, `systems/21-headless-server.md`): `game_launch {instance: 1, arguments: "-batchmode -nographics --multiplayer-transport Direct --multiplayer-host"}` starts A with no window and no GPU device; with A's `Auto Continue Save` on it loads its latest save and hosts by itself (`multiplayer_status` `headless`). Its "You are hosting" notice stays open (`modal_advance` does not know this popup; `ui_click {text: "OK"}` closes it in a windowed game, not tried headless). The control tools work.
   - **Another transport for a run** (6.5): start each copy with `game_launch {instance, arguments: "--multiplayer-transport Direct"}` (or `Steam`, `Photon`); the command line wins over the setting for that run and changes nothing in the config. On Direct, A's room is named by its address (`multiplayer_status` `room.name`) and B joins it by that, or by `127.0.0.1`.
2. `game_transport {transport: "Photon", bot: false}`: A's `Transport` to Photon and its test bot off, the old values remembered.
3. `game_quickstart`: A starts, Continue loads A's latest save, and the bridge hosts the room with `multiplayer_host` (since the mod's 1.12 the main menu's Continue, and ModdingTools' Auto Continue, load offline. A bridge built before TOTS_MCP `8584773` does not host: call `mod_call {tool: "multiplayer_host"}` on A after it). To host as a player does (the one way since 2026-12-10, the main menu's Host Game removed): open the pause menu (`gamepad_button {button: "start"}`), its Game Options tab, and click Host Multiplayer; `save_load {name, host: true}` loads a save and then hosts with `multiplayer_host`.
4. `game_launch {instance: 2}`: B starts and is selected. Then `game_quickstart {join_multiplayer: true}`: B presses the Multiplayer button and the multiplayer menu's Join (5.9; a bridge built before 2026-11-22 22:15 presses only the button: then `ui_click {text: "Join"}`), joins A's room and loads A's world.
5. Switch with `game_select_instance {instance: 1}` / `{instance: 2}`, or give one call `instance`: `game_status`, `game_wait`, `game_quit`, `read_log`, `game_api` and `mod_call` take it (`mod_call {tool: "multiplayer_status", instance: 1}`). Every other tool acts on the selected copy. `read_log` reads the selected copy's log (B's is `BepInEx_P2\LogOutput.log`). `game_status` lists both copies with their process ids. `areas_compare` reads both copies' area tables (`multiplayer_status` `areas`) and streaming lists in one call and says whether the tables agree; `world_streaming {instance}` lists one copy's streamed scenes with load state, `LoadCount` and buffer (H-03).
6. Roll back: `save_discard_new` while the games run, `game_quit {instance: 2}`, `game_quit {instance: 1}` (each reports its own exit and what still runs), `save_restore`, check 17/17, then `game_transport {restore: true}` (it says whether the config file is byte-identical to before).

`BepInEx_P2` stays in the game folder between runs. Deleting it (`Remove-Item` on the junctions removes the links, not the targets) undoes the setup; the next `game_launch {instance: 2}` makes it again.

Without the bridge (PowerShell), B starts with:

```powershell
$G = "C:\Program Files (x86)\Steam\steamapps\common\TOTS"; $env:SteamAppId = '2016460'; $env:SteamGameId = '2016460'; $env:SteamOverlayGameId = '2016460'; $env:SteamClientLaunch = '1'; $env:SteamEnv = '1'; Start-Process "$G\TotS.exe" -WorkingDirectory $G -ArgumentList '--doorstop-target-assembly', "`"$G\BepInEx_P2\core\BepInEx.Preloader.dll`""
```

**The `tots` MCP server's path** (H-04): since 2026-12-01 the harness is `UNITY_BUILD_MCP`'s `tots` branch. A session's `tots` tools come from the bridge its Claude config names; to use the new one, from this repository's folder:

```
claude mcp remove tots -s local
claude mcp add tots -s local -- dotnet C:\GitProjects\UNITY_BUILD_MCP-tots\TOTS_McpBridge\bin\Release\net9.0\TOTS_McpBridge.dll
```

Build it first (`dotnet build C:\GitProjects\UNITY_BUILD_MCP-tots\TOTS_MCP.sln -c Release`); deploy its plugin with `-p:DeployToGame=true` on `TOTS_Control\TOTS_Control.csproj`. The old TOTS_MCP build keeps working against the new plugin (the same routes, plus `/input/key`).

## What to know

- **Shared save folder.** Both copies read and write `%USERPROFILE%\AppData\LocalLow\WetaWorkshop\TotS\` (saves, `UserPrefs.dat`, `SystemPrefs.dat`), synced by Steam Auto-Cloud. Joining wrote nothing to disk in the 2026-11-19 run, but until clients stop saving (backlog G-20) a save on B (the wardrobe's, for one) writes into the same folder. Since G-19 B never autosaves (its night, the wardrobe, quests): only the host's night writes an autosave.
- **Memory.** The two copies used 5.1 GB and 4.3 GB; the 32 GB machine had 1.3 GB free with the user's other programs open. Quit both when done.
- **Same Steam user.** Fine on Photon. The Steam transport needs a second Steam account on a second machine.
- **Which process is which.** The bridge reads each `TotS.exe`'s command line: `BepInEx_Pn` in it is instance n, none is instance 1. So it finds copies another session started too.
- **Launching A while B runs.** Steam would refuse it, so the bridge then starts A with Steam's launch environment as well (also when `game_launch` gets `arguments`, which a launch through Steam drops). Not yet seen in a run.
- **A tool without `instance` acts on the selected copy.** In G-09's run `save_checkpoint` meant for A wrote a save of B's copy of the world, because B was selected. Select A first, or use a tool that takes `instance`.
- **One clock (G-10).** B follows A's clock, weather and season: set them on A (`debug_time` on B is refused, and says so in B's log). A game hour is 60 real seconds on this install, so from 9 AM midnight is 15 minutes away, and the night is shared: set A's time back (`debug_time {hour: 9}`) before it gets late, or let the night come (`systems/15-clock-and-weather.md`, The night). Since G-23 the host's bed ends the day: `sleep` on A starts everyone's night and warps B beside A's bed; `sleep` on B is refused (phase `refused`, the page's text in its result); start B's own `sleep` (`game_api POST /sleep` on instance 2) once its night runs, to press its Continue. With A's `Everyone Goes To Bed` on (A-13, `multiplayer_configure {everyoneToBed: true}` on A; put it back afterwards), `sleep` on either returns phase `waiting for the others` and its job goes on through the night once the last player's `sleep` starts it (`GET /sleep` follows it). At midnight everyone passes out where they stand; each game's day summary waits for its own Continue (`sleep` on that copy follows a night already running and presses it). A debug "next day" on A plays a night on B too. Do not poll `GET /time` many times a second: in G-19's run a 20 Hz poll of both games slowed A to a frame every two seconds. `multiplayer_status` `clock` shows each side's role, the host's votes and a client's corrections.
- **B's mouse can read as held from its start** (G-15, G-18, G-22): its Use never ends (`GET /player/interact` stays `QuickUsing`, `GET /input/action {action: Interaction/Use}` names `/Mouse/leftButton`) and nothing highlights. `POST /input/release-stuck` helps for a moment only; quit B and join again (it comes back where it left, G-21).
- **Look-at prompts win the highlight** beside the pantry (`LE_Intro_Pantry1`) and the bed (`LE_Intro_Bed1`) until used once (`player_interact_with {object: "World_2_2_Design/World_2_2_Lookems/LE_Intro_Bed1/QB_Interact/Interactable"}`, then `dialogue_continue` twice), on each game.
- **The pantry can be used only from inside its nook**, south of `HouseInterior/KitchenPrefab/Pantry` (around (-4.43, 9.40, -71.47)): the game's touch test reaches it from 6 of the 20 stand points around it. Since 2026-11-21 the harness's approach tries those first (`… the game's touch reaches it from 6` in its steps); before, coming in from the east it tried 8 others and reported "the game highlights nothing" (BUG-66 in G-22, which was this).
- **`InvalidOperationException: Multiple detector entries attempted`, in pairs, is the game's own** (BUG-67 in G-22 and 4.10, which was this): two of the home interior's trigger area detectors have several overlapping boxes, and a hobbit stepping into a second box while the first is counted makes the game throw once for each of the two areas on it. Seen with the multiplayer off (`TEST-RUNS.md` 2026-11-21). TOTS_Control's `GET /areas/detector-watch` names the detector, area, visitor and colliders of any such repeat.
- **`debug_time` on the same day dries the garden**: it raises the game's date-changed event, and each bed loses a day of water without the plants growing. Set the evening first, then water, then sleep (G-22).
- **Sessions see new tools only when they start.** A session opened before the bridge was rebuilt keeps its old tool list; reach a missing tool's route with `game_api`.

## Save compatibility (4.12)

A repeatable check that saves load and keep their data whichever way they are played: with the mod on, with `Multiplayer` / `Active` off, and with the mod removed. Run it after any change to what a save holds (a new block version, a new save system, a change to what a write keeps). First run 2026-11-29 (`TEST-RUNS.md`).

- **The test set:** the save backup `20261129-045310-4_12-test-saves` (`save_backups`; restore it with `save_restore`, after backing up the folder). Its saves, by role:
  - **S1**, a single-player save the mod never touched: `MrPlayer Tunnelly 04th Summer 1390, 09_30 AM`;
  - **S2**, S1 saved once with the mod on offline: `… 09_30 AM_1`;
  - **S3**, a multiplayer save (block version 7) with five records, homes made and brought, each home's setting: `MrPlayer Tunnelly 10th Summer 1390, 08_45 AM`;
  - **S4**, the same written while the host showed Balbo's home and Balbo decided the host's (A-18c): `… 09_15 AM`; the host's home there fingerprints `13c0db52741f` (`multiplayer_test_home {placed}`);
  - **S5**, older blocks: version 5 `MrPlayer Tunnelly 05th Summer 1390, 11_15 AM`, version 6 `MrPlayer Tunnelly 10th Summer 1390, 08_15 AM`, and a prototype save with an empty block, `Network2 Bolger 01st Summer 1390, 01_45 PM`;
  - **S6**, a client's own save written offline after the host left: `Balbo Smallburrow 10th Summer 1390, 09_15 AM`.
  
  `multiplayer_save_compare {a}` (one save) says which block version each holds.
- **Each round** (one game, instance 1): load every test save with `save_load`, `save_checkpoint` at once, and once a night (`debug_next_day`, its autosave) in S3. Three rounds: the mod's folder moved out of `BepInEx\plugins` for one start, then `Active = false` in `BepInEx\config\TOTS.Multiplayer.cfg` (keep a copy of the file and put it back), then the mod on, loading the first round's results. ModdingTools' Auto Continue loads the newest save at start: wait for it, and count it as a load.
- **Compare** each result with its original with the mod on (`multiplayer_save_compare {a, b}` reads both files and never loads them; it works with `Active` off too): `multiplayer.blockEqual` and every record `equal` after a session without the mod; `itemsMissingInB` 0 for every record; `items.onlyInA` 0 (nothing lost). The game's own blocks always differ a little after a load and a save (`StreamingManager` near the player, `CameraManager`, `TutorialManager`, `NPCManager`, `DateTime`, `MiscReferenceDataLookup`, sometimes `QuestManager`): S1 resaved without the mod is the baseline. A block upgraded to a new version differs byte for byte: compare its records field by field with `multiplayer_save_contents` (every field but the new ones the same).
- **Then host** a result of the mod-removed round with a client joining (How, above): the client's own home (`multiplayer_test_home {placed}` fingerprint), inventories and every home's setting as before.
- **Logs:** no exception from the mod. Known noise: TOTS_Control's `Start() can not take parameters`, the game's `ParticleSystem with name … not found` (footsteps).
- **Anything that does not load, loses or changes data:** tell the user before fixing it (the user's rule, 4.12).

## Other options

| Option | Verdict |
|---|---|
| **The in-process bot** (`systems/11-bots.md`, `multiplayer_bot_spawn`) | Keep for network-only checks: joining, leaving, the roster, a remote hobbit on the host, and a moving remote hobbit (`multiplayer_bot_move`, H-02: a circle, points, a far point, warps). It shares the host's process and game, so it has no world: it can never load a world, act in one, or show the client's side. |
| **A copy of the game folder** | Not needed. It would be 2.9 GB (563 GB free); it does not get around the Steam stub on its own. |
| **Windows Sandbox, a second Windows user** | Not tried. Sandbox is not part of Windows 11 Home; a second user would need Steam signed in there too. |
| **Removing the DRM stub** (Steamless) | Not tried and not needed: third-party software that rewrites the exe. |
| **A second machine or Steam account** | Needed only for the Steam transport (`BACKLOG.md` 1.13). |
| **Unit tests** outside the game | Still worth having for packet serialization and sequencing (F-96); they cannot replace either of the above. |
