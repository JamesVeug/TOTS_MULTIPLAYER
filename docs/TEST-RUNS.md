# In-game test runs

What has actually been seen working in the running game, newest first. Everything else in these docs is from reading code. "Seen" means a line in `BepInEx\LogOutput.log` or something on screen; it does not mean the feature is finished.

## 2026-12-10 — the Release build and its download, Photon

The user: prepare the project for release; Photon ships in it. The package gained `LICENSE` (the mod's, MIT) and a Photon entry in `THIRD-PARTY-NOTICES.txt`; the changelog's 0.1.0 became a first-release summary. The first Release-configuration build: `dotnet build TOTS_Multiplayer.sln -c Release`, deployed into the game. Saves backed up (`20261210-112631-release-smoke`), both copies on Photon.

| Check | Seen |
|---|---|
| The download, `bin\Release\net48\NexusMods\Multiplayer-0.1.0.zip` | 21 entries under `BepInEx/plugins/Multiplayer/`: the nine DLLs (`Multiplayer`, `RealtimeService`, `Photon`, `Photon3Unity3D`, `PhotonServiceLayer`, `SteamServiceLayer`, `HostRelayLayer`, `DirectServiceLayer`, `LiteNetLib`), `CHANGELOG.md`, `README.md`, `manifest.json`, `icon.png`, `LICENSE`, `THIRD-PARTY-NOTICES.txt` and six images |
| The Release build loads | A: `Loading [Multiplayer 0.1.0]`, "Loaded TOTS Multiplayer!", transport Photon, the world loaded and hosted (room `E9E4B322`) |
| A client joins on it | B: Multiplayer, Join, in A's world; A's Players tab lists both (host 217 ms, Player2 224 ms); B's metre "Room E9E4B322 (2/10)" |
| No errors | No exception in either copy's log |

Rolled back: no save written; both quit with exit code 0; saves identical to the backup; A's config byte-identical.

**Not covered:** the zip installed on a clean game folder; Steam and Direct on the Release build; anything beyond joining.

## 2026-12-10 — ModdingTools 0.5.0 as a declared dependency

The user: add ModdingTools as a dependency. `Plugin.cs`'s `[BepInDependency]` raised from 0.4.0 to 0.5.0; `manifest.json` lists `JamesVeug-ModdingTools-0.5.0` (UnofficialPatch's name for it); README and CHANGELOG ask for 0.5.0 or newer. Built and deployed; instance 1 started to the title screen and quit, no save loaded.

| Check | Seen |
|---|---|
| The deployed `manifest.json` | `"dependencies": ["BepInEx-BepInExPack-5.4.2100", "JamesVeug-ModdingTools-0.5.0"]` |
| Load order | `Loading [TOTS Modding Tools 0.5.0]`, then `Loading [Multiplayer 0.1.0]`; no dependency warning |
| The mod starts | "Loaded TOTS Multiplayer!"; `multiplayer_status` active, its build lists `TOTS.ModdingTools@0.5.0` |

**Not covered:** an older ModdingTools installed (BepInEx should refuse to load Multiplayer, naming the dependency); a mod manager reading the manifest's dependency.

## 2026-12-10 — Host Multiplayer and a new game's opening, Photon

The user: test the opening guard (`LorebookHostButton.InOpening`) with a new game. Saves backed up first (`20261210-010651-before-opening-guard`); the new game's autosave discarded and the folder restored at the end (verified). Instance 2 alone (Auto Continue off), mod build `12c5d738` (the build committed as `234cc50`).

| Check | Seen |
|---|---|
| Main menu, New Game | The intro cutscene; `IntroCutscene` (`0x01000004000043A8`) active |
| Pause (gamepad Start) during the first cutscene | Nothing: no Lorebook |
| Character creation (body, clothing, name) | Start is the pages' Continue (on the name page it asked "Are you sure?"): the pause menu cannot open |
| Pause during the second cutscene | Nothing: no Lorebook |
| Second cutscene skipped | `IntroCutscene` completed in the same moment (75.56 s), then "A Warm Welcome: Talk to Orlo" |
| Pause at once, Game Options | Resume, Settings, Save Game, **Host Multiplayer**, Exit to Menu, Exit |
| Host Multiplayer | "You are hosting this world. Other players can join it with the room name "E9E4B322"."; the metre "Room E9E4B322 (1/10) You are the host"; the log's "Hosting room 'E9E4B322' from inside the world" |
| Log | No exception from the mod; the game's own "m_Director destroyed!" (the skipped cutscenes) and the harness's "Start() can not take parameters" |

So the game itself keeps the pause menu shut for the whole opening: the guard never had to hide the button (a fallback for a game build that lets the pause menu open there), and it does not hold the button back once the opening is over.

**Not covered:** the cutscenes watched to the end instead of skipped (the quest completes as the second one ends either way); a friend joining the new world.

## 2026-12-10 — the main menu's Host Game removed; hosting from the pause menu, Photon and Steam

The user: the main menu had grown past the bottom of the game window (Quit off screen); remove Host Game and check the pause menu's Host Multiplayer. Host Game, its menu mode, `NewGameHosting` and `HostLoadPageHint` removed; the two host toggles moved into the Multiplayer menu; Host Multiplayer hidden during a new game's opening (`LorebookHostButton.InOpening`). Saves backed up first (`20261210-005344-before-host-game-removal`); the folder identical to it at the end (33 files). Mod build `eb555a77`; A instance 1, B instance 2.

| Check | Seen |
|---|---|
| A starts (Photon) | ModdingTools' Auto Continue loaded A's save offline, no room |
| A's pause menu, Game Options | Resume, Settings, Save Game, **Host Multiplayer**, Exit to Menu, Exit |
| A presses Host Multiplayer | Log "[LorebookHostButton] Hosting room 'E9E4B322' from inside the world (the pause menu's Host Multiplayer)"; the notice "You are hosting this world… room name "E9E4B322". It is listed in the Multiplayer menu's list of open rooms."; the metre "Room E9E4B322 (1/10) You are the host" |
| B's main menu | Continue, New Game, Load Game, Multiplayer, Settings, Credits, Quit: no Host Game, all on screen |
| B's Multiplayer menu | The new layout (Join, then "When you host (Host Multiplayer in the pause menu)" over the two toggles; the note naming the pause menu); A's room listed "(host: Player) 1/10" |
| B joins | In A's world; the metre "Room E9E4B322 (2/10) Host: Player"; A's `multiplayer_players` lists both (Player2 / Balbo Smallburrow) |
| B's pause menu while in the room | No Host Multiplayer; Save Game greyed (a client never saves) |
| A relaunched on Steam (`--multiplayer-transport Steam`), Host Multiplayer | `SteamService` room `E9E4B322` created; the same notice; the metre "Hosting Room E9E4B322 (1/10)" |
| A: Exit to Menu | The main menu without Host Game, Quit on screen (the README's new `main-menu.jpg`) |
| A's Multiplayer menu on Steam | "No public rooms on Steam right now"; **When I host, everyone goes to bed to end the day** flipped on and back off (the README's new `multiplayer-menu.jpg`) |
| Logs, both copies | No exception or error from the mod (only the harness's known "Start() can not take parameters") |

After the run `MultiplayerMenu.Close` lost its `keepList` parameter, which only Host Game's buttons passed (no change for Join or Back): built and deployed, not run again.

**Not covered:** the opening guard (seen in the next run, above); the harness's `save_load {host: true}`, now loading offline and then calling `multiplayer_host` (built, not run: this session kept the old bridge); Direct; a Steam client (one machine).

## 2026-12-09 — the Photon layer from the submodule, Photon

This mod's own `Photon/` and `PhotonServiceLayer/` removed; the build takes both from `UnityRealtimeNetworkService/` (at `f531c5c`). The submodule's copy was this mod's plus `cf4210c` (a room list closed and opened again at once kept) and, from this run, `f531c5c` (the list reads as still looked for while the old lobby is being left). The package now ships Photon's Unity build of `Photon3Unity3D.dll` (the one everything compiles against) instead of its netstandard2.0 build. Saves backed up first (`20261209-230146-photon-from-submodule`); nothing was written.

| Check | Seen |
|---|---|
| Build and deploy | `Photon.dll`, `Photon3Unity3D.dll` (232448 bytes, 4.1.8.14), `PhotonServiceLayer.dll` from the submodule's bins in the package and the game |
| A hosts (Continue, `multiplayer_host`) | Room `E9E4B322` created on Photon, every service synced |
| B's Multiplayer menu | Connected (USA, East, 217 ms); the public list shows A's room ("host: Player", 1/10, version 0.1.0); region pings for 17 regions, Chinese Mainland "not offered" |
| B closes the menu and opens it again at once (`cf4210c` only) | The list came back about a second later (before `cf4210c` it was lost), but for that second it said "No public rooms in USA, East right now" |
| The same with `f531c5c` | "Looking for rooms…" (`browsing` false while the lobby is left), then A's room |
| A quit and hosted again while B's list was open | The list updated by itself |
| B picks A's room in the list | Joined and synced in 12.9 s; A's hobbit in B's world; the metre "Ping 215 ms / Room E9E4B322 (2/10) / Host: Player" |
| A walks 2 s | B shows A's hobbit at A's new position; B 60 fps, no frame over 33 ms |

**Not covered:** the region picker's switch to another region, a password and a full room on the new build (the code is unchanged apart from the two fixes); Steam and Direct (no Photon code).

## 2026-12-09 — BUG-98: a long frame every second on a client away from the village's shops, Photon

Found in the user's own two-copy session (A hosting, B joined, Photon), which was still running: B had shown its own home from 22:41 to 22:46 and the user saw a lag spike every second while B walked there, not while it walked at the host's home. Measured in that session first (old build), then the fix deployed and both copies started again (A Continue and hosting, B joined with the Multiplayer button). Saves backed up first (`20261209-225449-bug98-npc-shop-lookup`); nothing was written, the folder matches the backup. The submodule at `cf4210c` (its Photon port and the relay's ping refresh) in this build.

| Check | Seen |
|---|---|
| B at the host's home, A beside it (old build) | `multiplayer_perf` 8 s: 52 fps, one 37 ms frame |
| B switched to its own home, A beside it, B idle and walking (old build) | No long frame but the switch's own (288 ms, 84 ms); A while B walked: none |
| A warped to the mill (the village loaded on A), B walking at its own home (old build) | **A 65-89 ms frame every 1.02 s** (10 in 10 s); the probe (`multiplayer_test_perf_probe`, scope mod) put 49-60 ms of each in `receive NpcState` |
| The same with B back at the host's home (old build) | The same spikes (65-83 ms every 1.0 s): the home B shows has nothing to do with it; where the host is does |
| What the host sent | `multiplayer_npcs` on A: Sandyman (and the village's other shopkeepers) at their counters with their shop (`GenericStoreSandyman`), which B had not loaded: `NpcShops.Find` ran `FindObjectsOfType<BuySellController>()` for each such packet, a villager being sent at least once a second |
| Fixed build, A at the mill, B walking at its own home | 59.4 fps for 12 s, one 38 ms frame with 0.6 ms in the mod; `receive NpcState` at most 0.1 ms |
| Fixed build, B at the mill too | 60 fps, 21 ms at most; 7 shopkeepers registered on B for the host as before (`shopkeepersFromDrivers` registered 7, `liveShops` 7, `liveCounters` 6), Sandyman's bell `TalkWithShopkeeper`, registered |

**Not covered:** a ring or a shop opened through a puppet with the new look-ups (the registration they feed is the same); Direct and Steam (not transport-specific); the relay's ping change from the submodule (Direct and Steam only), compiled here and not run.

## 2026-12-08 — the network metre hidden offline; the main menu's and the pause menu's added buttons in the game's intros, Photon

Saves backed up first and the folder put back at the end (the night's autosave removed, the autosave it rotated out restored: 31 files, identical to the backup). The intros filmed by polling TOTS_Control's `/screenshot` (about 50 frames a second) and read frame by frame.

| Check | Seen |
|---|---|
| The metre offline | Hidden (`hiddenBecause` "offline: in no room", nothing in the top-right corner) in the main menu, the Host Game menu, a world played alone and its day summary |
| The metre in a room | B (instance 2) hosted by the Host Game menu's Continue: "Ping 223 ms / Room E9E4B322 (1/10) / You are the host" (screenshot) |
| The metre after leaving | `multiplayer_leave`: hidden again at once, not reconnecting |
| The main menu's intro (B's start) | Continue, New Game, Load Game came in; Host Game began fading in at 2.93 s, Multiplayer by 3.0 s, then Settings and Credits; before, the two showed from the first frame |
| The pause menu's Host Multiplayer, first open | Before the fix: it came in at about 0.88 s, after Exit to Menu and with Exit (its intro ran at `Instantiate`, timed as the last button). Fixed (`LorebookHostButton.Create` plays it again once in its place) and A (instance 1) checked: Save Game, Host Multiplayer (0.63 s), Exit to Menu, Exit, in order |
| Logs | No exception from the mod on either copy; "[LorebookHostButton] Added Host Multiplayer to the pause menu's options" |
| The README's screenshots, retaken on Steam (`--multiplayer-transport Steam`) | No box in the top-right corner on the main menu, the Host Game and Multiplayer menus ("Over Steam: …", "No public rooms on Steam right now."), the pause menu's options page or the Mods tab |

**Not covered:** the metre on a client and while reconnecting ("Reconnecting…"); Steam and Direct (the metre does not depend on the transport). Instance 1 closed by itself during a night (the game's "Wants To Quit", a quit request: the window closed or `Application.Quit`), not from this mod's code as far as the log shows.

## 2026-12-01 — H-04: the harness from UNITY_BUILD_MCP's tots branch, two copies on Direct

TOTS_Control built from `UNITY_BUILD_MCP-tots` (on the shared core) deployed; every tool called through that branch's own bridge (`TOTS_McpBridge.dll` from the worktree, driven by JSON-RPC on its stdin). Saves backed up first (`20261201-215122-h04-tots-run`) and identical to it at the end (`save_backups {verify}`: 31 unchanged).

| Check | Seen |
|---|---|
| The bridge's tools | The same 149 names as TOTS_MCP's, then 150 with the core's `key_press` |
| `game_launch` both, `game_wait`, `mod_call multiplayer_host` on A, `multiplayer_join {room: 127.0.0.1}` on B | B synced, its remote hobbit A's |
| `key_press {key: Enter}` | Down from the next frame, `focused` true; the Multiplayer mod's chat field opened ("Type a message: Enter sends, Esc cancels", screenshot) |
| `read_log`, `screenshot`, `save_backup`, `save_backups`, `game_quit` | Answered as before; the plugin lists 169 routes with `/input/key`; the mod's 72 tools registered through the core's `ModTools` |

## 2026-12-01 — 6.9: a headless server and two clients on one machine, Direct

Saves backed up first (`20261201-211208-before-6_9-server`); every save written was discarded and the folder restored. Three copies: **S**, instance 3, the server, `-batchmode -nographics --multiplayer-transport Direct --multiplayer-server --multiplayer-owner b6d756… --multiplayer-admins a500… --multiplayer-save-minutes 3` (its own Player Id); **A**, instance 1, the world's owner (Player Id `b6d756…`, the save's host); **B**, instance 2, Balbo (`a500…`, the admin). A and B join by `127.0.0.1`.

| Check | Seen |
|---|---|
| S's start | No window, no GPU; skipped the studio screens, loaded the latest save ("the latest save (Continue)"), hosted `192.168.68.108:7777` by itself |
| The owner's state (step 5) | Before hosting: "'b6d756…''s own state moved into their record: 70 coins, Backpack 16, Wardrobe 139, … SeedBag 3, Recipes 3; the server's inventories and mailbox emptied". A joined: its own 70 coins and 16 items (`ownWasNew` false) |
| The server is not a player (step 2) | A's `remoteHobbits`: Player2 only; B's: Player only; B: "The host 'ce986…' is a server"; the night's count "0 of 2 in bed" |
| The clock (step 3) | Alone: S's role Host, the clock stopped. With clients: "running (Player is roaming)" |
| A gift and a forage | A gave B 2 Windfall Wood ("given after Server decided it"); B picked the lost package (granted by the area's authority): "Counter … +1 from Player2 … completed", "forced dialogue left to the player who did the step" (B, not S); B played it |
| The night (steps 1 and 3) | At midnight with nobody in bed: everyone passed out, 12 AM to 9 AM. Then at 8 PM: B in bed "Waiting for the others to go to bed (1 of 2 in bed)", A's bed started the night for both, 13th 8:20 PM to 14th 6:00 AM. S: 3 nights, `summaryPagesConfirmed` 3, the night's autosave |
| Timed saves (step 6) | Every 3 minutes ("Saving … (every 3 minute(s))"), 5 by then |
| Admin commands (step 6) | B `!status`: "[Server] Room …; 12th Summer 1390, 10:15 AM; 2 player(s): Player2, Player; last save …" in A's chat too; A `!save`: "only the server's admins can use !save"; B `!remove Player`: "Player is removed", A's removal prompt; B `!shutdown`: "Saving …(the shutdown)", "Saved; leaving the room and quitting", S gone in 10 s, B's host-left prompt |
| Restart | S again with `--multiplayer-save "MrPlayer Tunnelly 14th Summer 1390, 06_15 AM_1"` (its shutdown save): "already a server's world"; A and B rejoined as they left (B: the same 4 items, 50 coins, the same spot; A: 70 coins, 14 items after the gift) |
| Logs | No exception from the mod on any copy. S's first run: the game's own headless noise (9,043 lightmap blit errors, 1,029 keyboard-remap NullReferenceExceptions from on-screen prompts); a third start with both skipped: 2 blit errors, no NullReferenceException |

**Not covered:** gardening and decorating with a server; the pantry move in the last start was decided by B as the home's decider (A-18c's rule), the server's copy following later; a story part handed on when its player leaves (written); an owner playing a server's world alone again (written); Photon and Steam; a crash and restart by a script.

## 2026-12-01 — BUG-97 fixed (E-12.9): a newer or damaged players' block kept as read; 4.12's save compatibility again, Direct

Saves backed up first (`20261201-205129-before-bug97`); every save written was discarded and the folder restored (`save_discard_new`, quit, `save_restore`). The copies were made with the new test aid `multiplayer_test_save_tamper`. A hosts each with `save_load {host: true}` and saves with `multiplayer_test_save {allowHost: true}`; `multiplayer_save_compare` compares the result with the copy.

| Check | Seen |
|---|---|
| The newest save (block version 9, five records with homes) loaded offline and saved | Version 10; every record byte for byte the same as in version 9 (24 bytes more: the lengths) |
| Version 10 with record 2 (Balbo's) damaged, hosted | "The record of player 'a500…' (83869 bytes) could not be read … Kept as it was read"; the notice "One other player's things could not be read from this world's save. They are kept in the save as they are. If that player joins, they start afresh in this world." (screenshot); still hosting |
| Its save | All five records `equal` to the copy's, the damaged one included (written back after the others) |
| B (Balbo's user ID) joins that world on Direct | B's own read kept the same record (no notice on a client); "This player has no inventory in this world": a fresh start. The host's next save: "Wrote 6 player record(s) … 1 kept as read" |
| Version 11 (as a newer mod would write), hosted | "kept as it was read … block version 11, this build reads up to 10"; "Leaving room '192.168.68.108:7777' (the save's read)"; the metre "Offline: in no room"; the notice "This world's other players were saved by a newer version of the Multiplayer mod. … You can play this world on your own, but not host it until you update the mod." (screenshot); `multiplayer_host` 409 "this world cannot be hosted (BUG-97)" |
| Its save | The block `blockEqual` with the copy's, still version 11 |
| Version 9 with record 2 damaged, hosted | The whole block kept ("block version 9 could not be read: … PlayerManager version -1"), the room left, the notice "This world's other players could not be read from the save. … but not host it."; its save `blockEqual`, version 9 |
| 4.12, reduced (the test set `20261129-045310-4_12-test-saves`, mod on only): S6 (version 7), S5 version 5 and 6, the empty block, each loaded and saved | Each written as version 10; no record lost, every home and item the same, `itemsMissing` 0, `items.onlyInA` 0; version 5 and 6 upgraded as on 11-29 (the home setting added with the host's default); version 7's records differ only where a sub-structure inside the record writes its version 2 for 1 (from earlier work, not the block's layout); the empty block read as none, no exception |
| Logs | No exception from the mod but the logged one of the damaged block |

**Not covered:** the join refused while a whole block is kept (the host leaves the room at the read, before anyone can join); the pause menu's Host Multiplayer hidden (the same check as `multiplayer_host`, not looked at); 4.12's rounds with the mod removed and with `Active` off (the game writes the block back untouched there, unchanged by this fix); a version 10 save read by an older build (it drops the records, as before: documented); Photon and Steam.

## 2026-12-01 — E-15.1: the game without TOTS_Control's Run In Background; E-12.9 (BUG-97): a newer or damaged save block, Direct

Saves backed up first (`20261201-042549-before-edge-cases`) and restored at the end (`save_discard_new`, quit, `save_restore`: the folder identical to the backup, 31 files). TOTS_Control's configs put back byte for byte.

**E-15.1.** Both copies' `TOTS.Control.cfg` `Run In Background = false`, A hosting on Direct, B joined.

| Check | Seen |
|---|---|
| `multiplayer_status` `headless.runInBackground` on both | true: the game's own build setting keeps it running (no installed mod sets it; TOTS_Control only forces it on) |
| A's window minimised (`ShowWindow`), 60 s | A answered at 59 fps, its clock ran (10:45 to 11:40); B got the host's clock every 0.2-1.9 s and A's movement every 0.1-0.9 s, still in the room, no recovery |
| B's window minimised, 30 s | B at 60 fps, its clock in step with A's, its votes sent |

Not covered: a switch of focus to another window. The PC was locked (the foreground window was Windows' lock screen), so no window had focus and the games' `isFocused` stayed true; with `runInBackground` true Unity keeps updating either way, but the focus change itself was not seen. Photon and Steam not run.

**E-12.9.** Two copies of the newest autosave (five records with homes), made with a script: the block's version raised to 10, and the second record's first bytes overwritten. A hosts each with `save_load {host: true}` and saves with `multiplayer_test_save {allowHost: true}`.

| Check | Seen |
|---|---|
| The copies on disk (`multiplayer_save_contents`) | version 10: 5 records; damaged: 1 record, "a player record of PlayerManager version -1, which this mod cannot read" |
| Load the version 10 copy | "Unhandled NetworkPlayerSaveDataManager version 10" in the log; one record in memory (the host's), one home; nothing on screen |
| Its next save | One record; `multiplayer_save_compare`: the other four only in the copy. BUG-97 |
| Load the damaged copy | `InvalidDataException` and "Could not read the multiplayer save data. Carrying on with what was read."; one record in memory |
| Its next save | One record |

Not fixed: the fix changes how a save is read and written, so it waits for the user (`BUGS.md`, BUG-97, has the proposal).

## 2026-12-01 — E-11.1 (BUG-93), E-11.2 (BUG-94), E-2.5 and E-13.1 (BUG-95), E-1.16 (BUG-96): players who leave or drop at a bad moment, Direct, two copies on one machine

Saves backed up first (`20261201-042549-before-edge-cases`); nothing was saved in these runs (no night, no choice pressed on the prompts). A hosts its latest save (the 1st of Autumn, the main tale at "Find and ask Old Noakes about the missing Book of Rules", `Dlg_2F520AA1` active), B joins by `127.0.0.1:7777`. Two builds before the fixes, two with them (the E-11.1 fix needed a second build: with B gone the host was alone, so the "shared world" frame work skipped the take-over).

| Check | Before | After |
|---|---|---|
| E-11.1: B holds world action answers 13 s, asks the host to complete Old Noakes' prompt (`multiplayer_test_quest {op: complete, pin: 0}`), leaves 2 s later | The host: "Dlg_3890147A: forced dialogue left to the player who did the step", then nothing: no dialogue on the host in 40 s, the pond step active with nobody to play it. BUG-93 | "the player who did the step (actor 2) left before it; the host takes it over" 1.4 s after the leave; Old Noakes' "Catch three fish..." open on the host; played out |
| E-11.2: B rejoins, holds answers 13 s, completes the pond step, leaves 2 s later, rejoins | The host passed on three rewards for actor 3 (`Reward_MTV_Completion_Fishing_Recipe`, `_Deco`, the rod's); at the rejoin B had no rod, 3 recipes, `rewardsGivenHere` 0. BUG-94 | The three owed (`rewardsOwed`), sent again once B was back (`rewardsResent` 6: the first resend fell in B's join), given once ("from the story given here"), the Beginner Rod in B's tools and its record, 4 recipes, `rewardsAcknowledged` 3, `rewardsGivenTwiceSkipped` 0 |
| E-2.5 and E-13.1: B, showing and deciding its own home, gains a Carrot (`debug_give`), puts a Rhubarb into its own pantry (`multiplayer_test_storage_move`) and quits to the main menu at once (`/saves/load`, the Lorebook's quit) | The host's record of B: no Carrot, Rhubarb 2 (its last message 67 s old); its copy of B's home: Pantry 8. B's log: the move done there as decider, then "quitting the game so leave the room". BUG-95 | "Clean quit (BUG-95): quit to the main menu after 0.65 s: inventory sent; sent the host a snapshot of your home ... Pantry 9"; the host's record: Carrot 1, Rhubarb 1; its copy: Pantry 9; B rejoined with both |
| E-1.16: B holds every `SnapshotChunk` it receives 400 s (`multiplayer_test_delay {codes}`), then `multiplayer_test_drop {seconds: 5}` | Rejoined, `WaitingForSnapshot` at 222 s, still in the room, the banner gone at about 150 s, nothing said. BUG-96 | "the host's world did not start to arrive within 120 s of asking for it": out of the room at about 140 s from the drop, the prompt "Could not reconnect to the host." with its three choices on screen (screenshot) |
| Logs | No exception on either game | No exception |

**Not covered:** E-11.1's other player parts (a teleport, a cost, a cutscene component) and a third player taking over; E-11.2 after the host restarted (owed rewards are kept in memory only, by design for now) and a drop (the same path as the leave); E-2.5 with **Exit** (the same prefix), with owned areas (the host loaded every area: no client-owned area), and a drop (E-2.6, still a gap); E-1.16 on Photon or Steam, and a first piece that comes after the 120 s.

## 2026-12-01 — E-9.2 (BUG-90), E-1.3 (BUG-91), E-9.4 (BUG-92): a resync in the night, a save during a join, a bed under "everyone to bed", Direct, two copies on one machine

The saves were backed up first (`20261201-042549-before-edge-cases`); the host's nights wrote autosaves, discarded at the end. A hosts its latest save on Direct, B joins by `127.0.0.1:7777`. Three builds: the first as before, the second with BUG-90's fix and E-1.3's test aid, the third with BUG-91's and BUG-92's fixes.

| Check | Seen |
|---|---|
| E-9.2, first build: A sleeps (21:00); B, in its night's `NightCutScene`, resyncs (`multiplayer_test_resync {mode: now}`) | B back in 15 s on the new day (12th, 06:09) with `clock.running` false and `night.current` true (night 1, `startedHere`): its clock stood still and moved only by the host's corrections (18 in 20 s, one jump), the host's running. BUG-90 |
| E-9.2, second build: the same | B back on the 13th at 06:04, `clock.running` true, "The world night 1 began in is gone (no world loaded): night 1 is over here", `nightsDroppedWithWorld` 1. The next night (A to bed at 21:00) reached B and both woke on the 14th at 06:00 with their clocks running |
| E-1.3, second build: A arms a save in the next join snapshot (`multiplayer_test_save {duringJoinSnapshot, type: auto}`, new), B joins | "asked for inside a join snapshot (manager idle: False): SaveGame answered no file"; `written` 0, the save folder unchanged (29 files). BUG-91 |
| E-1.3, third build: the same | "held, written as soon as the snapshot is done"; 0.6 s later "The held Automatic save ... is being written"; its collection waited the full 5.5 s for B (still joining, E-12.3) and wrote 5 records; the new autosave in the folder |
| E-9.4, second build: A's Everyone Goes To Bed on, B in a dialogue (Rosie Cotton), A to bed at 23:40 | A waiting in bed from 23:50; the clock stopped there for over a minute: "every player is busy (host: TransitionConfirmation, Player2: ModalUI)", no night. BUG-92 |
| E-9.4, third build: the same | "the host waits in bed (the clock runs on to midnight)"; the night at 00:00 (`the shared night (midnight)`), A woke at 9:00 on the 1st of Autumn; B stayed in its dialogue with the night waiting, went into it (NightCutScene) as its dialogue ended, and woke on the same morning; both clocks ran on after the season's tutorial |
| Logs | No exception on either game in any build |

**Not covered:** E-9.2 by a drop and rejoin (the same reload path as the resync, not run), and a host that leaves during a client's night (E-3.8, unchanged: the world stays, so its night goes on); E-1.3 with the Lorebook's own save button (the aid asks through the same `SaveGame`); E-9.4 with a client waiting in bed and the host in a menu (the client's vote path), and a player away from the keyboard (roaming runs the clock anyway).

## 2026-12-01 — E-6.2 (BUG-89): answers after the 10 s timeout, with the new delay aid, Direct, two copies on one machine

The saves were backed up first (`20261201-042549-before-edge-cases`); nothing was saved during the run (the folder matched the backup after it). A hosts its latest save on Direct (clock set to 9 AM), its home open to everyone (`multiplayer_test_home {access: everyone}`); B joins by `127.0.0.1:7777` and shows the host's home (`{to: own}`: B's own home is decided by B, so its store moves never reach the host). On B, `multiplayer_test_delay {seconds: 13}` holds every world action message it receives 13 s (the aid is new: `systems/13-control-tools.md`), then B acts and the aid is switched off.

| Check | Before the fix | After the fix |
|---|---|---|
| The aid | Every world action result held 13.0 s and handled in order; no resync. The 10 s request timeout reached for the first time in a run (E-6.1: the failed sound only) | as before |
| Take-out (a Brown Onion, pantry to backpack) | Out of the pantry on both games, in no inventory on B (`item_ids`: places null); the host's record had it until B's next inventory message, then not: lost | In B's backpack; pantry 1 on both; the host's record the same |
| Put-in (B's Milk into the pantry) | In the host's pantry and still in B's backpack; B's pantry without it | In the pantry on both, not in B's backpack or its record |
| Forage pick (Pepperwort, World_2_1) | The plant gone on both, nothing given | Pepperwort in B's backpack and record; the plant gone |
| Garden harvest (the host's ripe tomato) | Harvested on both (back to growing), nothing given | Two tomatoes in B's backpack and record |
| Decorate take (a side table from storage) | The host: in B's hand, out of storage; B: in its storage, nothing in hand | In B's hand on both. B leaving decorate mode before the answer: handed back, in storage on both, no hand |
| Villager talk (Rosie Cotton) | Held by B on both games for 53 s and counting, frozen, driven by neither | The talk ended at the late answer: Rosie free, the host driving her, no dialogue on B |
| Logs | No exception on either game | No exception |

**Not covered:** planting (E-7.17), watering, decorate place and stash, styling, fishing claims, unlocks and the other kinds without a late share (they log `no late share here`); gifts, purchases, cooking and meals' own late paths (not run here); a Photon or Steam run. Side notes from the held answers: a home's snapshot answered late logs "The host did not keep the snapshot … no answer within 10 s" although the host did keep it, and fishing state requests timed out without harm; the hand-back's stash was itself answered late (the aid still on) and settled once its result came.

## 2026-11-30 — BUG-87: the map after a refused decorate mode, Direct, two copies on one machine

The saves were backed up first (`20261130-151454-before-bug87`); the host saved nothing. A hosts its latest save; B joins and chooses the host's home at the People tab (`multiplayer_test_home {choose: own}`); the host's home is "only the owner". B holds Select with `decorate_enter` (the virtual gamepad, 2.3 s).

| Step | Seen |
|---|---|
| The build before the fix, with a trace on `StartOpeningMap` and `InteractionGameState.OpenMap` | The toast "Only MrPlayer Tunnelly may change this home…", one refusal, then "StartOpeningMap let through, 1.83 s after a refused decorate mode" and the map open (screenshot): the game's long press had reset the action at 0.5 s, the guard read the action as up, and the release was taken for a tap |
| The fix (`HomeRules.SelectHeld` reads the button itself) | The same hold: the toast, decorate mode shut, "The map kept shut: the release of a press whose decorate mode was refused 1.79 s ago", no map (screenshot) |
| A plain tap of Select (0.15 s) afterwards | The map opened, as it should |
| Logs | No exception on either game |

Earlier in the run, with B living in the host's home (no home of its own) and then the host's home open to everyone, decorate mode opened for B as it should.

## 2026-11-30 — 5.11: joining through Steam friends, Steam, two copies on one machine (one Steam account)

The saves were backed up first (`20261130-145304-before-steam-friends`). Both copies started with `--multiplayer-transport Steam` from the harness (Steam's launch environment, not the Steam client), so both are the same Steam user and Steam's overlay is off in both.

| Step | Seen |
|---|---|
| A loads its save and hosts on Steam (`multiplayer_host`) | Room `E9E4B322`, lobby 109775241733330659; the log "Friends can join through Steam (rich presence connect to lobby …)"; `multiplayer_friends`: `presenceConnect` "+connect_lobby 109775241733330659", `canInvite` true |
| A's pause menu, Players tab | **Invite Steam friends** under the two cards (screenshot), on the page |
| Pressing it | "the overlay is off": Steam's dialog cannot open in a copy started outside the Steam client; the room card says so and that friends can join from the friends list (screenshot). Not seen: the dialog itself |
| B starts on Steam and stays at the main menu; a friend's request for A's lobby, as an invite (`request`, `allowOwn`) | Steam answered the lobby's data at once from outside the `Invisible` lobby (no need to enter it): "The friend's room is 'E9E4B322'". The Multiplayer menu opened with the room filled in, joined by the lobby ("Joining a friend's room: E9E4B322 (lobby …)", no search), and Steam's own refusal showed on the status line: "Room 'E9E4B322' is hosted by this Steam account. A second player needs their own Steam account." (screenshot), as one account must |
| B loads its own save offline (Continue); the request again, as a Join Game | Once B was free the game's popup asked "A friend invited you to their world. Save this world and join them?" with **Save and join** and **Not now** (screenshot) |
| Save and join | B saved with the game's manual save (a new file, "… 08_15 AM_1"), went back to the main menu, opened the Multiplayer menu and joined the friend's lobby by itself; refused as above |
| A leaves the room | The rich presence cleared: `presenceConnect` null, `canInvite` false |
| Logs | No exception on either game |

**Not seen:** a second Steam account (an invite in Steam's chat, Join Game in the friends list, the game started by Steam with `+connect_lobby`, a join that gets in), Steam's overlay invite dialog, Leave and join (a client of another room), a password asked after a friend's join, a Steam Deck.

## 2026-11-30 — BUG-88: a meal another player planned, missing after a join or a load, Direct, two copies on one machine

The saves were backed up first (`20261130-034352-before-bug88`) and restored afterwards.

| Step | Seen |
|---|---|
| **The game alone** (the multiplayer off, `Multiplayer` / `Active`, so no patch; UnofficialPatch without a fix): a meal planned at the letter desk (`shared_meal_invite`: Home, Nora and Fosco Burrows), saved and that save loaded | The meal queued after the load: the desk's guest list had given the guests' craving knowledge an entry each, so the game's read did not throw. Not the game's defect in play |
| **The build before the fix**: A hosts, B joins, B plans (`test_meal_invite {plan}`: the host queues it from B's invitation, without the desk), B leaves and joins again from inside its world | Before the rejoin both games had the meal; after it the host had it and B had none (BUG-88 reproduced) |
| **The fix** (`SharedMealSync.NoteGuestsKnowledge`), the same steps | After B's rejoin both games had the same meal (same UUID and guests); no exception in B's log |
| **The host saves and loads that save** (B gone) | The meal queued after the load |

## 2026-11-30 — the shared network code as a submodule: host and join, Direct, two copies on one machine

The first build with `RealtimeService`, `HostRelayLayer`, `DirectServiceLayer` and the framework's game-free files compiled from the `UnityRealtimeNetworkService` submodule (commit `9ebbe1a`; build `fd43624b`). The code is the same, moved; this run checks that nothing was lost in the move. The host A (instance 1, the test save) and B (instance 2), both started with `--multiplayer-transport Direct`. The saves were backed up first (`20261130-033432-submodule-merge-check`); no save was written.

| Step | Seen |
|---|---|
| **A loads its save and hosts** (`multiplayer_host`) | Room `192.168.68.108:7777`, A the host, every service synced |
| **B joins from the main menu** (`multiplayer_join {room: "127.0.0.1:7777"}`) | Joined, the host's world loaded, `Synced` 46.7 s after the join, 51 parked packets replayed, no service left unsynced; both games list both players and show the other's hobbit |
| **The clock and the areas** | B follows A's clock (role `Client`, the same date, a minute apart); both games have the same version of the host's area table (3, then 4) |
| **World actions as B's world loads** | B asked 5 and was granted 5; A decided 5 and announced 64 |
| **Chat both ways** | Both games: the same two messages in the same order, under the hobbits' names |
| **A walks 14 m** | B's copy of A's hobbit at A's place (2.77, 9.46, -60.88), 45 movement packets, none late |
| **B leaves** | A: one player, no remote hobbit; B: in no room |
| **The logs** | No exception from the mod on either game (only the harness's known `Start() can not take parameters`) |

**Not seen on this build:** Photon and Steam (their layers stayed in this repository, unchanged, and use the moved `RealtimeService` contracts), a drop and a recovery, a third player.

## 2026-11-30 — A-20: inviting players to a shared meal, Direct, two copies on one machine

Build of A-20 (`MealInvites.cs`, `MealInvitePages.cs`, `Patches/MealInvites_Patches.cs`, `MealAction` format 3, the mod's save block version 9). The host A (instance 1, the test save; MrPlayer Tunnelly) and B (instance 2, Balbo Smallburrow); three game starts each, the last on the build that was committed (the first two lacked the fixes below). The saves were backed up first (`20261130-015310-before-a20`) and restored afterwards.

| Step | Seen |
|---|---|
| **A plans at the letter desk** (the game's own screens, `shared_meal_invite`: Home, Lily Cotton and Fosco Burrows) with B here (invited by default) | Both games: the meal and "MrPlayer Tunnelly invited Balbo Smallburrow"; the host wrote the invitation into B's record and told B's game, which queued it in B's letterbox |
| **The meal's day** (A's night) | B's game: the invitation delivered, and the reminder toast "MrPlayer Tunnelly invited you to a shared meal here today. Be by the table when it begins." (screenshot) |
| **B reads it** | The game's letter screen with the words, the planner's name below; this mod's panel at the bottom "Will you come to MrPlayer Tunnelly's shared meal at Home?" with I'll come and I can't come (screenshot) |
| **B: I'll come** | On A 0.25 s later, with the toast "Balbo Smallburrow will come to your shared meal at Home." on A; both games: Balbo `Coming` |
| **A runs the meal, B beside the table** | A's Eat: "1 other player(s) at the table (Player2 beside it)"; B's game: "At Player's table (invited): beside it (no free chair)"; the guests' friendship once, on both games (the Home seats exactly two guests at a three-chair table) |
| **The save, a restart of both and B's rejoin** (the 6:00 AM autosave of the meal's day, written on the first build, read on the third) | Both games: the meal's invitations as saved (Balbo not answered yet); B reminded as it joined that day (`MealInvites.Tick`); B's letter in B's record |
| **Inviting a player who is away** (B left; A, alone in its room, planned with B chosen) | The invitation into B's record ("They are away: it waits for their next join"); the host's morning delivered it there (A-18a's delivery); B rejoined and found it in its letterbox, worded "Home (MrPlayer Tunnelly's home) on 13th Summer. Farmer Cotton and Nora Burrows will be there too." |
| **B: I can't come** (a real click on the panel) | A's toast "Balbo Smallburrow cannot come to your shared meal at Home."; both games `NotComing`; the panel says "You said you cannot come. MrPlayer Tunnelly knows."; B's older invitation (a meal no longer planned) opens no panel |
| **B plans at the desk, choosing players** (a client planner): the confirmation page's new button, the players page (screenshots), Elgantine Greenhand (away) added, Send Invites | The page listed the world's four other players, here now or away, the host invited by default; on the host: Elgantine's invitation into her record (away), A's own queued in A's letterbox; both games the same invitations |
| **A's morning: A reads B's invitation, I'll come** | B's toast (the client planner's) "MrPlayer Tunnelly (b6d7) will come to your shared meal at Home."; A had its reminder |

**Found and fixed during the run:**
- The mod's save block's reader refused version 9 ("Unhandled NetworkPlayerSaveDataManager version 9") and so read no records at all on the second start: the host had no records for that session (B came back as new to the world, with the joiner's wardrobe). Fixed (the reader takes version 9) before anything was saved; the third start read the first start's autosave with every record and the invitations.
- The letter named the villagers by their editor IDs, called the host's home "your home" in a letter to B, carried the players page's "(b6d7)" tag into the name, and wrote "01st"; the answer panel covered the mailbox's Archive hint; the desk button covered the guests' portraits. All fixed; the last three seen fixed, the rest in letters written after the fix.

**Found (BUG-88, first taken for the game's own; this mod's, fixed the same day, see above):** a planned meal saved while the player's knowledge of the guests' cravings is empty (no reply letter read since the last meal) does not load: the game's read throws (`SharedMealNPCKnowledge`'s constructor turns a list the save reads back as null into a dictionary) and drops the meal, silently. A joiner on such a day had no meal while the host had one (seen twice, from the main menu and from inside a world); once the host had read one reply letter, B's next join had the meal.

**Not seen:** an invited player seated in a chair (the test save's Home seats exactly two guests), Steam's keyboard or a gamepad on the new pages, a third player, Steam play.

## 2026-11-29 — A-19: letters players write to each other, Direct, two copies on one machine

Build of A-19 (`PlayerLetters.cs`, `LetterWritingPage.cs`, `Patches/PlayerLetters_Patches.cs`). The host (instance 1, the test save; its hobbit MrPlayer Tunnelly) and Balbo (instance 2). The world keeps three old records with repeated names (an Elgantine Greenhand and two more MrPlayer Tunnellys). The saves were restored afterwards.

| Step | Seen |
|---|---|
| A letter's items borrow a reward entry | `Reward_BSD_Completion_MealLocation` (no points, coins, club XP, unlocks or choice) on both games |
| Balbo writes to the record named Elgantine Greenhand (`test_letter`, two quality-3 carrots and a rhubarb) | It was an away player's record, not the host: into that record's mail, "They are away: it waits for their next join"; Balbo's three items gone from his backpack |
| Balbo writes to the host (a carrot), the host to Balbo (two mushrooms) | The host's letter queued in the host's own mailbox; Balbo's put into Balbo's queue from the host's result, the host's record of Balbo holding it, the ledger cleared by Balbo's next inventory message |
| A night on the host | Both letters delivered; the away record's letter delivered too (Active, unread) |
| The host opens its mailbox | The letter on the game's letter screen as typed: `[Not a token] <b>not bold</b>` shown literally, "Balbo Smallburrow" as the signature, Sent: Day 10 of Summer, the carrot to redeem; the list row with the game's gift mark |
| Claims on both games | The host: a quality-3 carrot into its backpack ("Hearty Vegetables Discovered" at the next day's summary); Balbo: both mushrooms. No quest moved. Balbo's record on the host: read, claimed |
| The sender's portrait in the mailbox list | Tried three of the game's sprites: `General_Hobbit` a white square, `MapIcon_PlayerMarker` the map's red arrow, `Painting_Large_Hobbit_Portrait01_AutoIcon` a small round hobbit portrait (kept) |
| Balbo leaves; the host writes to him (the carrot back); a night (the host's autosave); both quit and start again; the host hosts; Balbo joins | The letter in Balbo's mailbox, unread, its quality-3 carrot waiting; claimed into his backpack |
| Names | A record's name can be an old one (the host's own record named its hobbit in an earlier world); a player here is named by their hobbit's look, repeated names told apart by the start of the user ID, "here now" or "away" on the page. Fixed: a name wrapped twice for TextMesh Pro showed `<noparse>` in the title |
| The letter desk on Balbo's game | Plan a Shared Meal, Read Letters and **Write a letter** (a copy of Read Letters); the page over the desk: To (each press the next player), the sheet, Add items from your backpack, Send, Cancel |
| Writing (`test_chat_keys`) | Typed text, Enter for a new line, four Backspaces, more text; holding W did not move the hobbit; Esc stopped the writing and kept the draft ("Dear host,\nWriting at the desk. Typo now fixed!\nBalbo"). Steam's keyboard was wanted (gamepad mode) but not shown off a Deck, so the keyboard typed |
| Add items | The backpack's kinds of item with quality; a press "sending 1"; Done back to the letter, "Sending: 1 Rhubarb" |
| Send | The page closed back to the desk; the letter in the host's queue with its rhubarb; "Letter" toast once the desk closed |
| Esc on the open page, Esc again | The page closed and the desk stayed; then the desk closed |
| The host's save loaded with the multiplayer off (`Active = false`) | The player letter in the mailbox with its words, its rhubarb claimed with the game's claim and its gained-item note |
| Logs | No exception from the mod. The harness's mail tools report a `NullReferenceException` in `MailListUIItem.UpdateMailStateIndicators` for every letter, the game's own too (its own call on the list's empty row) |

Not seen: a letter refused by the host (to a player it does not know: the sender gets its items back); a letter while the host gets no answer; Steam's on-screen keyboard; a third player; Steam.

## 2026-11-29 — 60 s for a dropped player, and the save prompt's three choices, Direct and Photon, two copies on one machine

Build of the user's change the same day: a dropped player waited for 60 s on every transport (`Plugin.cs` TTLs, `PhotonService.cs`), the client's prompt with three choices that each save first, the host's Save (`SessionNotice.cs`). The host (instance 1, the test save) and Balbo (instance 2). The saves were restored afterwards (the test's saves discarded first).

| Step | Seen |
|---|---|
| Direct: the host leaves its room | Balbo: "The host has left. Your copy of the world is saved as one of your own saves first." with Save and play offline (selected), Save and quit to menu, Save and exit game, in the game's popup; the third, a copy of the first button, first showed at half size (its intro animation left half done): fixed, all three the same size |
| Save and play offline | "saved as \"Balbo Smallburrow 10th Summer 1390, 09_15 AM\"" (24 → 25 saves); Balbo still in the world, free to move, offline |
| Photon: the host drops for 15 s (`multiplayer_test_drop`) | Balbo: "The host Player dropped: this player leaves the room and tries to rejoin it for up to 60 s"; its first rejoin refused ("[-40] The host is not in the room (it may be reconnecting)": joined as the master, left quietly); the host's recovery rejoined its kept room as the host; Balbo's second try rejoined, loaded the host's world and synced, within about 25 s. The first build let the client's rejoin run before it had left (Photon answered "already in the room") and then took its own leave for the host leaving: fixed by leaving first and reporting the drop from `OnLeftRoom` |
| Photon: the host drops for 90 s | Both recoveries gave up after 60 s. Balbo: "Could not reconnect to the host." with the three choices; Save and quit to menu saved ("… 02_15 PM") and went to the main menu. The host: "Could not reconnect. The other players can no longer reach your world." with Save (it waited behind the earlier "Reconnected. Your room is open again." until that was closed); Save saved ("MrPlayer Tunnelly … 01_15 PM") and the host played on offline |
| Photon: rejoin; the host leaves; Save and exit game | Saved ("… 02_00 PM"), then Balbo's game closed |
| Photon: the empty room kept 1 s instead (to let a host re-host under the same name at once) | A 15 s host drop then lost the room ("Game does not exist" for Balbo): Photon removes a room with only inactive players after its empty-room time. Back to 60 s, with a host's create taking over a leftover room of its name when nobody is active in it: a leave and a re-host straight after worked ("Room E9E4B322 still exists (left over from an earlier session): hosting it if nobody is in it"), and the 15 s host drop came back again |
| Photon: Balbo drops for 10 s | The host had 1 player at once (Balbo gone for the game); Balbo rejoined its kept actor ("Rejoining room"), loaded the host's world and synced |
| Logs | No exception from the mod on either game |

Not seen: Steam; the leftover room refused because someone is active in it; the prompt for a resync that failed or a removal (the same prompt); a host on Direct, which never notices its own drop (its clients time out on it).

## 2026-11-29 — 4.4 case 5: the host leaving asks to save, Direct, two copies on one machine

Build of the host-left prompt (`SessionNotice.cs`; the user's decision the same day: no host migration on any transport, the save prompt everywhere). Direct, one machine: the host (instance 1, the test save) and Balbo (instance 2). The saves were restored afterwards (the test's save discarded first).

| Step | Seen |
|---|---|
| Balbo joined; the host leaves its room (`multiplayer_leave`) | Within the second on Balbo's game: "The host has left. Save your copy of the world before returning to the main menu?" in the game's own popup (its DLC popup: Save on its Resume button, selected with A; Don't save on its Quit button) |
| Balbo presses Save (`ui_click`) | "saved as \"Balbo Smallburrow 10th Summer 1390, 09_45 AM\"" (a new save: 24 saves → 25, a Manual save named after his hobbit), then the main menu |
| Rejoin; the host leaves again; Balbo presses Don't save | Straight to the main menu; no new save (still 25) |
| Rejoin; the host quits the game (`game_quit`) | The same prompt on Balbo's game; answered with the test aid (`multiplayer_test_notice {action: dontSave}`): the main menu |
| The host's own leaves and quit | No notice on the host |
| Logs | No exception from the mod on either game |

Not seen: Photon and Steam (the prompt follows the same `RoomEndedByHost` as 4.3a's message, seen on Photon before); a recovery that finds the room gone (case 3) since the change; the prompt waiting while the player is busy (a dialogue, a cutscene, the night).

## 2026-11-29 — A-18e: each home's eggs, Direct, two copies on one machine

Build of A-18e's eggs (`HomeEggs.cs`, `ForageRefresh.cs` format 2, `Patches/ItemSpawner_Patches.cs`, `Patches/ForageableItem_Patches.cs`, `HomeLayer.cs`, `HomeRecord` layout 2; `systems/22-homes.md` section 13). Direct, one machine: the host (instance 1, the test save) and Balbo (instance 2, his own home). The test save had no chicken: the four chicken unlocks were given with `debug_unlock` and the troughs fed with `debug_give` (oats into `ChickenTrough`). The saves were restored afterwards.

| Step | Seen |
|---|---|
| The coop | Four egg spawners, static items 78, 87, 88 and 89 of `World_3_2` at (2.5, -58.6), each refreshing every day |
| Balbo joins and shows his home (no eggs kept yet) | "4 egg spawner(s) now your home's (none kept yet: fresh)"; named his home's decider, his game refreshed them at once (his trough empty: no egg) and announced the four refreshes with his home; his snapshot to the host "4 egg spawner(s) with 0 egg(s)" |
| Balbo's trough 3 oats, the host's 2; the host's debug night | The host's home: 2 eggs (spawners 89 and 78); Balbo's home: 3 eggs, in his ID range; each game saw only its own home's |
| The host shows Balbo's home | "taken over from actor 2 … 4 egg spawner(s) with 3 egg(s)"; the host saw his 3 eggs, its own kept aside as the base (2 eggs) |
| Balbo picks one of his eggs there | Asked and granted: "ForagePick of item 4294968543 in World_3_2 (Balbo's home) … done here as the area's authority"; 2 left on both games |
| The host picks one at Balbo's home | Refused on its own game with the toast "Only Balbo Smallburrow may change this home. They can let others at the letterbox, on its People page." |
| The host saves while showing Balbo's home | 12 base writes (3 behaviours × 4 spawners); loaded offline afterwards: the coop held the host's own eggs 4099 and 4101 (spawners 89 and 78), none of Balbo's |
| The host back at its own home | Its 2 eggs back (4099, 4101); Balbo's record "4 egg spawner(s) with 2 egg(s)" |
| Both coops emptied; the host's trough 2 oats, Balbo's 1; the host at Balbo's home for a debug night | Balbo's home: 1 egg, laid by the host (its decider then) from Balbo's oat, which went from Balbo's trough on his game too; `World_3_2`'s forage fingerprint `3d3592851eb0` on both games; the host's own coop laid nothing |
| The host back at its own home | "Eggs of your home: … refreshed (shown)": its 2 oats laid as 2 eggs at once (the catch-up) |
| Checkpoint save; restart of both games; the host hosts, Balbo rejoins | The host's home: 2 eggs; Balbo's home (from his record): 1 egg |
| Logs | No exception from this change. The game's own BUG-67 (`Multiple detector entries attempted`, twice, walking into the house after a switch). Balbo's join made while his game was still starting logged a `NullReferenceException` in the join's wait (`WaitForHostWorld`: no `SaveGameManager` yet; the join went ahead): guarded since |

Not seen: a client deciding the host's own home through a night, the coop's tile unloading and loading under another home. **Seen once, not followed up:** an autosave written at the end of an offline night (the previous build, chickens just unlocked) had the trough's feed eaten but no egg in the coop when loaded; a later checkpoint kept its eggs. Not looked into; if it is the game's own, it belongs in UnofficialPatch.

## 2026-11-29 — A-18e: beds, kitchens and shared meals per home, Direct, two copies on one machine

Build of A-18e's first slice (`HomeBeds.cs`, `SharedMealHome.cs`, `ClockService.Night.cs`, `CookingActions.cs`, `SharedMealActions.cs`, save block version 8; `systems/22-homes.md` section 13). Direct, one machine: the host (instance 1, the test save, showing its own home) and Balbo (instance 2, showing his own home, its decider). Two game starts each (the second after choosing the bed nearest the player). The saves were restored afterwards.

| Step | Seen |
|---|---|
| Both homes' starting bed | At the same place, (2.69, -61.76), locked by its quest (cannot be moved); so Balbo was given a second bed (test aid) and placed it in his garden at (7.40, -61.50) |
| The host goes to bed (G-23) | The host's plan gave Balbo the spot (2.50, -61.11) beside the host's bed; Balbo's game: "This game shows your home, not the host's: sleeping beside a bed of your home at (7.40, 9.52, -61.50) (2 bed(s) there), spot 1 of 1"; warped to (7.90, -62.43) and woke there on the host's morning |
| Both press the kitchen's Use at the same moment (`test_cook`) | The host cooked at "the kitchen of the host's home", Balbo was granted "the kitchen of Balbo Smallburrow's home" 0.15 s later |
| Each cooks porridge with oats from their own pantry | Balbo's game took the oats and stored the meal "done here as your home's decider"; his snapshots to the host: Pantry 8 → 7 → 8; the host's pantry took its own |
| Balbo plans a shared meal at the Home venue | Every game: "Meal 5def92c6 takes place in Balbo Smallburrow's home"; the venue recognised as at the home |
| The meal's day: the host rings the bell in its own home | Refused with the toast "This meal is at Balbo Smallburrow's home. Choose that home at the letterbox, on its People page, to go to it." |
| Balbo rings it | Granted; on the host the two guests hidden (`guestsHidden`: Lily, Young Tom) |
| The host shows Balbo's home; Balbo sets the table and starts eating | The host showed the table, ate Balbo's pantry dish on its copy (it now decided that home), sat beside the table, and saw the friendship added once by Balbo's game |
| Balbo plans another meal; the host saves; restart and load offline | "Meal 037b4015 takes place in Balbo Smallburrow's home" read back from the save |
| Logs | No exception from the mod on either game |

Not seen: the late bed (a player far from the house when the night starts: the homestead tiles stayed loaded from every place the test could warp to), several clients sharing one bed, a meal whose runner does not decide its home. The eggs are not done.

## 2026-11-29 — 4.12: save compatibility, multiplayer and single-player saves with the mod removed, off and on

Build of A-18d with `multiplayer_save_compare` (`ControlTools.SaveCompare.cs`). Instance 1 (and instance 2 for the multiplayer saves and the rejoin), Direct. The test set is kept as the save backup `20261129-045310-4_12-test-saves`; the save folder was restored afterwards, and the host's config put back. Steps: `TESTING.md`, Save compatibility.

**The saves:** S1 a single-player save the mod never touched; S2 S1 saved with the mod on offline; S3 a multiplayer save (block version 7: five records, homes made and brought, each home's setting); S4 the same while the host showed Balbo's home and Balbo decided the host's, after moving a table there; S5 older blocks (version 5, version 6, and a March prototype save with an empty block); S6 Balbo's own save written offline after the host left. Each was loaded and saved at once in each round, and S3 also played through a night (its autosave).

| Round | What was compared | Seen |
|---|---|---|
| Mod on, offline: S1 saved | S1 → S2 | Loaded; the mod's block added (version 7, no record, the host's home "only the owner"); no item lost; the game's own blocks changed as after any load and save |
| **Mod removed** (folder out of `plugins`) | Each save → its resave | Every save loaded to a player who could move, no exception. **This mod's block byte for byte the same** in S2, S3, S4, S5 (versions 5 and 6), S6; every record equal (5 of 5); no item missing from any record; no item lost (S3's night: 242 new items from the shops' restock, 0 gone). S4 showed the host's home with Balbo's table where he moved it. The only other differences: the game's own blocks a load and a save change (S1 resaved without the mod is the same) |
| **Multiplayer off** (`Active = false`) | Each save → its resave | The same as with the mod removed, cell for cell (S3's night: 238 new items, 0 gone) |
| **Mod on again**, loading the mod-removed results | Original → result | Records equal 5 of 5 (S3 after its night, S4, S6), no item missing or lost; S4's host's home `13c0db52741f`, as Balbo left it. Versions 5 and 6 upgraded to 7: every field of every record the same (`multiplayer_save_contents`), the home setting added (the host's default, "only the owner") for the records with a home |
| Mod on, hosted: S3 after the night without the mod; Balbo joins | His game | His own home shown (`b5137aa2bf8f`, as when saved), coins 50, backpack (milk, oats, rhubarb), seed bag, every home's setting |
| Logs | Every round | No exception from the mod. The game's own: footstep particles not found (3), seen before |

**Found, the game's own and harmless:** after a multiplayer save has been loaded, the game (with the mod removed or off) writes an empty multiplayer block into the next save that had none (S1's resave; the March prototype save already had one). `SaveGameManager` keeps an entry for every save system it has seen in the session. With the mod, an empty block reads as no block ("ReadEmptySaveGame"), and the next save writes a proper one (seen with S1's resave and the prototype save).

**Nothing failed.** Not covered: a client's own offline save hosted by that client with the original host joining (4.11's other way round), a save written on Steam, a save of another game build.

## 2026-11-29 — A-18d: who may change a home, and the host's home decided as any other, Direct, two and three copies on one machine

Build of A-18d (`HomeAccess.cs`, `HomeRules.cs`, `HomeActions.cs` op Access, `MailboxPeopleTab.cs`, save block version 7) with the host's home decided as any other (`HomeDeciders.cs`, `HomeLayer.KeepBaseSnapshot`; the user's review of A-18c). Direct, one machine: the host (instance 1, the test save, "MrPlayer Tunnelly"), Balbo (instance 2, his own home) and a third copy (instance 3, user `ce986…`, also named MrPlayer Tunnelly, his own home). The saves and the host's config were restored afterwards.

| Step | Seen |
|---|---|
| The host loads the test save (block version 6) | "1 home(s) with no say yet … take the host's default: only the owner"; every home "only the owner"; Balbo, joining, read the same from the host's world |
| Balbo at the host's home holds Select for decorate mode | Refused with the toast "Only MrPlayer Tunnelly may change this home. They can let others at the letterbox, on its People page." (the map then opened: BUG-87) |
| The host's People tab: "Who may change your home" → the choice pressed | "Everyone", told to Balbo; Balbo placed the host's Simple Side Table from its Storage |
| The host shows Balbo's home | Balbo (at the host's home) named its decider; his first snapshot kept into the host's hidden home ("119 switched-off item(s) replaced by 119"); the host's own refusal there: "Only Balbo Smallburrow may change this home" |
| Balbo moves the table and restyles a wall (blue circles) in the host's home | Done on his game as the decider; snapshots kept by the host |
| The host shows its own home again | "Taken over from actor 2" with his last snapshot, 0.82 s; placed fingerprint `d57c79e361b8` and styling `158480fdd404` on both games |
| Balbo in decorate mode; the host sets "Only you"; Balbo moves the table | His game placed it at once; the host refused it ("Balbo Smallburrow may not change your home (only the owner)", code `access`); the table went back, both games `d57c79e361b8`; Balbo's toast |
| The host chooses Chosen players and ticks Balbo | The page listed the world's five other players three at a time with More players (1 of 2); "Chosen players (1)"; Balbo may change it on all games |
| The third copy joins, goes to the host's home | Refused decorate mode ("MrPlayer Tunnelly has not chosen you to change this home …") and a pantry move (backpack and pantry unchanged) |
| Balbo chooses the host for his home; the host at Balbo's home | Refused decorate mode before; after, it placed Balbo's side table from his Storage |
| The host saves (`save_checkpoint`) | Collected Balbo's snapshot of the host's home (he decided it) in 0.14 s; `save_contents`: Balbo's home "chosen players: MrPlayer Tunnelly", the host's home "chosen players: Balbo Smallburrow", the others "only the owner" |
| Restart of both games (new build: only changed items remade), reload, Balbo's rejoin | The same settings on both. Balbo deciding the host's home again moved the table: the host's snapshot "118 switched-off item(s) unchanged, 1 taken away, 1 made"; after the take-over `5408513fb86f` on both |
| The host's default on (`Everyone May Change New Homes`); the host loads a save with no multiplayer block and hosts | The host's home "everyone"; Balbo, joining with no home there, may change it; his new home there (Make a new home) "everyone", told to his game |
| Back in the test world: the host "Only you"; Balbo plants a tomato in the host's garden | Planting mode refused with the toast, the seed kept; after the host chose him, planted |
| Logs | No exception from the mod on any of the three games |

Not seen: a styling commit or a harvest refused (the same checks as decorate mode and watering), a Steam room.

## 2026-11-29 — A-18c: editing in any home, Direct, two and three copies on one machine

Build of A-18c (`HomeDeciders.cs`, `HomeRules.cs`, `HomeActions.cs`, `HomeLayer.cs`, `WorldActionService.cs`; `systems/22-homes.md` section 11). Direct, one machine: the host (instance 1, the test save, "MrPlayer Tunnelly") showing its own home, Balbo (instance 2, his own home from A-18b) and, for the forwarding, Drogo (instance 3, his own new home). The saves were restored afterwards.

| Step | Seen |
|---|---|
| Balbo joins | His own home shown once free (1.0 s); the host named him its decider (actor 2), every game's table the same; his first snapshot kept |
| Balbo places a Simple Side Table from his Storage | Taken and placed on his game, announced by it (the host relayed only); 2 s later his snapshot: the host's record 120 placed, Storage 0, "1 placed again" (the table in its place with no object) |
| Balbo restyles a room's walls (`test_style`, blue circles) | Announced by his game; styling fingerprint `abbbb6d49708` → `dd346538c4c3` |
| Balbo plants a tomato in a bed of his garden | Planted by his game, kept by the host with the next snapshot (121 placed) |
| The host visits Balbo's home | "Taken over from actor 2" with his last snapshot, 0.76 s: 121 of 121 made; placed fingerprint `3a01229b855b` and styling `dd346538c4c3` on both games |
| The host back to its own home | Balbo decides it again at once and sends a snapshot |
| Balbo leaves the room (first build) | **Found:** the host, alone in the room, kept naming him the decider (the table was pruned only in a shared world); fixed: pruned with the host alone too. Second build: the table empty after his leave |
| Balbo picks the table up in decorate mode and leaves the room holding it (second build) | The host kept his last snapshot: the table where it was last placed, 120 placed. He rejoined: his home from the host's record, the table at (1.6, -61.6) |
| Balbo moves the table, the host saves (`save_checkpoint`) | "Save #1: collected in 0.09 s: … Balbo Smallburrow's home: Player2's snapshot: 120 placed"; `save_contents`: his record 120 placed, Storage 0 |
| Balbo plants a tomato; a night (`debug_next_day` on the host) | Balbo's game announced the day of his five beds as their decider (6 of the host's switched-off beds skipped); the night's autosave took his fresh snapshot (121 placed, 0.07 s); the new tomato 0 → 0.25 on his game, and the same on the host visiting his home after it (fingerprint `f7c76bf7fa1a` on both) |
| Drogo joins, shows his own home, then visits Balbo's | His own home's last snapshot kept by the host as he left it; the host "passed on to actor 3, who decides Balbo Smallburrow's home" his copy request; Balbo's game served it (121 placed) |
| Drogo moves Balbo's table | The host passed the placement on to Balbo; Balbo's game decided it ("done here as your home's decider"); both show fingerprint `3a01229b855b`, the table at (1.6, -61.6) |
| Balbo goes to the host's home | His last snapshot kept, then the host handed his home to Drogo (actor 4), who sent a snapshot as its decider |
| Logs | No exception from the mod on any of the three games |

Not seen: a styling change or a store move asked by a non-decider (decorating's was), a decider dropping (rather than leaving) mid-change, the host's own home changed while it shows another (refused by design), Steam.

## 2026-11-29 — A-18f: Bring my home from a save, Direct, two copies on one machine

Build of A-18f (`BroughtHome.cs`, `MailboxPeopleTab.cs`, `AreaState.cs`, `HomeLayer.cs`; `systems/22-homes.md` section 10). Direct, one machine: the host (instance 1, the test save, the three homes of A-18b), and a new player each round with no record (instance 4 "Fosco", then instance 5 "Hilda"). The save brought: "Elgantine Greenhand 08th Summer 1390" (12,212 s played: a furnished house in five rooms, five planted garden beds).

| Step | Seen |
|---|---|
| Fosco joins, closes the joiner's wardrobe, opens the letterbox's People tab | Rows: "> The host's home", "Make a new home", "Bring my home from a save", the away players' homes |
| Bring my home from a save | Back to the homes, four saves "From MrPlayer Tunnelly, 28 Nov 10:47 (autosave)", More saves (1 of 6), in the game's tab look; More pages through them. **Found:** the times were UTC; now local |
| Choose the Elgantine save (first build) | 0.17 s: 124 placed items, Storage 17, Pantry 265, its interior (47,221 bytes), universal styles; 406 items made in Fosco's range; kept by the host; shown on Fosco's game (0.89 s). **Found:** 7 items went into the Storage from "a garden part this world has not unlocked", but the save had not opened it either: they were the save's world items. Fixed: only what stands inside the save's own homestead (its own unlocked garden parts, from its `UnlockManager` block) is taken |
| The garden | Five plants (rhubarb, lettuce, maize) in five beds, planted, watered, the same on Fosco's game and on the host showing Fosco's home; the garden's days moved by 1 |
| A night (`debug_next_day`) | On both games: PlantGrowth → CropGrowth, a maize 0 → 0.5 |
| Host saves showing Fosco's home | `save_contents`: Fosco's record 124 placed, Storage 17, Pantry 265, interior; the household's stores the host's (Storage 1, Pantry 8) |
| Fosco leaves and rejoins | His own home from the join: 124 placed, the same stores and plants. `item_ids`: no shared ID, none missing, on both games |
| Every switch from the People tab | **Found:** two `NullReferenceException`s in the game's `ToolTipImage.Update` (also in A-18b's run, after Make a new home): the rows' copies of the game's tooltip image, never initialised. Fixed; none in the next build |
| The Elgantine save loaded on its own (instance 4, offline), `test_home {placed}` | 124 placed items, fingerprint `5dd4be0bbad1` |
| Hilda (second build) brings the same save | 0.19 s: 124 placed, Storage 10 (the save's own), 399 items; "the save's homestead: up to garden part Area1 (this world's: Area1)"; rooms ArcHomeRoom02, ArcHomeRoom03, ArcHomeKitchen, KitchenDoorway, ArcHomePassage03, none locked here; days moved by 2 |
| `test_home {placed}` on Hilda's game, and on the host showing her home | 124 placed, fingerprint `5dd4be0bbad1` on both: every item of the same type at the same place (0.1 m) as the save loaded on its own |
| Host saves; Hilda leaves and rejoins | Her record 124 placed, Storage 10, Pantry 265; after the rejoin her own home, fingerprint `5dd4be0bbad1` |
| Logs | No exception from the mod, no `ToolTipImage` exception |

Not seen: an item in a room or a garden part this world has not unlocked (into the Storage), the host's offline test aid (`bring` with `owner`), a save of another game build, Steam.

## 2026-11-28 — A-18b, third slice: homes served to every game, Direct, two and three copies on one machine

Build of A-18b's third slice (`HomeRules.cs`, `HomeActions.cs`, `HomeHobbits.cs`, `HomeLayer.cs`, `MailboxPeopleTab.cs`; `systems/22-homes.md` section 9). Direct, one machine: the host (instance 1, the test save, "MrPlayer Tunnelly"), Balbo (instance 2, the away record with the home made in the second slice) and, for Make a new home, Drogo (instance 3, a new player ID; all three copies share one save folder, so Drogo took the host's look and name).

| Step | Seen |
|---|---|
| Balbo joins | His game showed his own home on its own once free (0.9 s): the host's copy 8.4 KB packed (117 items, Storage 1, Pantry 8, interior 47 KB). Each game hid the other's hobbit (each in another home) |
| Balbo holds Select (host shows its own home) | Refused with the toast "Only the home the host has chosen at the letterbox can be changed. You are at your home; the host has chosen the host's home." Decorate mode stayed shut; the map opened (BUG-87) |
| Host shows Balbo's home | 0.78 s; both see each other. Balbo places a Simple Side Table from his Storage: the host took it out and placed it (his home 118 items, its Storage 0); host back to its own: its 117 back, Storage 0 |
| Balbo visits the host's home | 0.8 s: the host's copy, 117 of the host's items made, his own taken out. **Found:** the table he placed after his copy arrived stayed in the world (his game did not count it as his home's); fixed (the shown home's live items are swept out as it goes) and seen fixed in the next build (120 taken out, 117 shown) |
| Both show Balbo's; Balbo plants a tomato (`garden_plant`) | The host planted it (item 2608, bed 2313) |
| Both to the host's home; a night (`debug_next_day`) | Balbo's garden on the host: the old tomato 0.25 → 0.5, the new 0 → 0.25 (dry beds, half a day): a hidden home grows on the host |
| Balbo (showing the host's home) puts Milk into the Pantry while the host shows Balbo's | Refused by the host ("home"), the toast on Balbo's game, the Milk stayed in his backpack |
| Balbo buys a Simple Side Table (`test_buy`) while showing the host's home | It went into Balbo's own home's Storage on the host (live Storage 1, the host's own 0) and on his game; coins 200 → 50 |
| Map | The host's marker on Balbo's map: "MrPlayer Tunnelly (at Balbo Smallburrow's home)"; after the fix "(at your home)" |
| Host saves while showing Balbo's home | `save_contents`: Balbo's record 119 items, Storage 1; the household's Storage 0 |
| Quit both, Continue offline | The host's own home, Storage 0; "119 item(s) of 1 hidden home(s) placed again" |
| Host hosts, Balbo rejoins | His own home from the join: 119 items, Storage 1 (the table he bought) |
| Drogo joins (new to the world) | No home: the letterbox's People tab (no test switch) lists "> The host's home (Balbo Smallburrow, you)", "Make a new home", "Balbo Smallburrow's home (MrPlayer Tunnelly)" |
| Drogo presses Make a new home | Made on his game in 0.47 s (117 items, Pantry 8, his ID range), kept by the host, shown (0.89 s); the tab then reads "> Your home (you)"; Balbo's game learned of it. The letterbox stands outside the homestead: nobody choosing there is hidden |
| Host saves | Three homes kept: the host's, Balbo's (120), Drogo's (117) |
| Last build (the review's fixes) | Offline load: "237 item(s) of 2 hidden home(s) placed again"; host, Balbo's join and his own home shown; Balbo's switch to the host's home; decorate refused with the toast (the map still opened, BUG-87) |
| Logs | No exception from the mod |

Not seen: the styling screen's and the kitchen's refusals (code read, the same rule).

**The second review's build** (the same day, two copies, Direct): a review of the slice found ten defects (`systems/22-homes.md` section 9, The second review). Seen:

| Step | Seen |
|---|---|
| The host, alone, buys a Simple Side Table while showing Balbo's home | Into the host's own Storage, not Balbo's |
| A night while the host shows Balbo's home and Balbo shows the host's | The host's home's garden grew on Balbo's game from the host's day (0 → 0.25 on both) |
| Balbo, far from the house (146, 14.5, −57.6), switches to his own home | **Found:** the switch waited 30 s for the house's interior to load again, which it never does with the player away; fixed (only an interior the streaming still wants is waited for): 0.21 s. Back at the house: 120 of his items shown, 118 of the host's switched off |
| Balbo walks away and back while showing his own home (the house unloaded) | **Found:** every homestead tile that loaded took the host's copy again and made all 120 items anew; now a copy equal to the last one only makes what is missing ("unchanged", nothing made again), and the house is not loaded again for this game's own capture of it |
| The host switches while Balbo holds a Simple Side Table taken from his Storage | Refused: "Balbo Smallburrow is decorating: wait until they put the item down" |
| The host saves meanwhile | `save_contents`: Balbo's home 119 placed items and Storage 1 (the table in his hands written into it) |
| Balbo switches to the host's home while the host moves Garden Path Stones in Balbo's home (a timed race: the switch 0.91–1.72 s, the move at 1.4 s) | Not applied on Balbo's game (no stray item: 118 shown); back in his home the stones stood where the host put them |
| A night while the host shows its own home and Balbo his | Balbo's tomatoes grew on his game (PlantGrowth 0.75 → CropGrowth 0.5, 0.5 → CropGrowth 0); the host's record of them, shown afterwards, the same |
| Balbo reloads the host's world (`multiplayer_test_resync now`) while both show his home | After the reload his game still knew the host shows Balbo's home (it hid the host's hobbit until it showed its own home again), and his edits there were allowed |
| The host hides Balbo (each in another home) | His hobbit's streaming collider stayed on |
| Logs | No exception from the mod |

Not seen (compiled, the code read): a reward refused for a full store while it went into a home the host does not show, a refresh waiting while the player holds an item, a request the room's change drops (20 s), the homestead tiles the host has unloaded when a client goes back to the host's home.

## 2026-11-28 — A-18b, second slice: homes kept and shown on one game, one copy

Build of the A-18b homes commit (`HomeLayer.cs`, `HomeRecord.cs`, `NewHome.cs`; `systems/22-homes.md`, A-18b's second slice). One copy (instance 1), the test save (early: "Finding Your Feet", the home still the starting homestead, so the two homes look alike), offline. The away record Balbo Smallburrow (`a500…`) is given a home.

| Step | Seen |
|---|---|
| `test_home` at the letterbox, first build | "The homestead is not loaded here": the game's `HomeDecorationHomesteadBoundary` is switched off but while decorating, so `DecorationManager.HomesteadBoundary` is null. Fixed: found switched off too (51 points) |
| `test_home {make: a500…}` | 0.36 s: World_2_2 79 placed items, World_3_2 38 (World_2_1 and World_3_1 none inside the homestead): 117; stores a new game's (Pantry 8) |
| `test_home {to: a500…}` | 0.59 s: the host's 117 switched off, the interior unloaded in 0.05 s and loaded with no buffer in 0.51 s, 117 of 117 of Balbo's made |
| In Balbo's home, decorate mode: stash the Simple Side Table | Storage 0 → 1 (Balbo's) |
| `test_home {to: own}` | 0.66 s: Balbo's 116 taken out of the world, the host's 117 back, the host's Storage 0; Balbo's record: 116 placed, Storage 1, his interior 46,983 bytes, universal styles |
| Balbo's again, then a save (`test_save {allowHost}`) | `save_contents`: the household's Storage 0 (the host's), Balbo's record with his home (116, Storage 1, interior) |
| Quit, Continue | The host's home: 117 placed items shown, none of Balbo's in the tiles. **Found:** showing Balbo's made 0 of 116, every item in the null context: the game's item save keeps no context (a tile's buffer gives it as the tile loads), so a hidden home's items lose their placement at a load. Fixed: after the save's read they are placed again with no object (`HomeLayer.RestoreHiddenHomes`, the context change raised as the game raises it: a bed listens) |
| Quit, Continue (fixed build) | "After the save's read: 116 item(s) of 1 hidden home(s) placed again, with no object"; `to: a500…`: 116 of 116 made, Storage 1 |
| In Balbo's home: plant a tomato (`garden_plant`) on his bed 2312 | Growth 0 |
| `to: own`, a night (`debug_next_day`, its autosave), `to: a500…` | The tomato at 0.5 of a day's growth (unwatered: half), as a shown bed grows: a hidden home's garden grows with the game's code |
| Logs | No exception from the mod; the game's BUG-67 twice (the interior's trigger boxes) |

## 2026-11-28 — A-18b, first slice: each player's tools and recipes, Direct, two copies on one machine

Build of the A-18b tools and recipes commit (the deployed build's `modBuild` `981605be`, plus the status's `tools` / `recipes` in a record's inventory added after). A (instance 1) on Direct, its latest save (5 Summer, early in the opening tale: no tools, three recipes; B's record `a500b49…` written before A-18b, no Tools or Recipes in it), hosting from inside the world; B (instance 2) joined by `127.0.0.1`. Saves backed up first (`20261128-155340-a18b-tools-recipes`); the one save written was discarded and the folder verified against the backup after.

| Step | Seen |
|---|---|
| B joins (an older record) | "recipes a record from before they were each player's: 3 of the host's 3 copied"; B's tool wheel empty (`PlayerHands`, "new to this world or its own tools"); B's first message `Tools 0, Recipes 3` |
| A unlocks the watering can 1 and the rod 1 (`debug_unlock`) | A's tools 2213, 2214; B "Player unlocked …: unlocked here", no IDs aligned: B's own 4294967442, 4294967443, both on B's wheel |
| B unlocks the watering can 2 | Told the host with no item IDs; each game's can 1 became its own can 2 (A 2215, B 4294967444); B equipped it from its wheel |
| B is given a story reward (`test_story_reward Reward_MTV_Completion_Fishing_Recipe`) | "gave this player Recipe_Fish_Cakes: told the host"; A: "Player2's story reward: given Recipe_Fish_Cakes" |
| A is given one (`…_Gardening_Recipe`) | B: "Player's story reward: given Recipe_Salad_Potato" |
| B leaves; A unlocks the rod 2 and is given `…_Foraging_Recipe` (Tuckborough Pikelets); B rejoins | B's record back (`Tools 2, Recipes 5`, its wheel holding its can 2); B's rod 1 became its own Fine Rod (4294967450) as the world loaded: **the game's own `ToolUpgrades.Start` runs every unlocked key again at each load** (it found nothing logged; three stray tools made and refused by `Inventory.Add`, as in the game alone), so this mod's catch-up found "none to make (4 had)"; "1 of the story's (the host knows 3 of 5) given (Recipe_Hotcakes_Nut)" |
| A saves (`test_save {allowHost}`), `multiplayer_save_contents` | B's record: `Tools 2, Recipes 6`, its `PlayerHands` block (32 bytes) |
| B with a new player ID joins (new to the world) | New-game inventories (`Tools 2, Recipes 1` after the game's own tool re-run); catch-up "none to make (4 had)"; the three story recipes given; its Big Watering Can and Fine Rod 8589934722 / 724 (its own range, slot 2), both on its wheel |
| Logs | No exception from the mod on either game |

Not seen: a host with every upgrade (only the can 2 and the rod 2), a story reward from a real quest step, the shovel and lantern, Steam. **Found:** the game's own `ToolUpgrades.Start` re-runs every unlocked tool key at each world load and leaves stray tool items no inventory holds (single player too, from its code; harmless, not this mod's).

## 2026-11-27 — A-18a: the tales' letters in every player's letterbox, Direct, two copies on one machine

Build of `898af55` with `TaleLetters` (the build committed with A-18a; the last check, a copy left with no gift, on its final form). A (instance 1) on Direct, its latest save (5 Summer, B's record `a500b49…` with an empty mailbox), hosting; B (instance 2) on Direct, joined by `127.0.0.1`. Saves backed up first (`20261127-211543-a18a-tale-letters`) and restored after (new saves discarded first); the folder verified.

| Step | Seen |
|---|---|
| `multiplayer_quests {letters: true}` | 76 story letter steps (`QuestBehaviourSendMail`, all in `Tales`); three with a gift: Delphinium's, Orlo's and Sandyman's relationship rewards |
| B starts the Hobson tale's letter step (`test_quest start FFr_D45372FA`: asked of the host, B the acting player) | B's game sent `Mail_HHI_Intro_Hobs_1` and told the host; A: "#1 Player2's … 1 record(s) given it; this player's copy put into this mailbox's queue"; queued on both |
| A sends Delphinium's gift letter (`test_tale_letter`) | B's copy: Honey (backpack) with "points given"; A's own with its points |
| A's night (`debug_next_day`, shared) | Both letters in both mailboxes the next morning |
| B claims, then A | Honey into each backpack; the unlocks (`Unlock_RDB3`, `Unlock_Beehives`) told once by B's read; village points only from A's letter (31 → 41: the game gives a reward letter's points at the read and again at the claim, its own code); none from B's copy |
| B quits; A starts Daisy's hint step (`FFr_2E49CD86`), then sleeps | "1 other player record(s) given a copy (no one else in a room)"; at A's morning "a500b49… is away: 1 queued letter(s) delivered into their mailbox" |
| B rejoins | `Mail_RDT1_Hint_Daisy` in B's mailbox at once, unread |
| B sends Orlo's gift letter; A sends Sandyman's and a meal reward letter (Old Noakes' pillow) | A's copy of B's: the Cape of Fellowship; B's copies: Flour, and the meal letter with **0 items** (the pillow is the household's Storage's) |
| A sends Daisy's letter twice the same day | The first a new sending (day 7) on B; the second "already in this mailbox" on B, no record changed |
| A's night, both claim | A: pillow into the Storage (on B "Applied here: 1 new Old Noakes' Sleeping Pillow into the Storage"), Flour, the cape; B: Flour, the cape, nothing from the meal letter; village points +10 for A's Sandyman letter and +10 for B's Orlo letter (each the game's read and claim), none from the copies |
| A's save (`save_checkpoint`), `multiplayer_save_contents` | B's record holds its seven letters |
| A quits and loads again (offline), sends a meal letter | Only B's record got a copy (A's own record left alone); hosting, B's record copy of a pillow-only letter has no reward; B joins and has both copies in its queue |
| Logs | No exception from the mod on either game; the game's `NullReferenceException` in `MailListUIItem.UpdateMailStateIndicators` at the harness's reads and claims (seen before, A-05) |

Not seen: a late inventory message laid over (the host's ledger), a copy held for a joiner's own mail, Steam, more than one client.

## 2026-11-27 — A-21: a shared meal, Direct, two copies on one machine

Build of `46b72df` (A-21 as committed). A (instance 1) on Direct, its latest save as in the run below (Lily and Fosco at their start levels), hosting; B (instance 2) joined from the room list. Saves backed up first (`20261127-184153-a21-meal`); no save was written, the folder unchanged after.

| Step | Seen |
|---|---|
| B invites Lily Cotton and Fosco Burrows at its letter desk (`shared_meal_invite`); A moves the meal to today (`debug_shared_meal {today}`); B gets two porridges (`debug_give`); A's hobbit warped beside the home's table | The meal queued on both games for today |
| B runs the meal (`shared_meal`: bell, two dishes, cutscene skipped, results) with A beside the table | On B: Lily and Fosco +20 XP each (level 2), told the host; on A "At Player2's table: beside it", then "friendship ... +20, the household's, from the runner's game" and nothing added: **20 XP each on both games**, the same fingerprint (`a091f8ffd56d`); A's record of B the same |
| The level rewards | Lily's and Fosco's level 2 rewards waiting on both games: B's with their points, A's without; village points unchanged (31) until a claim |
| Logs | No exception on either game |

## 2026-11-27 — A-21: friendship is the household's, Direct, two copies on one machine

Build of `10d5281` with `FriendshipSync` (the build committed with A-21). A (instance 1) on Direct, its latest save: Orlo at level 2 (30 XP), no level reward waiting, 31 village points, and a record of B (`a500b49…`) with no friendship above the start levels and nothing waiting; B (instance 2) on Direct, joined from the room list. Saves backed up first (`20261127-181737`) and restored after (A's checkpoint discarded first, so Steam Cloud drops it too).

| Step | Seen |
|---|---|
| A hosts, B joins | Both games' friendship fingerprint `c459d156e74f`; B's catch-up: "1 reward(s) of 1 level(s) the household reached since this player's record: Orlo_Proudfoot 1→2", Orlo's level 2 reward waiting on B with its points given; A's record of B updated to the same |
| B: `debug_relationship {npc: Old_Noakes, addXp: 40}` (level 1 → 2) | Told the host; A added it 0.014 s later, the same XP and level on both (`89ab628b2f59`); Noakes' level 2 reward waiting on both, B's with its points, A's without |
| A: `{addXp: 60}` (level 2 → 4) | On B at once (40 → 100 XP, level 4); the rewards of levels 3 and 4 waiting on both, A's with their points, B's without |
| B talks to Noakes (first meeting) and asks "I heard you have something for me?" | Its level 2 copy claimed: village points 31 → 32 on both games |
| B asks again | Its level 3 copy (no points) claimed: village points stay 32 |
| A saves (`save_checkpoint`), both quit and start again, A hosts, B rejoins | The same friendship fingerprint (`e23e61a53b60`) and 32 points on both; B's own waiting rewards back (Orlo 2, Noakes 4), A's its own (Noakes 2, 3, 4); B's catch-up: "no level reached since this player's record" |
| Logs | No exception on either game |

Not seen: a shared meal since A-21 (seen in the run above, the same day), Steam, more than one client.

## 2026-11-27 — BUG-85: the tailor's garments for each player, Direct, two copies on one machine

Build of `5acc997` with `ShopOwned` and the test aid `multiplayer_test_restock`. A (instance 1) on Direct, its latest save, which holds a record of B (`a500b49…`, from earlier runs) with B's mirrored wardrobe; B (instance 2) on Direct, joined by `127.0.0.1`. Saves backed up first (`20261127-124055-bug85-tailor`); no save was written (checked, the folder identical to the backup afterwards).

| Step | Seen |
|---|---|
| A offline: neither player owns any of the tailor's 85 only-if-not-owned garments (the starting clothes are not among them) | A buys Simple Brown Shirt and Practical Brown Blouse (`test_buy`) |
| A offline: `test_restock` | Both garments stocked again (`stockedForOthers` 2: "this player owns it, player a500b49… does not"; the game alone would not stock them); `multiplayer_shops` marks both `hiddenHere` |
| A opens the tailor's screen (`shop_open`) | 37 cells of the 39 goods: the two garments A owns left out |
| A hosts, B joins | The same 39 goods and fingerprint on both games; hidden on A's page the two, on B's none |
| B buys Simple Brown Shirt (`test_buy`) | Sold by A in the usual round; A's mirror of B's wardrobe 139 → 140 |
| A: `test_restock` | Simple Brown Shirt (both own it) not stocked; Practical Brown Blouse (B lacks it) stocked; 38 goods, the same fingerprint on both; hidden on A's page the blouse, on B's none |
| B buys Yellow Flower Field Skirt, A restocks | The skirt stocked again (A lacks it, the game's own rule); hidden on B's page only, the blouse on A's only |
| B walks to the tailor and opens the screen | 37 cells of the 38 goods: the skirt left out, the blouse shown |
| Logs | No exception on either game |

## 2026-11-27 — A-18: a home switched on one game, spikes, one copy

Build of `4f6892c` with the spikes' test aids (`HomeSpike.cs`, `MailboxPeopleTab.cs`; `systems/22-homes.md`). One copy (instance 1), the user's latest save, offline (Continue: the network metre said "Offline: in no room"). Saves backed up first (`20261126-234700-a18-spike`); no save was written (checked, the backup's folder identical afterwards).

| Step | Seen |
|---|---|
| Where the home is (`world_streaming`, `decorate_status`, `multiplayer_styling`) | `HouseInterior` loaded with 0 dynamic and 174 static items (its 173 styled surfaces, outside walls and frames among them, all in `House_UnlockArea_01` to `_05`); the 114 placed items within 15 m of the kitchen are dynamic items of `World_2_2` (179 in that tile) |
| `test_home` (no switch) | 98 placed items counted inside the home's rooms; the outdoor ones near the letterbox (garden path stones, an outdoor nap chair, a sack) outside |
| `test_home {to: "fresh"}` at the letterbox | 0.61 s: 98 items taken out of the world, `HouseInterior` unloaded in 0.07 s and loaded again with no buffer in 0.49 s; inside, the kitchen and pantry fixtures as before, the furniture gone |
| A wall style committed in "fresh" (`test_style`, `WallPinstripeRedStyle`, the room) | The interior's styling fingerprint `688030fea319` → `dad372fad5a8` |
| `test_home {to: "own"}` | 0.68 s; 98 of 98 items shown, each at its place (the bronze cup at (-2.603, 9.491, -68.53), 97.2°, as before; the same 114 items within 15 m); the fingerprint `688030fea319` again |
| `to: "fresh"` again, from inside the home, then `"own"` | 0.58 s and 0.59 s; the fingerprint `dad372fad5a8` (the fresh home's own style kept), then `688030fea319`; the hobbit standing where it was, on the NavMesh |
| `test_home {tab: true}`, the letterbox, RB twice | A third tab, **People**, after New Post and Letter Archive, in the game's tab look; three rows: "Your home - shown", "MrPlayer Tunnelly's home (away)", "Balbo Smallburrow's home (away)" (two old test players' records in the save). First build: the rows at the bottom of the screen (the copied button ignores layout) and the names as localisation keys; fixed |
| A row pressed (`ui_click`) with the screen open | The switch to Balbo's home (no buffer) in 0.65 s, the row marked as shown; "Your home" pressed: back in 0.73 s, 98 of 98 items; LB went back to the Letter Archive with its letter |
| Logs | No exception from the switches; one `NullReferenceException` in the game's `ToolTipImage.Update` after the tab's first switch (it reads the mouse, which the harness's click does not have: seen every frame in 6.7's run too) |

Not done: two players (a home shown on one game while another player stands inside, a home served by the host), `HouseInterior_Room03` (its room locked in this save), a save while another home shows (the spike keeps nothing), a night.

## 2026-11-26 — 4.11: a shared world played alone, then hosted again, Direct, two copies on one machine

Build of `15435e6` (then with `--multiplayer-host` hosting at the first world load only). A (instance 1) and B (instance 2) on Direct; saves backed up first (`20261126-222739-4_11`), A's config copied; every save written discarded, the backup restored (verified; the nights' autosaves had rotated four old ones out, put back), A's config byte-identical and the plugin's folder back afterwards. B's record compared with `multiplayer_save_contents` (every fingerprint, the inventory and the item IDs' places), B's own state on its game with `multiplayer_progress` and `multiplayer_status`.

| Step | Seen |
|---|---|
| A hosts, B joins and gets its own things | 3 carrots (4294967439-441), 277 coins, a letter delivered, Gardening XP 60, Old Noakes level 6, Joy in its wheel, an outfit, a photo, a pass-out; A's save S1 holds them, the carrots in B's record and in the `ItemManager` block |
| First try at "offline" | Not offline: the spike's `--multiplayer-host` hosted again at `save_load` (it hosted at every world load). Fixed (the first world of a start only) and redone |
| **Multiplayer on:** A loads S1 offline (`inRoom` false), 2 carrots (IDs 2213-2214), a night (autosave), a save | B's record in that save: every field and item the same as S1 |
| A hosts that world (`multiplayer_host`), B joins | Synced 11.9 s; B: 277 coins, the 3 carrots with the same IDs, both letters, Gardening 60 XP, Old Noakes 6, the journal and every personal block the same; only the day's baselines new (a new date, BUG-84's rule); where it stood |
| **`Active` off** (A's config): A loads its last save, 2 carrots, a night, a save (S3) | The game's own counter in B's range: the carrots 4294967442-443. B's record in S3: every field and item the same |
| `Active` on, A hosts S3, B joins | B complete as above; B's counter at 4294967686 (past about 240 items A's night made in B's range); a new carrot on B got 4294967686. A's save S4 |
| **Mod removed** (the plugin's folder out of `plugins`; `multiplayer.installed` false): A loads S4, 2 carrots (4294967687-688), a night, a save (S5) | Folder back: B's record in S5 the same as in S4, every field and item |
| A hosts S5, B joins | B complete (4 carrots now, as in S4); its counter at 4294967923 |
| Logs | No exception from this mod |

Not run: the other way round (a client's copy hosted later; read in the code, `BACKLOG.md` 4.11), Photon or Steam (the records do not depend on the transport).

## 2026-11-26 — BUG-84: the rest of each player's own state, Direct, two copies on one machine

Build of `8142743` with `PlayerPersonal` (eight more progress blocks) and the test aid `multiplayer_test_personal`. A (instance 1) started with `--multiplayer-transport Direct --multiplayer-host` (its latest save, hosted by itself); B (instance 2) on Direct, joined by `127.0.0.1`. B's record in that save had no such blocks. Saves backed up first (`20261126-221458-bug-84`); the two saves A wrote discarded and the backup restored afterwards (verified).

| Step | Seen |
|---|---|
| A's hosting notice | `modal_advance` does not know this mod's popup (it reported a decision with no buttons, in a windowed game too); `ui_click {text: "OK"}` closed it |
| A: `test_personal {emoteSlot: 6, emote: Laughter, saveOutfit, photo}` | A's own: the wheel with Laughter in slot 6, 1 saved outfit, 1 photo; already 315 badges, 1 shared meal, 2 pass-outs, the main tale pinned |
| B joins | Synced 11.6 s. Every one of the 15 blocks in place (`multiplayer_progress` `ownInPlace.applied`); B's log: "has no Emotes in this world ... the game's own wheel" (no Laughter), no outfit (the host's had 1), no badge (315), no emote played or photo (1, 1), no shared meal (1), never passed out (2), "the day starts now" (its own baselines, a fingerprint unlike A's); nothing pinned, then the main tale pinned by the game |
| B: `test_personal {emoteSlot: 7, emote: Joy, saveOutfit, photo, passOuts: 1, pin: none}` | Within 7 s A's record of B had the same eight fingerprints as B's own (Joy in slot 7, `pinned 0`, `passed out 1`) |
| B leaves and joins again (from its world) | Synced 11.9 s; the Joy wheel, 1 outfit, 1 photo, 1 pass-out and the day's baselines (from today, the same fingerprint) back; the pin: the main tale (B had unpinned; the game pins the main tale when nothing is) |
| B pins a side quest (`100000200007c7d`), A's record has it, B rejoins | The main tale pinned again: the game pins the main tale over a pin its read leaves unresolved, as its trackers are rebuilt |
| A alone, offline: pins the same side quest, saves, loads that save (`save_load`) | The main tale pinned after the load: the game's own load does the same (the mod takes no part in an offline load's pin) |
| A writes a save with B in the room (`test_save`), `save_contents` | B's record carries its eight blocks with the fingerprints above; A's collected B's inventory in 0.58 s |
| Logs | No exception from this mod on either game |

## 2026-11-26 — 6.7: a headless server spike, Direct, two copies on one machine

Builds of `4ad0bdb`, then with the spike's test aid (`HeadlessServer.cs`; `systems/21-headless-server.md`). A (instance 1) started by the harness with Steam's launch environment and Unity's batch-mode arguments, ModdingTools' `Auto Continue Save` on (it loads the latest save); B (instance 2) normal; both `--multiplayer-transport Direct`. Saves backed up first (`20261126-213729-headless-spike`); the one save A wrote discarded and the backup restored afterwards (verified).

| Step | Seen |
|---|---|
| A: `-batchmode -nographics`, no test aid | The control server answered, the world's 17 scenes and the player loaded, then `WorldLoading` for 240 s: "Warming up shaders..." every frame (`LoadingWorldGameState` waits for the loading screen's shader variants, which never warm up without a GPU device). Errors every frame: `CameraSettings.Update` NullReferenceException (no keyboard), `WindGenerator.LateUpdate` "Kernel 'CSMain' not found", "Invalid pass number (0) for Graphics.Blit (Material "Internal/BlendLightmapColours")". 4.0 GB working set, 1.7 cores, log 9.7 MB in 5 min |
| A: `-batchmode` (a GPU device, no window) | In the world in 27 s. Uncapped: 259 fps, 3.9 ms a frame, 4.9 cores; 5.8 GB working set, 10.2 GB private, 3.9 GB of GPU memory. `CameraSettings` throws every frame (no keyboard; 25,500 in the run) |
| A hosts (`multiplayer_host`), B joins by `127.0.0.1` | Room `192.168.68.108:7777`; B synced 11.6 s after the join; B shows A's hobbit with its look and name tag, first at the place of an old record of A's own user ID in the save, moved to A's real place by A's first idle movement packet within a second (a joiner places the host's hobbit before its first packet: by design) |
| A: `-batchmode -nographics` with the test aid (first build) | In the world in 29 s (warm-up skipped), 30 fps (the cap), 4.9 ms of main thread a frame, 1.5 cores, 4.2 GB working set, 4.5 GB private, no GPU memory. `--multiplayer-host` refused: "not in a world" (the load's completed event comes before the game counts itself in the world) |
| A: the same, second build (`--multiplayer-host` waits for the world) | Hosted `192.168.68.108:7777` by itself about 30 s after starting ("Hosting room ... (--multiplayer-host on the command line)") |
| B joins A | Synced 9.7 s after the join; A's villagers on B driven by A; Orlo and Rosie walked 10.6 m and 13.9 m in 20 s on A (the NavMesh without a GPU) |
| A, after hosting | **Held in `ModalUI` for the whole run** by this mod's own "You are hosting this world" notice (`SessionNotice`), which nobody presses on a server: `modal_advance` found no button on it (it does not know this popup in a windowed game either, the BUG-84 run above; `ui_click` was not tried here). A's clock vote was off ("Player2 is roaming" ran the clock). `ToolTipImage.Update` threw every frame meanwhile (it reads the mouse) |
| A: `multiplayer_test_save {allowHost}` | Save #1 written with B in the room: B's inventory collected in 0.77 s, 2 player records |
| A with B in the room, 10 s | 30 fps, 6.3 ms of main thread a frame (at most 37 ms), 4.3 GB working set; sent 1.9 KB/s (background villagers and animals 1.2 KB/s, villagers 0.45 KB/s, world action results 0.18 KB/s) |
| A: `multiplayer_look` | UMA never finished a hobbit without a GPU device: A's own and B's hobbit with their slots built, `meshDirty`, no renderers |
| Logs, last run | The lightmap blit about 13 a second, `ToolTipImage` while the modal was up, one `ButoRenderFeature` exception; nothing from this mod |

Not done: a night on the server (the day summary waits for its Continue, `TESTING.md`; the harness's day tools press it, so they cannot show it), a start from Steam's launch options, two machines, a cutscene or a shared meal with the server's hobbit.

## 2026-11-26 — 4.7: dispatch through delegates, Direct, two copies on one machine

Build of `fcf8ef1` with 4.7 (`PacketCallback` delegates, compiled event constructors). Both copies on Direct; A hosted, B joined by `127.0.0.1:7777`, a bot on A walked a 5 m circle.

| Step | Seen |
|---|---|
| B joins | Synced 11.2 s after the join, 9 parked packets replayed (the services' snapshot parts and `ProcessNetworkEvent` through the new delegates) |
| B: chat "hello after 4.7", then `!name Bilbo47` | A's history: the message from Bilbo47 and the command (`command: true`); the command's pre-send callback ran on B (its name changed on A: "Player properties changed: Bilbo47"); the bot's own listener (`SimulatedNetworkEventDispatcher.ListenToPacket`): "[DirectService][2] Received packet: ChatMessage - hello after 4.7" |
| B's receive path | Remote hobbits Player and Bot_1 with 117 and 861 movement packets, none late; 59 clock packets; 187 world action results applied |
| `multiplayer_test_perf_probe` on A, 10 s | 59.1 fps, no frame over 33.5 ms; probed time 0.47 ms a frame; `receive HobbitMove` 0.008 ms a frame (at most 0.1 ms, in 121 frames), `receive NpcState` 0.003 ms, `receive WorldActionResult` 0.015 ms (at most 1.1 ms) |
| Logs | No exception on either game |

No figure from before 4.7 was recorded, so the gain is not measured.

## 2026-11-26 — 6.5's follow-up: a test bot on Direct, a client's drop and reconnect (BUG-83), two copies on one machine

Build of `0aa0ab0` with the bot's `DirectService`, the host-relay drop handling (BUG-83) and the drop test aid on Direct. Both copies started with `--multiplayer-transport Direct`; A (instance 1) hosted `192.168.68.108:7777` from its save, B (instance 2) joined by `127.0.0.1:7777`.

| Step | Seen |
|---|---|
| A alone, `multiplayer_bot_spawn` | Bot_1 joined (`b6d7…-bot1`, actor 2), the host made its hobbit beside A's |
| `multiplayer_bot_move {circle: radius 4, 2 laps}` | The bot sent 126 movement packets, A's remote hobbit got 126, none late, 0.03 s since the last, 0.125 s buffered; the hobbit walked the circle on A |
| B joins | Synced 11.5 s after the join |
| B: `multiplayer_test_drop {seconds: 20}` | B's socket closed without a word. At 10 s A: "Player Player2 (actor 2) disconnected: the connection timed out" (LiteNetLib's own timeout); B: "Lost the connection to the host (the connection timed out (test aid)). Leaving the room; the game will try to get back in.", `Connection changed: False, Reason: ClientTimeout`, recovery started, the banner "Connection lost. Reconnecting…"; no "host has left" notice (`roomsEnded` 0) |
| The outage | Tries 1 and 2 got no answer ("no answer from that address…", not taken as the room gone); try 3 joined as actor 3: `Recovery ended: Rejoined after 3 tries and 14.7 s`, "Reconnected. Loading the host's world…", B's world reloaded and synced (11.7 s), the banner hidden once loaded |
| A leaves the room (clean) | B: `roomsEnded` 1, the host-left notice, no recovery (unchanged) |
| A hosts again with Max Players 2, B joins, `multiplayer_bot_spawn` on A | A: "Refusing …: The room is full." at the bot's `Hello` (first build: retried twice; the second build: "Request failed (permanent, not retried): [3] The room is full.") |
| Full room, B: `multiplayer_test_drop {seconds: 0}` | A noticed first (its timeout counts from B's last packet); B rejoined at the first try in 0.2 s |
| Full room, B: `multiplayer_test_drop {seconds: 0, noticeSeconds: 1}` (second build) | B back 1 s after the drop, before A noticed: A "User a500… connected again. Dropping their earlier connection.", "Player Player2 joined as actor 3"; the room 2 of 2, B synced |
| Logs | No exception on either game in the whole run |

**Not seen:** Steam's half of BUG-83 (a Steam client needs a second account, 1.13); a drop longer than the recovery's 60 s on Direct (Photon's was seen 2026-11-22: the same controller code); two machines.

## 2026-11-26 — 6.8: Steam's on-screen keyboard and the menu on a gamepad, Photon, one machine

Build of `7fcb0f5` with 6.8 (`SteamTextInput`, the menu's navigation fix BUG-82), deployed at 14:52. Instance 1 alone on Windows (not a Steam Deck, Steam not in Big Picture mode), its save by Auto Continue; the harness's virtual gamepad.

| Step | Seen |
|---|---|
| In the world, hosted, the keyboard's Enter, "hello deck", Enter | The game's control mode switched to MouseAndKeyboard with the key, so Steam's keyboard was not wanted (`notShown` 0): the field typed from the keyboard as before, the message sent, the hobbit did not move |
| Main menu's Multiplayer, in gamepad mode | `steamKeyboard.wanted` true (control mode GamePad), Join selected |
| D-pad Up (before BUG-82's fix) | The main menu's Continue Button selected, behind the menu: BUG-82 |
| D-pad Up (after) | The Password field selected and not focused (moving onto a field does not start typing) |
| A on it | `[SteamKeyboard] Steam did not show its keyboard for Room password: the keyboard types instead`; the field focused for the keyboard (`notShown` 1) |
| B | The menu closed; the main menu's D-pad then moved from Continue to New Game (its navigation given back) |
| Log | No exception |
| Not seen | A Steam Deck at all; Steam's keyboard shown (Big Picture mode was not tried: it would take over the desktop's Steam); the chat opened in gamepad mode (on a PC the chat key is a keyboard key, which switches the game to keyboard mode); the Host Game menu with a gamepad (the same code) |

## 2026-11-26 — 6.5: the Direct transport, two copies on one machine

Build of `79a44ad` with 6.5 (the host-relay protocol moved out of the Steam layer, `DirectService` over LiteNetLib), deployed at 13:58. Both copies started with `--multiplayer-transport Direct` (`game_launch {arguments}`), instance 1's own setting left at Photon. A: instance 1, its save (Auto Continue, offline), then `multiplayer_host`; B: instance 2 at its main menu. Saves backed up first (`20261126-140106-direct-layer`); afterwards every save and `UserPrefs.dat` byte-identical to the backup.

| Step | Seen |
|---|---|
| Start | Both: `Multiplayer transport: Direct`, "Direct connections ready: rooms hosted here listen on port 7777." |
| A hosts | Room `192.168.68.108:7777` (its address on the network and the port), 1/10; `Public Room` turned on |
| B's Multiplayer menu | "Host address" label, the Direct texts; **Open rooms: "192.168.68.108:7777 (host: Player) 1/10"**, found by the local network broadcast |
| B picks the room | "Joining "192.168.68.108:7777"…", the host's world loaded, **synced 11.7 s after the join**; both games list Player (actor 1, host) and Player2 (actor 2); each shows one remote hobbit; movement sent and received both ways (unreliable over UDP); B's metre "Ping 0 ms, Room 192.168.68.108:7777 (2/10), Host: Player" |
| Chat from B | On A: "Hello over Direct" from Player2, shown under B's hobbit name (Balbo Smallburrow: B's player ID is the one of its earlier Photon runs, so A's save record of it was used) |
| B walks 1.5 m | A shows B's hobbit at B's place (0.75, -61.22) |
| A leaves the room | B at once: "The host has left. You are now playing offline in a copy of their world." (the game's popup) |
| B joins 127.0.0.1:7778 | Failed after 6 s, not retried: "Could not connect to the host of the room: no answer from that address. Check the address, that the host is hosting, and on the internet that the host's port is open (forwarded on their router)" |
| A hosts again; B joins "127.0.0.1" from its world | Default port; joined the room `192.168.68.108:7777`, B's world replaced by the host's, synced 11.5 s after the join |
| B leaves | A: one player, no remote hobbit; B's record kept, at its last place |

Then Steam again on the same build (instance 1 alone, `--multiplayer-transport Steam`; backup `20261126-140910-steam-recheck`, saves identical afterwards): connected, `Created room: E9E4B322 (lobby ..., up to 10 players)`, the Players tab's one row (the Steam ID), left, and a join of a room nobody hosts refused by name: the refactor kept what was seen of Steam earlier that day.

No exception from the relay, Direct or LiteNetLib in either log. Two of the texts fixed after the run (the room list's footnote on Direct, the join failure's log line) are compiled, not seen.

Not seen: a test bot on Direct, a drop and reconnect, a password, a removal, two machines, the goal's whole run (world actions other than chat).

## 2026-11-26 — the Steam transport's first run: hosting alone, one machine

Build of `10a3550` with Steam as the default transport (the user's choice after 6.4), deployed at 13:37. Instance 1 alone, switched to Steam with `game_transport` and back to Photon afterwards; its save (Auto Continue). Saves backed up first (`20261126-133843-steam-host-alone`); afterwards every save and `UserPrefs.dat` byte-identical to the backup. **The first time the Steam layer has run at all.**

| Step | Seen |
|---|---|
| Start on Steam | `Connected to Steam!` (the layer waits for the game's own Steam start); the metre "Offline: in no room", no ping out of a room |
| Host Multiplayer (pause menu) | `Creating room: E9E4B322`, `Created room: E9E4B322 (lobby 109775241334458460, up to 10 players)`, every service synced; the game's popup with the room name; the metre "Hosting, Room E9E4B322 (1/10), You are the host" |
| Lorebook, Players tab | One row, the user ID the Steam ID (`76561197960696535`), "Ping: not known" for the host (Steam has no server to measure against) |
| `multiplayer_leave` | Left the room; the area table started again |
| Main menu, Host Game, Multiplayer | The Steam texts ("Over Steam: the others join with your room name", "Public rooms on Steam", "Steam lists rooms from everywhere"); no region line or Change region; the room list's lobby search answered "No public rooms on Steam right now" |
| Join "E9E4B322" (nobody hosting) | "Could not join "E9E4B322": No room named 'E9E4B322' was found." (the left lobby was gone) |
| Main menu Continue | Loaded offline, Host Multiplayer in the pause menu |

The README's screenshots were retaken in this run (Steam's menus and metre). Seen on the way: after leaving a room in the world, the Lorebook kept its Players tab until it was opened again (the tab is added when the Lorebook is set up).

Not seen: anything with a second player (it needs a second Steam account on another machine, 1.13), a public lobby found by another game, a password on Steam, a drop and recovery on Steam.

## 2026-11-26 — 6.6 and 6.3: the players' README's screenshots, the package, Photon, one machine

Build of `cffb459` (6.6's screenshots), then with 6.3's changes deployed at 12:39. Instance 1 alone, its save (Auto Continue was on, so the game went straight into it, offline). Saves backed up first (`20261126-122859-readme-screenshots`); afterwards every save and `UserPrefs.dat` byte-identical to the backup.

| Step | Seen |
|---|---|
| Pause menu, Game Options | Host Multiplayer between Save Game and Exit to Menu, in no room (`images/pause-host-multiplayer.jpg`) |
| Settings, Mods tab (from the pause menu) | ModdingTools' part, then "Multiplayer v0.1.0" with Active, Player Name, Room Name (`images/settings-mods-tab.jpg`). The harness's right stick and d-pad did not scroll the list |
| Host Multiplayer pressed | "You are hosting this world. Other players can join it with the room name "E9E4B322"." with OK; the metre "Room E9E4B322 (1/10), You are the host" (`images/hosting-notice.jpg`) |
| Lorebook, Players tab | The host alone: room card "1 of 10 players", "You", name in the room, ping, "Host · you" (`images/players-tab.jpg`) |
| Exit to Menu, then the main menu | Host Game and Multiplayer between Load Game and Settings; the metre "Offline: in no room" (`images/main-menu.jpg`); the Host Game menu (`images/host-game-menu.jpg`); the Multiplayer menu with "No public rooms in USA, East right now" (`images/multiplayer-menu.jpg`) |
| 6.3: the build | `NexusMods\Multiplayer-0.1.0.zip` (1.7 MB): `BepInEx/plugins/Multiplayer/` with the six DLLs, README, CHANGELOG, manifest, icon and `images/` (seven); the same deployed into the game |
| 6.3: the game started with `[BepInDependency("TOTS.ModdingTools", "0.4.0")]` | "Loading [TOTS Modding Tools 0.4.0]", then "Loading [Multiplayer 0.1.0]", "Loaded TOTS Multiplayer!"; no dependency error |

Seen on the way, not this mod's: after Settings was closed with the pad's B (which closed the Lorebook too) the settings screen's "Restore Defaults (Y)" prompt stayed in the HUD's corner, also in the hosting and Players screenshots. The Lorebook's first visit to the Townsfolk and Encyclopedia tabs showed the game's tutorials.

Not seen: an install from nothing following the README (a clean game folder with the Nexus downloads), the README read by the user.

## 2026-11-26 — BUG-45: Multiplayer / Active off, one machine

Build of `ca4834c` with BUG-45's changes, deployed at 04:08 and 04:14. Instance 1 alone, its save (Auto Continue). Saves backed up first (`20261126-040841-bug45-active-off`) and restored after each run (the checkpoints written deleted); `Active` put back to `true`.

| Step | Seen |
|---|---|
| Start with `Active = false` | `Multiplayer / Active is off: no patch applied, so the game plays as it does without this mod`; "Not connecting"; the world loaded with the host's own hobbit (MrPlayer Tunnelly, at its saved place); none of the mod's save or player lines; no exception. |
| `multiplayer_save_contents` (first build) | It renamed the live hobbit after the second record (Balbo Smallburrow, a checkpoint then named after it): a record's player block was read with the game's `ReadSaveGame`, which without the transpiler also makes and names the player. Now read with `ReadVersionV2`: the name stayed MrPlayer Tunnelly. |
| A checkpoint with it off | The new save's `NetworkPlayerSaveData` block byte for byte the old one's (28,596 bytes); its records equal; the same block set. |
| `Active = true`, Continue (that checkpoint) | The host's hobbit MrPlayer Tunnelly; both records read (B's: 200 coins, its place); `multiplayer_host` hosted; no exception. |

**Not seen:** a joiner reading the records with the direct reader (the same reader, called from the same place); Steam.

## 2026-11-26 — 5.7: the settings in the Mods tab, and BUG-81, Photon, one machine

Build of `1fe14aa` with 5.7's changes (`Configs.cs`), deployed at 03:56, 03:58 and, with BUG-81's fix, 04:02. Instance 1 only, in its save (Auto Continue), alone; its config file backed up first and its values put back after (compared equal, the region key renamed).

| Step | Seen |
|---|---|
| The Mods tab before (pause menu, Settings, Mods; the page's objects read with `multiplayer_ui_tree`) | All 17 entries under "Multiplayer v0.1.0", labelled by their keys only, in bind order (Active, Transport, Player Id, ... the Debug ones last); no descriptions. The widgets fade in: a screenshot at once shows an empty page. |
| Start with `Fixed Region = Europe` in the file | `[Configs] Photon / Fixed Region is now Photon / Region: kept its value 'Europe'`; the file has `Region = Europe` and no `Fixed Region`; connected in Europe. |
| The Mods tab after (screenshot, objects) | Active, Player Name, Room Name, ... in the new order; Region a dropdown on Europe, Max Players labelled and on 10. |
| Max Players as a range (the first try) | The slider read "Camera Sensitivity", with no value: ModdingTools' slider looks for a child `Label` the game's slider lacks (`reference/MODDINGTOOLS.md`). Made a list (2 to 10), a dropdown: "Max Players", value 10. |
| Start with `Max Players = 12` in the file | 10 (not the list's first, 2). |
| `multiplayer_configure {maxPlayers: 4}`, then host | The room was made with 4 (`room.maxPlayers` 4): the entry's `SettingChanged` set the live `RealtimeConfig` (the control tool no longer does). `{maxPlayers: 11}` refused: "maxPlayers must be 2-10". |
| `multiplayer_configure {playerName: "Player Two"}` while hosting | The name sent at once by the tool, then a second later once more and `[RoomListings] ... host 'Player Two'` once. |
| BUG-81: a region change and a host with the pause menu open (time scale 0) | Before the fix, a region change then a host stalled after Photon's connect until the menu closed. After: `[RegionSwitch] Moving from USA, East to Europe` and `Connected in Europe` within seconds, then a room hosted, all at time scale 0. |
| Errors | None of the mod's in the log. |

**Not seen:** typing in the tab's text fields and picking from its dropdowns (the harness presses buttons only; `multiplayer_configure` sets the same entries); a second player in the room while the name changed.

## 2026-11-26 — 5.3 and 5.5 again: the Players tab in the Lorebook, Photon, one machine

The user asked for the Players panel to be part of the Lorebook, a tab. Build of `6eee9e4` with the overlay panel replaced by `LorebookPlayersPage` (deployed several times at 03:00–03:30 while the copies of the game's parts were fitted, last at 03:29). Saves backed up before the first run (`20261126-024823-players-panel`). A (instance 1) loaded its save offline and hosted with `multiplayer_host`; a test bot was the second row while the look was fitted, then B (instance 2) joined through the Multiplayer menu.

| Step | Seen |
|---|---|
| A in a room, pause menu (screenshot) | A fifth tab after Game Options: the Game Options tab tinted rose, the game's round medallion with the Fellowship icon over its gear; the Lorebook opened on its own first tab as usual. |
| The Players tab (screenshot) | "~ Players ~" in the options page's header; the players as option rows (person icon, hobbit's name); on the right two photo-frame cards: Room (E9E4B322; "2 of 10 players. The others join with this room name.") and Player (Bot_1; name in the room, ping); Remove and Remove and block under them in the game's small buttons. |
| Found and fixed while fitting | The copied tab and the prompt stayed invisible (their intros were copied at their start and never played): given the template's resting places and played when shown. The room code in the heading font was hard to read: the body font. A copied event pointing at a destroyed script threw: skipped. The marks were cut off in the rows: in the player card only. |
| Remove on the bot (screenshot) | The game's own warning prompt: "Remove Bot_1 from the room?", "Their game carries on offline in a copy of this world. Remove and block also keeps them out until you host again.", Remove / Remove and block / Cancel, Cancel selected with its A glyph. |
| The Lorebook's Back with the prompt open, then again | The prompt closed, the page stayed; then the pause menu closed. |
| Remove | The bot left in 0.5 s; the list showed one player. |
| B joins; B's tab (screenshot) | "2 of 10 players. Hosted by MrPlayer Tunnelly. Only the host can remove players."; no Remove buttons; the host's card marked Host. |
| A: Remove and block on B | "Balbo Smallburrow was removed and cannot join this room again." under the room on A; B's open page switched to "No room: This game has left the room: you are playing offline."; with the pause menu closed B showed the game's popup "The host has removed you from the room. You are now playing offline in a copy of their world." |
| B joins again | Refused: `JoinRefusal.Blocked`, "the host has removed you from this room". |
| Errors | None in either log. |

No save was written; the saves compared identical to the backup afterwards (18 of 18). A Townsfolk tutorial shown on A while the Lorebook was looked at was not saved.

**Not seen:** the away, watching a cutscene and in bed marks; three or more players; more than six (the smaller list); a gamepad in the tab; Steam.

## 2026-11-26 — 5.3 and 5.5: the Players panel and Remove (the first version, an overlay; replaced by the Lorebook tab the same day), Photon, one machine

Build of `f98d9bd` plus `PlayersPanel` and `HostPacketService.Remove` (deployed 02:48; the row's ping moved clear of Remove and the status cleared on a new question, deployed again 02:58). Saves backed up first (`20261126-024823-players-panel`). A (instance 1) loaded its latest save offline (`game_quickstart`) and was driven through its pause menu (`InGameCommon/KeyboardPause`, the Game Options tab and buttons with `ui_click`); B (instance 2) joined through the Multiplayer menu (`multiplayer_menu {press: join}`).

| Step | Seen |
|---|---|
| A in no room: Game Options | The button reads Host Multiplayer; pressed, A hosts `E9E4B322` and is told so (5.8 unchanged). |
| B joins; A and B: Game Options | The button reads **Players** on both. |
| A presses Players (screenshot) | The panel over the pause menu: "Room E9E4B322 · 2 of 10 players", "You are the host. The others join with this room name. It is not listed publicly."; MrPlayer Tunnelly (Player) host · you 226 ms; Balbo Smallburrow (Player2) 223 ms with Remove. |
| A: the pause menu's Back (`Lorebook/Back`) | The panel closes; the pause menu stays open on Game Options. |
| B presses Players (screenshot) | "Hosted by MrPlayer Tunnelly (Player). Only the host can remove players."; B's row marked you; no Remove on either row. |
| A: Remove on B's row (screenshot) | The question with Remove, Remove and block and Cancel, Cancel selected. Cancel: back to the list, nothing sent. |
| A: Remove, Remove | B's row "leaving"; on B "the host has removed this player from the room 'E9E4B322'. Leaving it."; A: "Player2 has left the room after being removed (0.5 s)", 1 of 10 players. B's open Players panel closed itself and its button read Host Multiplayer; with the pause menu closed B showed the game's popup "The host has removed you from the room. You are now playing offline in a copy of their world." and could save (offline). |
| B joins again (from inside the world) | Let in (a plain Remove), synced in 11.9 s. |
| A: Remove and block on B | B removed and told again; A's blocked list holds B's user ID. |
| B quits to the main menu and presses Join | Refused: "The host has removed you from "E9E4B322". You cannot join it again until they host it anew." in red in the Multiplayer menu; A: "Refusing Player2's join: they were removed from this room with block." |
| A leaves the room and hosts again; B presses Join | No block in the new room; B joined. |
| The rebuilt panel with a test bot as the second row (screenshot) | The ping clear of Remove. Removing the bot: it left in 0.5 s, no notice on A's screen. |
| Errors | None from the mod in either log (only the harness's startup script errors and the expected refusal). |

No save was written; the saves compared identical to the backup afterwards (18 of 18); A's config untouched.

**Not seen:** the away, watching a cutscene and in bed marks; three or more players; a gamepad in the panel; a removed game that does not leave; Steam.

## 2026-11-26 — 1.12: the joiner's wardrobe, Photon, one machine

Build of `d72bee9` plus `JoinerWardrobe`. Saves backed up first (`20261126-014159-1-12-joiner-wardrobe`). A (instance 1) loaded its latest save offline (Auto Continue) and hosted with `multiplayer_host`; that save holds a record of B's usual player ID, so B (instance 2) was given another player ID in its config for the run (a test aid, put back after) to be new to A's world. B's `Appearance Save` is an old autosave whose hobbit wears no shirt or trousers.

| Step | Seen |
|---|---|
| B joins from the main menu | New to the world: the new-game inventories given, then "joined a world new to this player: the wardrobe opens once the player is free in the world". |
| 1.8 s later (screenshot) | The game's wardrobe on its landing screen: Clothing, Appearance, Hobbit Name, B Close; B's hobbit in its own save's look (underclothes, as that save has it), the slots matching what it wears. |
| Clothing, Randomise Clothing, Back, Close | Closed after 29.7 s; B in the world in a shirt and trousers; "Sending this player's look (changed clothes)". |
| A | B's look known with the new wardrobe fingerprint (`7de2eeb9`); B's record on A with its hobbit. |
| B leaves and joins again (from inside the world, `force`) | Its record's look (`7de2eeb9`), `ownWasNew` false, no wardrobe. |
| Errors | None from the mod. |

No save was written; the saves compared identical to the backup afterwards (18 of 18), and B's player ID was put back.

**Not seen:** a joiner whose first moments are busy (a cutscene, the night) before the wardrobe opens; the wardrobe on Steam.

## 2026-11-25 — 1.12: Host Game, the main menu as unmodded, Photon, one machine

Build of `53b66c4` plus Host Game (TOTS_MCP `8584773` for the last check). Saves checked identical to the backup `20261125-202552-1-12-newgame` first. A (instance 1, ModdingTools' `Auto Continue Save` on), B (instance 2, off).

| Step | Seen |
|---|---|
| A starts | ModdingTools' Auto Continue loaded A's latest save **offline**: no room, no notice, `newGame` `Idle`. |
| B's main menu (screenshot) | Continue, New Game, Load Game, **Host Game**, **Multiplayer**, Settings, Credits, Quit. |
| B: Host Game (screenshot) | "Host Game": Your name, Room name, Password, the note, the two host toggles, **New Game / Continue / Load Game** in a row; on the right "Your room" (how the others join, what each button does, the main menu's own buttons offline) and the region line with Change region. |
| B: Host Game's Load Game (screenshot) | The game's Load Game page with a band at the top: "Host Game: the save you pick is opened to other players as the room "E9E4B322"." (`loadPageHosts` true). |
| Back (gamepad B), then the main menu's own Load Game | Band gone, `loadPageHosts` false on the plain page. |
| B: Host Game → Load Game → the first save (gamepad A) | "hosting room 'E9E4B322' for the save about to load (the Host Game menu's Load Game)", the room 2 s after the pick, the world 14 s after; once free, the game's popup "You are hosting this world. Other players can join it with the room name "E9E4B322"." |
| A joins from inside its offline world (`multiplayer_join {force}`) | Through the main menu (BUG-80's way), synced 15 s after the join; each lists the other, B the host. |
| B quit (A told "The host has left…"), B started again: Host Game → New Game, both cutscenes skipped (a test aid) | Armed by "the Host Game menu's New Game"; the opening over 32.1 s after it, hosted 1.0 s later, "Your new world is now hosted. Other players can join it with the room name "E9E4B322"." |
| A joins B's new world | Synced in 16 s; the story's fingerprint the same on both (`7821C1F7…`), the FTUE on on both. |
| The harness's `save_load {name, host: true}` on A (TOTS_Control rebuilt) | "quit to the main menu …, then Host Game's Load Game page → its button": A hosted "E9E4B322" with the popup. |
| Errors | None from the mod; B logged "m_Director destroyed!" twice at each cutscene skipped directly (the test aid), A "FMOD failed to initialize the output device" after a Windows audio device change. |

B's new game wrote an autosave (deleted with `save_discard_new`); the saves were then restored by hand, 18 of 18 verified, and compared identical after the last check.

**Not seen:** the bridge's `game_quickstart` hosting after Continue (built; this session's bridge was older), a hosted Continue that fails (its message), Host Game with no save (Continue greyed), Steam.

## 2026-11-25 — 1.12: New Game hosting its world once the game's opening is over (taken out again), Photon, one machine

**Taken out the same day at the user's request** (`BACKLOG.md` 1.12): a new game starts offline; to host it the player saves it and hosts it from the main menu's multiplayer menu (Host: Continue, Host: Load Game). The code below was reverted; what the run saw of the game's own opening still holds.

Build of `74a5433` plus 1.12 (one deploy for the run; a second changed only the hosting message's first line, "Your new world is open to other players." to "Your new world is now hosted.", and a log line, not seen in game). Saves backed up first (`20261125-202552-1-12-newgame`). First, offline on B, the game's own opening was watched: New Game → the intro cutscene (58 s, `Cutscene` state) → making the hobbit (`CharacterCustomisation`, three pages and a confirmation) → a second cutscene (about 90 s) → the quest `IntroCutscene` (`FFr_1544FD17`) complete and the player free at "A Warm Welcome" ("Talk to Orlo"), the FTUE still on (`IsFTUEComplete` false, the clock hidden and held). No moment in between is free.

| Step | Seen |
|---|---|
| A: the multiplayer menu (screenshot) | Three host buttons in a row, Host: New Game, Host: Continue, Host: Load Game. |
| A: Host: New Game | `newGame` phase `Waiting`, armed by "the multiplayer menu's Host: New Game"; no room. |
| B joins A's room name during A's intro cutscene | Refused: "No room named "E9E4B322" is open. Check the name … A host who starts a new game opens the room once the game's opening is over." on B's menu (screenshot, three lines under the host buttons). |
| A: the opening played through (both cutscenes in full) | `the opening is over (IntroCutscene complete, 265.4 s after the new game)`, hosting 1.0 s later, room `E9E4B322` 1.8 s after that; the game's popup "Your new world is open to other players. Other players can join it with the room name "E9E4B322"." (screenshot) over "A Warm Welcome". |
| B: Join | Loaded A's world 17 s after pressing (`Synced`); both list the other, each sees the other's hobbit; the story's fingerprint the same on both (`7821C1F7…`), the FTUE on on both, the tracker "A Warm Welcome: Talk to Orlo" on both; A's clock held (01/01/1390 10:30, not running), B following it. B's `newGame` stayed `Idle` (a join is a load, not a new game). |
| A talks to Orlo to the end of his dialogue | Both trackers "Enter your home", the same fingerprint (`C44FDE95…`); B applied 3 change lists (9 quest changes, 2 globals), no mismatch. |
| B (A still hosting `E9E4B322`): quit, start again, the main menu's own **New Game**, both cutscenes skipped | Armed by "the main menu's New Game"; the opening over 32.8 s after it, hosting tried 1.0 s later and refused by Photon (32766); B's popup "Could not open this world to other players: a room named "E9E4B322" is open already. Change the room name in the Mods settings." (screenshot); B played on offline. |
| Errors | None from the mod on either game (the expected 32758 of B's early join only). |

Each new game wrote an autosave of its own at its start (three in the run), deleted with `save_discard_new`; the saves were then restored from the backup by hand (the harness's tools had dropped with both games closed), 18 of 18 files verified, and A's `Auto Continue Save`, switched off for the run, put back (the file identical).

**Not seen:** a new game given up by going back to the main menu during its opening (the code's `Cancelled`), the pause menu's Host Multiplayer pressed during the opening, a joiner through the rest of the FTUE (A-01 carried its first step), Steam.

## 2026-11-25 — 5.4: chat, typed messages and speech bubbles, Photon, one machine

Build of `35e1e13` plus 5.4 (five deploys: the first saw everything below but the long bubbles, the next four fixed a long bubble's wrapping and height). Saves backed up first (`20261125-192105-before-5_4-chat`); no world save was written. A hosted with Continue (05th Summer 1390, the home's bedroom), B ("Player2", Balbo Smallburrow) joined through the Multiplayer menu's Join; the hobbits 1.7–2.7 m apart. Keys and text typed with `multiplayer_test_chat_keys` (Input System keyboard events: the real path from the chat key to the send). 1921×1080 on both.

| Step | Seen |
|---|---|
| B: Enter, "hello", W held 1 s, Enter | The field opened (`gameInputBlocked`, the game's actions limited to 0 devices), the hobbit moved 0 m while W was held, Enter sent and closed it; both logs "Balbo Smallburrow  hello" (the hobbit's name, A-17). |
| B typing (screenshot) | The field under the log, bottom left above the clock, "Typing a <i>reply</i> her\|" after a Backspace, the markup shown as typed. |
| B: Esc, then W held 0.6 s | Cancelled, no pause menu; then the hobbit moved 1.7 m (the game's input back). |
| A's own message | A bubble in the game's bark style over A's own hobbit, "Hello from the host" (screenshot), for 5 s. |
| B's message on A, hobbits 1.7 m apart, A facing B | The bubble over B's hobbit above its name tag (`raisedOverNameTag`), the log line under it (screenshots); a 104-character message wrapped onto three lines in a taller box, growing upwards (screenshot, the last deploy); a one-line one the game's one-line size (screenshot). |
| B's message behind A's camera | Log only (`hiddenWhileLiveBecause`: behind the camera). |
| B 6.3 m from A | Log only: "too far (6.3 m, bark range 4.0 m)". |
| Markup | "A <b>bold</b> test…" shown with its tags as typed in both logs (screenshot). |
| A sent a message while B was loading the host's world | B's log showed it after the join (replayed, live). |
| B plays a cutscene (`debug_cutscene_play`, the wolf head's fall) | The field cannot open, the log and a bubble of A's message hidden ("this game plays a cutscene or the night"). |
| B sends "!unknowncommand x" | In the history as a command; neither log nor bubble. |
| The log's fade | Gone 10 s after the newest message; back for 10 s when the world came into view after the join. |
| Errors | None from the mod on either game. |

**Not seen:** a villager's bark beside a chat bubble (none barked near the hobbits), the Mods tab's dropdown for `Chat Key`, Steam, a gamepad.

## 2026-11-25 — 5.10: the network metre's Off / On / Full with the ping, Photon, one machine

Build of `a362fff` plus 5.10 (two deploys: the second added the dark band behind the text and a slightly larger font). Saves backed up first (`20261125-153450-metre-5-10`); A hosted with Continue (05th Summer 1390), B ("Player2") joined through the Multiplayer menu's Join. 1921×1080 on both. Midway the "Unofficial patch" session, running at the same time, quit and relaunched A for its own test (A's process restarted at 15:47:45 with no crash), so A's part ended there and B's last checks ran with B offline; no save was written by either game (the save folder's newest file is from 2026-11-22), so nothing was restored.

| Step | Seen |
|---|---|
| A, On (the default), hosting | Top right: "Ping 214 ms / Room E9E4B322 (1/10) / You are the host", the number amber; the tale tracker (top left), the clock (bottom left) and the Inspect prompt (bottom right) uncovered (screenshot). Before the change the old metre sat over the tale tracker's title (screenshot, the first launch). |
| B starting, and at the main menu | "Not connected / Offline: in no room" while starting; at the main menu "Ping 216 ms / Offline: in no room" (Photon's round trip read out of a room). |
| B joined, On | "Ping 210 ms / Room E9E4B322 (2/10) / Host: Player"; `localPingMs` 210 against the 206 its published property had (Photon's own round trip, read live). |
| B to Full (`multiplayer_configure {networkMetre: Full}`, applied at once, no restart) | "Ping 221 ms / Room E9E4B322 (2/10) / Host: Player / State: JoinedRoom · connected · Photon / To the host, through the server: about 441 ms / · Player (host) 220 ms / · Player2 (you) 221 ms", on a faint dark band readable on the light wall (cropped screenshot). |
| A to Off | Only "Ping 215 ms" (screenshot). |
| Kept | Both config files held the new `Network Metre` value (`Off`, `Full`) after the change; put back to `On` afterwards. |
| B after A's game was restarted (the host gone) | The host-left notice, and the metre at once "Ping 217 ms / Offline: in no room / State: Connected · connected · Photon", drawn above the notice (screenshot). |
| B's pause menu (Lorebook) | The metre's corner is free of the Lorebook's tabs and pages (screenshot). |
| B in a cutscene (`debug_cutscene_play`, the gate's establishing shot) | The metre hidden (screenshot). |
| Errors | None from the mod on either game. |

**Not seen:** the Mods tab's dropdown itself (the setting was changed through the same config entry), Steam (a Steam host's "Hosting", a client's ping to its host), a 4K screen, photo mode, the night (hidden by the same flag as the cutscene).

## 2026-11-25 — BUG-50's fix moved into the UnofficialPatch mod, one game

Build of `c0165f3` with `GuideBird_Patches` moved out of `Multiplayer.dll` into the new `UnofficialPatch.dll` (`UnofficialPatch/`), both deployed. Continue (05th Summer 1390, hosting a room), then `POST /saves/load` of the same save (quit to the main menu, load). No save written.

| Step | Seen |
|---|---|
| Plugins | "Unofficial Patch 0.1.0 loaded"; no "(BUG-50)" line from the multiplayer (its copy gone). |
| The reload | "[Unofficial Patch] [GuideBirds] 20 of the 20 guide birds were destroyed with an earlier world; the game's bird pool is made again." **No exception** in the whole log. |

**Not seen:** UnofficialPatch with the multiplayer removed (the patch has no reference to it); the two smaller guards firing.

## 2026-11-25 — BUG-80: a client loads the host's world from the main menu, Photon, one machine

Build of `d0bf23f` plus BUG-80's fix (two deploys: the first counted the main menu as up 0.1 s after the quit, before the old world had started to unload, because the menu's page shows at once; the second also waits for the old world's scenes to unload). A hosts with Continue (05th Summer 1390); B loads the same save alone, then joins from inside it. No save written.

| Step | Seen |
|---|---|
| **A forced join from inside a world** (`multiplayer_join {force}` on B) | B: "This game is in a world: quitting to the main menu…", the quit kept the room ("staying in the room"), "The main menu is up 1.9 s after quitting this game's world; loading the host's world from it", the world loaded, synced 12.4 s after the join (10 parked packets replayed); each game showed the other's hobbit. **No exception** on B (the same join before the fix: 981). First build: also none, with the load started 0.1 s after the quit. |
| **A 4.2 resync** (`multiplayer_test_resync {mode: now}`) | B left and rejoined the room, the banner "Out of step with the host. Reloading the host's world…", the main menu up 1.8 s after the quit, synced 12.1 s after the rejoin, the banner hidden at the load. No exception. |
| **A 4.4 reconnect** (`multiplayer_test_drop {seconds: 5}`) | Photon timed B out ("Connection lost", Photon's own error line), the banner "Connection lost. Reconnecting…", rejoined after 1 try and 4.9 s, "Reconnected. Loading the host's world…", the main menu up 1.8 s after the quit, synced 12.2 s after the rejoin, the banner hidden. No exception. B in the world beside the host's hobbit afterwards (screenshot). |
| Errors | None from either game's code on B; A none. Both logs carry TOTS_Control's own "Script error (…Job): Start() can not take parameters" lines (the harness's). |

**Not seen:** a client leaving the room on the way to the main menu (it stays in the main menu, by the code), the main menu not coming within 120 s, a join while the client's own world is still loading (now asked only once it has loaded), Steam.

## 2026-11-25 — BUG-50: the game's guide birds after a world load, Photon, one machine

Build of `773c73e` plus `Patches/GuideBird_Patches.cs` (one deploy, then a rebuild with unused counters removed). Saves unchanged (no save written in either run).

| Step | Seen |
|---|---|
| **Without this mod** (the `Multiplayer` plugin folder moved out of `plugins`; ModdingTools, TOTS_Control and the content mods kept) | A loaded a save (05th Summer 1390, the home): no exception. `POST /saves/load` (quit to the main menu as the Lorebook does, then load): 18 `NullReferenceException`s, all `Animator.SetInteger` in `NavigationBird.Initialise` from `GeneralPool.Get` in `NavigationIndicator.TurnOn` (from `NavigationTracker.ScriptUpdate`). The game's own: its static bird pool hands out birds destroyed with the earlier world. |
| **With the fix**, the same load, quit and load | First load: nothing. Second: "[GuideBirds] 20 of the 20 guide birds were destroyed with an earlier world; the game's bird pool is made again (BUG-50)", no exception; a `NavigationBird(Clone)` out under `BirdPoolingManager`, 5 m from the player. |
| **A client's forced join from inside a world** (A hosted from that world with `multiplayer_host`; B loaded the same save alone, then `multiplayer_join {force}`) | B synced 12.7 s after the join; its bird pool was made again the same way (the in-place load reloads `StreamingWorld` too); no guide-bird exception. B logged 981 other `NullReferenceException`s from its old world as it was replaced (963 `NPCDialogue.IsInDialogue` from `NPCMovement.LateUpdate`; `GrowthMedium.get_Medium` 6, `MysteryFishable` 6, `MapLocationRequester.Run` 4, `PinnedTaskTrackerUI` 1, `BuySellActivator` 1), all in the first seconds of the load: recorded as BUG-80. A logged no exception after its reload. |

**Not seen:** the two smaller guards (an indicator before its graph node, a bird's stale turn) firing: neither happened in these loads; a 4.2 resync and a 4.4 reconnect (they load the same way as the forced join); Steam.

## 2026-11-25 — A-13: everyone goes to bed to end the day, Photon, one machine

Build of `6129c6a` plus A-13 (one deploy). A hosts with Continue (05th Summer 1390), its `Everyone Goes To Bed` switched on through `multiplayer_configure`; B opens the multiplayer menu, ticks "Everyone goes to bed to end the day" (its own setting, which a client's game ignores) and joins. Saves backed up first (`20261125-113626-a13`), A's transport Photon with no test bot (as it was).

| Step | Seen |
|---|---|
| **The menu** (B, main menu) | The new toggle under "List my room publicly when I host", the host buttons moved down to make room; pressing it: "[x] Everyone goes to bed to end the day" and the status line "In worlds you host, the day will end when every player has gone to bed." (screenshot). |
| **The join** | B's `night.rule` "everyone in bed (G-19)" from the host's clock (`hostRule` true), 0 of 2 in bed on both. |
| **Night 1: the host first** (A's clock set to 8:30 PM; A `sleep`) | A's page "Waiting for the others to go to bed (1 of 2 in bed)...", the clocks running (9:09 to 9:33 PM); B logged and toasted "Bedtime: MrPlayer Tunnelly is in bed. The day ends when everyone is in bed (1 of 2)." (gone by the screenshot 10 s later). B `sleep`: its confirmation started the night on both, plans 249 ms apart ("everyone is in bed"), both woke 06th Summer 6:00 AM, each at a bedside spot of the one bed (0.7 m apart); only A autosaved. A waited 23 s. |
| **Night 2: the client first** (B `sleep`) | B's page "(1 of 2 in bed)" (screenshot); A toasted 2.0 s after B's confirmation: the game's own toast at the top of the screen, title "Bedtime" with its icon, "Balbo Smallburrow is in bed. The day ends when everyone is in bed (1 of 2)." (screenshot). |
| **The rule switched off while B waited** (A `multiplayer_configure {everyoneToBed: false}`) | B at once: "The host's rule is now the host's bed (A-13): no longer waiting in bed", told the host it was up, its page "In multiplayer the host ends the day: you will sleep when the host goes to bed." with Confirm greyed (screenshot), toast "Ending the day: The host changed it: the day now ends when the host goes to bed." A `sleep`: G-23's night at once, B from its page into it ("the host's bed (from its own bed's page)"), warped to its bedside spot, plans 242 ms apart, both woke 07th Summer 6:00 AM. |
| **The rule switched off while A waited** (rule on, B warped to the garden, A `sleep` and waiting, then off) | A: "The room's rule is now the host's bed (A-13) and the host waits in bed: its bed ends the day now"; B warped from the garden beside A's bed and into the night 222 ms after A's plan (12 ms after B got it); both woke 08th Summer 6:00 AM. B toasted for each of the two changes. |
| **Midnight, B in bed and A up** (rule on, A in the garden at 11:35 PM, B `sleep` and waiting) | At midnight A's game passed out ("the host passed out (midnight)"), A where it stood, B from its bed ("bed"), plans 256 ms apart; both woke 09th Summer 9:00 AM (the pass-out's hours), A beside the bed (the game's pass-out rule), B where its bed put it. |
| Errors | None from the mod (only TOTS_Control's own "Start() can not take parameters" at startup, as every run). |

**Not seen:** a player leaving or joining while another waits in bed, more than one client, beds in different rooms, Steam. Names in the night's log lines carry the name tag's `<noparse>` wrapping (the toast shows them as plain text).

**After the run:** both games' `Everyone Goes To Bed` back off; the night autosaves discarded, `save_restore {20261125-113626-a13}` (verified 18/18 identical); A's transport left as it was (Photon, no test bot; the file now has the new entry, so not byte-identical).

## 2026-11-25 — A-14: background villagers and animals; BUG-79, Photon, one machine

Builds of `cca85c7` plus A-14 (four deploys: the first; the 0.1 s send rounds and a background villager's activity runner held; every pool instance's runner held; BUG-79's fix with the runner check in `multiplayer_background`). A hosts with Continue (05th Summer 1390), B joins from the multiplayer menu. Saves backed up first (`20261125-033221-a14`), A's transport switched to Photon with no test bot.

| Step | Seen |
|---|---|
| **The pool** (`multiplayer_background` on A alone) | 65 instances (24 background hobbits, the rest ducks, swans, sheep, pigs, ponies, chickens); 17 in use around the home (13 animals, 4 hobbits) from 9 of 30 spawners. |
| **A join** | B's pool fingerprint equal to the host's (`5b227f9e`, 65); B skipped 45 spawns of its own and showed the same 17 instances at the same places, within 0.0-0.2 m of the host's newest place (the 0.3 s of playback). |
| **Animation** (B walked to the sheep) | The sheep's grazing blend substate played on B as on A (`blendsStarted` 2 each), positions within 0.02 m. |
| **A client far away** (B warped to the village square, 87 m from A) | The host's spawners near B raised their priority for B (995, later 3,839 times) and placed 33 more around B (50 in use: 24 hobbits, 26 animals); B showed all 50 (screenshot: background hobbits around B in the square, one saying a bark). The pool's relocations kept the instances near B (thousands of candidates kept). |
| **A chicken and B's hobbit** (B ran into two chickens) | The host's chickens took B as the nearest hobbit for their avoidance (16, later 26 decisions) and B saw them move away; no startle (flight) was triggered. |
| **The host's map open** (a state that freezes AI movement in single player) | A chicken walked on and the packets went on. |
| **B left** | B put the host's 50 back and its own spawners placed 48 at once (`ownOut` 48). |
| **B joined again from inside its world** (`multiplayer_join {force}`) | B put its own 48 back as the join began and showed the host's 50 after the sync. **First and second builds:** a `NullReferenceException` every frame on B after the sync (`TravelToMapLocationActivity.Update` from `NPCActivityRunner.ScriptUpdate`, about 2,600 in 30 s). The runner scan (third build) showed it was not a background instance but 14 named villagers left out of the primary pool by the old world, running their old activities, while B had only 1 of 15 villagers out: **BUG-79**. **Fourth build:** "14 villager(s) the previous world left out of the pool put back", 15 villagers out on B, no exception after the sync, no runner of a pool instance with activities. |
| **A night** (A `debug_next_day`, B's night followed) | Every game's background was put back at the date change and refilled after it: 17 in use on each, all 17 shown on B, no timeout. |
| **Cost** (`multiplayer_perf` on A, B in the village, 50 in use) | First build: `BackgroundState` 3.7 KB/s in 30 packets a second (a packet a frame); with the 0.1 s rounds: 3.4 KB/s in 8.9 packets a second (381 bytes each). The code's own time 0.13-0.15 ms a frame on the host, 0.07-0.09 ms on B. |
| Errors | None from the mod after the fixes. A's first load of the run logged 111 `NavigationNodeIndicators.SetVisibility` exceptions (BUG-50); B's forced rejoins logged the old world's own exceptions while it was replaced (BUG-50's in-place swap). |

**Not seen:** a chicken's startle (flight) caused by B, the herding quest, a client greeting an animal, a background villager's prop on a client, two clients, Steam.

**After the run:** the night's autosave discarded, `save_restore {20261125-033221-a14}` (verified; `UserPrefs.dat` put back); A's transport put back (it was unset before the run; the file now holds the defaults, Photon and no test bot, not byte-identical).

## 2026-11-24 — A-01's end: step counters, steps the clock does, story barks, the journal, Photon, one machine

Builds of `201778b` plus the rest of A-01 (four deploys: the first, the steps report, BUG-78's fix, the acting player's counts). A hosts with Continue (05th Summer 1390), B joins from the multiplayer menu. Saves backed up first (`20261124-132750-a01-steps`), A's transport switched to Photon with no test bot; saves restored between runs.

| Step | Seen |
|---|---|
| **What the story has** (`multiplayer_quests {steps: true}`) | 106 step counters (all in `Tales`): counting steps (fish, picks, planting, watering, cooking, items acquired, decorations) and flags (a quest's letter sent, `QuestBehaviourSendMail`); 29 day-wait steps; 342 story barks without immediate reuse, of which one completes its step when heard (`Dlg_22A97161`, one bark), the others play while their step is active. |
| **A counting step across both players** (A starts `DOC_Herbs_HasItem`, 3 herbs, out of story order) | The host's activation count (1 herb already in its bag) on both; B's herb (`debug_give`): told, the host's total 2 on both; A's herb: 3, the step completed on both and the next (its dialogue) active, fingerprints equal. |
| **A client's change reaching the total** (`SAM_Invitations_HasItem`, 2 meals; B gets 2 meals) | B told +1 twice; the host's total reached 2 and the host completed the step as B ("the step's 2 reached: completed"), its follow-up (the meal invite) left to B; B's own request for it refused `gone` (done). |
| **A day-wait started by B, the host's next day** (B starts `HHI_Prelude_Delay`; A `debug_next_day`) | First build: completed as B, but the HHI letter reached both players' mail (**BUG-78**: the host's `QuestBehaviourSendMail.QuestUpdated` sent it too) and, once fixed, B's twice (B's own letter-sent count was skipped as "another player's", since the host's change list arrives as the host's world action). Final build: the host's date change completed it as B, the letter (`Mail_HHI_Intro_Hobs_1`) in B's mail only, once; the host's letter-sent flag 1, told by B; stories equal. |
| **The story bark** (`Dlg_22A97161` started on A) | The game cancelled it at once (its tale is not active in this save): not seen. |
| **The journal** (B's record had none) | B new to it: empty (the host's 158 items), sent to its record (0); a carrot made it 1 on B and in its record; B left and joined again: "This player's ItemReceivedLookup from the host's record: 1 item(s) (the save's, the host's, was 158)". |
| Errors | None from the mod. B's forced join from inside a world logged the game's own `NullReferenceException`s of an in-place world swap (`MysteryFishable`, `GrowthMedium`, `BuySellActivator`: BUG-50's pattern). |

**Not seen:** the story bark, a counting step with two counters, a time-driven step whose starter left, the harness's real fishing or picking for a counter (the counters were driven by `debug_give`), Steam.

**After the run:** autosaves of the nights discarded, `save_restore {20261124-132750-a01-steps}` (17 of 18 unchanged, `UserPrefs.dat` put back); A's transport and test bot put back by hand (the harness had dropped out; the file is not byte-identical to before the run, the game may have rewritten it).

## 2026-11-24 — A-01 second slice: the household's quest items, Photon, one machine

Build of `3ea7380` plus the quest-items watch (`QuestItems.cs`, `StorageMove` op `Taken`) and the new tools. A hosts with Continue (05th Summer 1390), B joins from the multiplayer menu. Saves backed up first (`20261124-120227-a01-player-conditions`), A's transport switched to Photon with no test bot.

| Step | Seen |
|---|---|
| **Which story scripts read the player** (`multiplayer_quests {scripts: true}` on A, alone) | 7,925 scripts scanned, 318 read or change the player's own state; 316 inside dialogues (120 `CurrentRelationshipLevelWithNPC`, the club levels, the reward checks, 3 hand-in takes...), 2 in the quest flow: `TryReplaceCostWithRewardInInventory` for `Cost_ONB_MathomSwap` and `Cost_HHI_ForkSwap`. The same counts as the build's compiled scripts (`ArticyScriptFragments`), so every raw script is in the build. |
| **The story's item costs** (`multiplayer_quests {questItems: true}`) | 45 costs, 13 taken from the Quest inventory (bowls, tongs, spiky sticks, Noakes' trousers, three packages, the Mathom, the fork), the rest from the backpack. |
| **The host gets a quest item** (A `debug_give` Lost Mathom Package) | On B under the same ID (2213) at once; B's `check` of `Cost_LOP1_PackageForRollo` true. A's log: "1 new Quest_LOP1_Package into the Quest (changed here): told." |
| **A client's script takes it** (B `multiplayer_test_quest_cost {take}`) | Gone on A: "Done here for Player2: 1 quest item taken from the Quest by the story" (0.49 s). |
| **The story's swap on the host** (B `debug_give` Hobson's fork, then A `swap` `Cost_HHI_ForkSwap` / `Reward_HHI_Completion_Fork`) | The fork (B's ID 4294967439) reached A; A's swap took it out and put the decoration into the Storage; B applied both (Quest empty, `Quest_HHI_Fork_Decoration` in its Storage). |
| **The real flow on B** (the save's LOP1 quest active) | B picked up the lost package (G-13's pick; A had it at once, 4294967440), the story moved on (the label dialogue forced on B, played there), B took it to Fosco: the gift screen; a pick without confirming left A's copy (held); the Gift button took it out on A; Fosco's dialogue went on and its reward (the Long Candlestick) reached the Storage on both; the story equal on both (`7D3D7953756E01BB`), the Quest inventory empty on both. |
| **A rejoin** (A gives 3 spiky sticks; B leaves and joins again from inside the world) | B's Quest inventory the host's (2215-2217); the watch took a new baseline and told nothing. |
| Errors | None from the mod in either log (BUG-67's detector errors on B, the harness's own job scripts' warnings). |

**Not seen:** two players handing in one item at the same moment, `QuestTakeQuestCostsItemsOnActivate`, a pick-up quest activity, a client's own fresh join (the rejoin was from inside the world), Steam.

**After the run:** no save written; both quit, `save_restore {20261124-120227-a01-player-conditions}` (17 of 18 files unchanged, `UserPrefs.dat` put back), `game_transport {restore: true}` (byte-identical).

## 2026-11-23 — BUG-70: forage spawners switched by the game's conditional actions; BUG-77, Photon, one machine

Builds of `7bd97ed` plus BUG-70's trace, then its fix (three deploys: the trace, the fix, the area found before the read). A hosts with Continue (05th Summer 1390, the save of `20261123-224138-bug70`), B joins from the main menu. Saves backed up first (`20261123-224138-bug70`), A's transport switched to Photon with no test bot.

| Step | Seen |
|---|---|
| **The trace on A's load** (`multiplayer_forage {events: true}`) | The three Butterfly Cups spawners (World_2_2 #392, World_3_1 #247, World_3_2 #408) are driven by a conditional action (`EnableForageableSpawnerAction`, condition `IsDayPeriodCondition` Night): made at the load (spawning off, the location `RemoveAll`), so the read hid item 1127 although the save had it shown. So by day a reload hides them on any game, at night a reload switches them off and on again, each game by its own clock. Quest packages (LOP1, LOP2) are conditional spawners too. |
| **First fix, the Night switch** (A's `debug_time 21:59`) | A switched #247 on (forced refresh) and announced it; B kept its own switch as the flag only and took A's refresh: every area equal. |
| **B away (the Green Dragon) and back at night** | World_2_2 differed: #392 hidden on A (switched on, not due: the game leaves it hidden) and shown on B. The trace (each location's instance and state) showed why: on B's reload the game made and **started** the conditional action before the scene's streamed state was read, when the object had no streamed scene yet, so this mod could not tell the area and let the game's switch run; it set the new location's state to Refresh before the read, and the read queued a refresh that showed the item. Fixed: the area is found from the object's Unity scene path (the streamed scene's key). |
| **A join by day** (final fix; Join pressed as the menu opened) | Joined (BUG-77 fixed: B's log "Waiting for the lobby join (the room list) to end before the room operation."; before the fix the same Join failed with "client state: JoiningLobby"). B's join load counts as a replica (switches kept as flags, load refreshes skipped): every area equal. |
| **A join at night** (A at 9:59 PM before B joined) | B kept 12 switches as flags and skipped 159 load refreshes; World_2_1, 2_2, 3_1, 3_2 equal spawner by spawner. |
| **B away and back at night** | At the Green Dragon (World_1_2, 1_3, 2_2, 2_3, 3_2, 3_3) and back home: every area equal, World_2_2 #392 hidden on both. |
| **A shared night** (midnight: both passed out, G-23; the harness's bed approach failed on the story prompt by the bed, known) | Both woke 06th Summer 9:00 AM; every area equal (Butterfly Cups hidden on both by the host's Morning switch). |
| **B away and back by day** (BUG-70's own repro) | Every area equal at the Green Dragon and back home. |
| **A client deciding areas later** (A's `hostStreamsForRemoteHobbits` off, B rejoined, Night, B to the Green Dragon) | B claimed and came to own World_1_2, 1_3, 2_3, 3_3, then ran what it had skipped (309: load refreshes, World_3_3 #161 Butterfly Cups switched on and refreshed) and announced 99 refreshes. A warped there and took the areas over: every area equal. A's setting put back. |
| **The final build alone** (trace volume) | A world load recorded 9 spawner events (switches only); `multiplayer_forage {trace: true}` turns the detailed events on and `false` off. |
| Errors | None in either log. |

**Not seen:** a season change, a quest switching a spawner, a Steam room.

**After the run:** A's autosave of the night discarded and `save_restore {20261123-224138-bug70}`; `game_transport {restore: true}`.

## 2026-11-23 — public rooms, the room list and regions (5.9 part 3), Photon, one machine

Build of `0120fb7` plus 5.9 part 3 (deployed 20:44, again at 20:49 with BUG-76 fixed, the live listing state in the status and the Russian regions), A hosting "Continue" (its Auto Continue: it hosted privately before the menu could be used, so its listing was changed with `multiplayer_configure {publicRoom}`), B at the main menu, the menu driven with `multiplayer_menu`. Saves backed up as `20261123-204503-5_9-part3` and restored (verified); both configs' test password and public flag put back, A's transport restored (the file differs from before only by the new `Public Room` entry and the region's new description).

| Check | Result |
|---|---|
| B opens the menu, A private | "Looking for rooms…", then browsing (Photon's lobby joined) and "No public rooms in USA, East right now. A room shows here when its host has "List my room publicly" on." (screenshot). |
| A goes public while hosting | B's list showed "E9E4B322 (host: Player)", "1/10", within about a second; A's room `isVisible` true. First build: A's game threw `NullReferenceException` in `PlayerManager.OnPlayerPropertiesChanged` at each listing change (and B's at one, in the room): BUG-76, a room's property change taken for a player's; after the fix no exception on either game. |
| A sets a password while hosting | B's row "1/10, password" at once. |
| B picks the room with no password | ""E9E4B322" needs a password. Type the host's password and press Join.", the cursor in the password field, no join. |
| B's region picker | "Measuring each region's ping…", then 17 regions with pings within 8 s (Australia 32-43 ms first, South Africa about 383 ms last; Russia and Russia, East, missing from the table in the first build, shown after the fix), "Chinese Mainland not offered" greyed, USA, East marked current (screenshot). |
| B picks Australia | "Moving to Australia…", disconnected and connected in `au` with no restart, the list empty ("No public rooms in Australia"), the region line "Region: Australia (32 ms)". A join by name: "No room named "E9E4B322" is open. Check the name with the host, that their game has a save loaded and the same region (Australia)." |
| Back to USA, East through the setting (`multiplayer_configure {region}`, the Mods tab's path) | The connection moved at once; A's room back in B's list. |
| B picks A's room with the password | Joined from the lobby, A's world loaded and synced; A listed Player2 and its hobbit. |
| A goes private with B in the room | The room unlisted (`isVisible` false), B stayed synced, 2 players. |
| A private, B (restarted) | A's room not in B's list; B joined by name with the password and synced. |
| B: room B-PART3, List my room publicly, Host: Continue (from the lobby) | `[x]` and "Rooms you host will be listed…"; the menu closed keeping the lobby, `Creating room : B-PART3`, created and listed (`isVisible` true), B's save loaded as its host. |
| Logs | After the fix, no exception on either game. |
| Not seen | A public room found by a third game while B hosted (two copies only), a full or other-version room in the list, more than seven rooms (paging), Ping again, a region chosen in a room and applied later (`RegionSwitch.Pending`), the pause menu's Host Multiplayer with a public room, a gamepad, Steam's room list (written, never run). |

## 2026-11-22 — room passwords (5.9 part 2), Photon, one machine

Build of `f26085d` plus 5.9 part 2 (deployed 23:27), A hosting "Continue" (its Auto Continue: it hosted before the menu could be used, so its password was set with `multiplayer_configure {roomPassword: "mellon"}`, which the host reads at each join), B at the main menu, the menu filled and pressed with `multiplayer_menu`. Saves backed up as `20261122-232718-5_9-part2`; no save was written (`save_discard_new`: none), restored (**restore succeeded**, only `UserPrefs.dat` differed); A's `Transport` put back (the file differs from before only by the new `Room Password` entry, emptied again; B's emptied too).

| Check | Result |
|---|---|
| B: the menu | Your name, Room name, Password (placeholder "None"), the note on the region and the optional password, Join, Host: Continue, Host: Load Game, Back (screenshot). |
| B joins with no password | "The room "E9E4B322" needs a password. Type the host's password and press Join." in red, the cursor in the password field (`passwordSelected`), B left the room. A: `Refusing Player2's join: this room needs a password.` |
| B joins with "melon" | "Wrong password for "E9E4B322". Check it with the host and try again.", the cursor in the field. A: `Refusing Player2's join: wrong password.`; A's status `password {set, refusedMissing 1, refusedWrong 1}`, `joinsRefused 2`. |
| B joins with "mellon" | A: `Player2 gave the room's password.`; B synced in 12.6 s, A's world loaded, A's hobbit beside B's. |
| A spawns the test bot | `Bot_1 gave the room's password.` (the bot offers the host's own entry), snapshot sent. |
| Logs | No exception on either game. |
| Not seen | A hosting from the menu's Host: Continue with the password typed there (the same entry; A hosted through Auto Continue), the pause menu's notice with a password, a gamepad, Steam. |

## 2026-11-22 — the multiplayer menu (5.9 part 1), Photon, one machine

Build of `84b3b2c` plus 5.9 part 1 (deployed 22:16, again at 22:20 with the look and the name fixed), A hosting "Continue", B at the main menu. The menu opened with the Multiplayer button (`ui_click`), filled and pressed with `multiplayer_menu`. Saves backed up as `20261122-221713-59-menu`; no save was written (`save_discard_new`: none), restored (**restore succeeded**, only `UserPrefs.dat` differed); A's `Transport` put back (byte-identical).

| Check | Result |
|---|---|
| B: Multiplayer | The menu over the main menu: Your name (Player2), Room name (E9E4B322), the Photon region note, Join, Host: Continue, Host: Load Game, Back (screenshot). First build: the "panel" sprite taken from the game's popup was an ornament and the labels sat under the fields; second build: a plain paper panel with an ink outline, readable. |
| Join "nosuchroom" | "No room named "nosuchroom" is open. Check the name with the host, that their game has a save loaded and the same region (USA, East)." on screen; the menu stayed open for another try. |
| Name Bilbo, room E9E4B322, Join | B joined and loaded A's world ("Joined. Waiting for the host's world…", the menu closed with the front end). First build: the room still listed B as Player2 (the config saved, the connected player's name not sent); second build: A's log `received a sync request from Bilbo`, both games' player lists Bilbo. |
| B exits to the menu: room E9E4B322-B, Host: Continue | The menu closed, the game's Continue ran: `Created and Joined room: E9E4B322-B`, B's save loaded as its host. |
| Logs | No error from the mod on either game. |
| Not seen | Typing with the keyboard (the harness fills the fields), Host: Load Game, a refusal by the build check shown in the menu, a gamepad, Steam; the dark veil did not show in the screenshots (the panel did). |

## 2026-11-22 — hosting from the pause menu (5.8), Photon, one machine

Build of `b408425` plus A-15, A-16 and 5.8 (deployed 21:11, again at 21:19 with the refresh while the page is open). The pause menu opened with `InGameCommon/KeyboardPause`, its Game Options tab and buttons clicked with `ui_click`. Saves backed up as `20261122-205138-a15-emotes`; no save was written in the session (`save_discard_new`: none), restored at the end (**restore succeeded**, only `UserPrefs.dat` differed); A's `Transport` put back (byte-identical).

| Check | Result |
|---|---|
| A loads a save (it hosts, as a load does): Game Options | No Host Multiplayer (in a room). `Added Host Multiplayer to the pause menu's options`. |
| B joins: Game Options | No Host Multiplayer on B (in a room). |
| A quits | B: "The host has left…" (4.3a), OK. |
| B: Game Options | "Host Multiplayer" after Save Game, in the page's own style (screenshot). |
| B presses it | The pause menu closed; `Hosting room 'E9E4B322' from inside the world`; B's item counter `slot 0 … next 2213 (was 4294967439)`, above A's highest slot-0 ID (#2212); "You are hosting this world. Other players can join it with the room name "E9E4B322"." (screenshot). |
| A starts again (Auto Continue) | Its load could not create the room (32766) and went offline. A: Game Options shows Host Multiplayer; pressed: "Could not open this world to other players: a room named "E9E4B322" is open already. Change the room name in the Mods settings." (screenshot). |
| A exits to the menu and joins B's room | A loaded B's world, standing where its record there says (its place when it left the first room); slot 1 from B; `multiplayer_item_ids` on A: `ok`, no ID in two places (A's 143 new items above B's old slot-1 items). |
| Second build: B on Game Options, in A's room, when A quits | `Shown while the page is open` (the button came up without reopening the page). |
| Logs | No error from the mod on either game. |
| Not seen | The gamepad's navigation through the button, a host whose transport is not connected, Steam, a save written by the new host with the old host in the room. |

## 2026-11-22 — other players on the map (A-16), Photon, one machine

Build of `b408425` plus A-15 and A-16 (deployed 21:00, again at 21:04 and 21:07 for the name label), A hosting "Continue", B joining. The map opened and closed with `multiplayer_map` (the game's `InteractionGameState.OpenMap`). Saves as in the A-15 run.

| Check | Result |
|---|---|
| B at the Green Dragon, A opens its map | A: `Map: shows Player2's hobbit`; marker shown at (-243.4, 283.7), the place B's position gives, facing 90 as B; off screen at the map's opening zoom. |
| B warps 30 m from A's home, A's map still open | The marker moved there without reopening (shown = expected (200, -266.7)), facing as B's hobbit; on screen, tinted blue, "Balbo Smallburrow" under it (screenshot). |
| B opens its map | A's hobbit at the home ("MrPlayer Tunnelly", green), facing 229 as A. |
| B leaves while A's map is open | A's marker gone (`markers: []`), A's own marker unaffected. |
| A opens its map, then B joins | B's marker came on as B's hobbit was made. |
| Name label | First build: pale (the map panels' font material); switched to TextMesh Pro's default font, dark ink: reads, lightened by the map's paper wash like the villagers' portraits. |
| Logs | No error from the mod on either game. |
| Not seen | More than one other player, the map from the Lorebook, zoom and pan by hand, a hobbit indoors or in a cutscene. |

## 2026-11-22 — emotes (A-15), Photon, one machine

Build of `b408425` plus A-15 (deployed 20:55), A hosting "Continue" (Player's Home, morning), B joining. Emotes played with `multiplayer_test_emote` (what the emote wheel's `StartEmote` runs). Saves backed up as `20261122-205138-a15-emotes`; no save was written (`save_discard_new`: none).

| Check | Result |
|---|---|
| B: Greet | A: `Remote hobbit Player2: emote GreetEmote (#1)`; the wave on screen in A's bedroom; `multiplayer_emotes` on A: started 1, ended with B's. |
| B: Sit, both outdoors | A: B's hobbit (Balbo Smallburrow) sitting on the grass in A's window; `playing: SitEmote` on A while B's played. |
| B walks 1.4 m | The emote ended on B (the animator's own can-move rule) and on A (`playing: null`). |
| A: Laughter, then Sit mid-way | B: `emote LaughterEmote (#1)`, then Sit (#2) in its place. |
| A: the wheel's stop | B's copy of A's Sit ended. |
| Logs | No error or exception from the mod on either game (only TOTS_Control's own `Start() can not take parameters` at startup). |
| Not seen | The emote wheel's screen itself, a dialogue's or gift's emote on a remote hobbit, the emote's sound remotely, a joiner arriving mid-emote. |

## 2026-11-22 — festivals (A-10), Photon, one machine

Build of `cb7be9c` plus A-10 (deployed 20:07, again at 20:12 with the leave fix below), A hosting "Continue" (05th Summer 1390, 9:50 AM), B joining. The Bywater festival's quests started on A with `multiplayer_test_quest`, out of story order (its components are in the always-loaded `Tales` scene: `multiplayer_festival` listed the same three on both games). Saves backed up as `20261122-200727-a10-festival` and restored at the end (**restore succeeded**; only `UserPrefs.dat` differed); A's `Transport` put back (byte-identical).

| Check | Result |
|---|---|
| A starts `FBF_Festival_Begin` (`FFr_04F47BFF`: Evening, Dry) | Both: festival on, 7:00 PM, Dry overridden, music, no sleep, the clock stopped (A: `stopped (the host's festival (A-10))`). B took A's jump (`10:47 -> 19:00 (the host set its clock)`) before its own component ran; its weather call followed (`callsFollowed` 1), `refused` 0. The festival's intro cutscene played on both and A held the story until B finished (A-01); its forced dialogue (Gandalf) went to A. |
| A starts `FBF_Festival_Advance_Time` (`FFr_AC76BD0F`: Night) | A: `set 05/01/1390 19:00 -> 05/01/1390 22:00`, completed the step. B: `the host's: 19:00 -> 22:00, waited 198 ms in the dark`, `The step is the host's to complete`. |
| A starts the festival's end (`FFr_3AF556A1`, `QB_End_Festival`'s quest) | A's festival ended and its `FestivalEndedTrigger` night went out; B's night started 67 ms after the plan (its own end's night swallowed), the override gone on both; both woke on the 06th at 7:00 AM at the home, clocks running together (B 0.03 game minutes behind), B `refused` 0. |
| Test aid on A alone: `start` (Afternoon, Rainy) | B: `The host's festival is on and this game's quest has not started it (3 s): starting it here`; 3:00 PM, Rainy (rain on screen), music, no sleep. |
| B leaves and joins again mid-festival | The joiner's snapshot carried `festival`; B started the host's festival again 3 s after its load. |
| Test aid on A alone: `end` | The host's night on both; B ended its festival 3 s later (`endedForHost` 1). |
| First build: B leaves mid-festival (a festival it started for the host's) | B kept it: its clock stopped for good, no sleep, Rainy. Fixed: out of the room a client ends a festival it started for the host's (one its own quest started goes on). Second build: after the leave B's festival was off, its clock running, Dry, no override. |
| Logs | No error in the second run's logs on either game but the game's own startup script errors (the first run's logs were replaced before they were checked). |
| Not seen | The festival reached in story order (its vignettes), a client in a dialogue or menu at the day period or the end, more than one client, Steam. |

## 2026-11-22 — other mods must match too (4.9), Photon, one machine

The user's decision the same day: the same version of the game and of every mod is required. Build of `fe06888` plus the change (deployed 19:53), A hosting "Continue", B at the main menu. Saves backed up as `20261122-195333-mods-must-match` and restored at the end (**restore succeeded**; only `UserPrefs.dat` had changed); the transport config put back byte-identical.

| Check | Result |
|---|---|
| B claims one more mod (`multiplayer_test_build {plugin: "com.example.ExtraMod@1.2.3"}`) and joins | A: `Refusing Player2's join: other mods differ (only the joiner has com.example.ExtraMod@1.2.3)`, `joinsRefused` 1. B: `the host refused the join: other mods differ (...)`, out of the room, still at the main menu. |
| A's check off (`hostCheck: false`), B joins again | A let it through (logged); B: `this game cannot join this host: other mods differ (only the joiner has ...)` before applying anything, still at the main menu. |
| Both reset, B joins | Synced, a remote hobbit on each. |

## 2026-11-22 — story cutscenes watched together (A-01), Photon, one machine

Build of `5b4554c` plus `StoryCutscenes` (deployed 19:21, again at 19:25 with the fix below), A hosting "Continue", B joining. Cutscene quests started out of story order with `multiplayer_test_quest` (none is reachable in play from the save in a few minutes). Saves backed up as `20261122-192115-story-cutscenes` and restored after each build's run (**restore succeeded**; only `UserPrefs.dat` had changed); the transport config put back byte-identical.

| Check | Result |
|---|---|
| A starts `BVM_Meeting_Cutscene` (12.8 s, warps the player) | Both in game state CutScene with `BVM_EstablishingShot_Cutscene` within 0.3 s; B warped to (20.3, 12.2), A at (19.3, 12.9). A: `actor 1 finished; waiting for actor(s) 2`, 1.1 s later `everyone has finished watching; the story goes on`. Fingerprints equal. |
| First build: who the story goes on as | The release ran inside B's (the last finisher's) request, so the follow-up forced dialogue went to B. Fixed: it goes on as the player who did the step. Second build: the follow-up dialogue on A, B `left to the player who did the step`. |
| B busy in a dialogue, A starts `TCR_Boards_Clean_Cutscene` | B: `this player is busy; it starts once they are free`; A: held for B. B's dialogue played out 47 s later: B warped beside and watched it, then the host went on. |
| B starts `SAM_Rules_Cutscene` (test aid on B: asked the host) while A is in a dialogue | B played it at the spot (it did the step); A deferred it, held the story for itself, watched it once its dialogue ended; the host then went on as B (`Dlg_B4D71185` forced dialogue on B). Fingerprints equal throughout. |
| Logs | No error on either game but BepInEx's startup line. |
| Not seen | The 60 s limit, a player leaving mid-hold, a cutscene reached in play, three players, `QuestShowPlayerCharacter` in a shared cutscene, Steam. |

## 2026-11-22 — quests and the story (A-01), Photon, one machine

Build of `65525e3` plus A-01 (deployed 18:53, again at 19:01 with the fingerprint fix), A hosting "Continue" (05th Summer 1390, the main tale at "Find and ask Old Noakes about the missing Book of Rules"), B joining. Saves backed up as `20261122-185347-quests-a01` and restored at the end (**restore succeeded**; only `UserPrefs.dat` had changed). The transport config put back byte-identical.

| Check | Result |
|---|---|
| The join | Both stories equal: fingerprint `99EA94C0E0370E10`, 1,066 known quests, 89 active, 59 complete, 12 cancelled. |
| B asks Old Noakes (the main tale's prompt dialogue, played through on B) | B: `Complete Dlg_2F520AA1 (pin ...5856): asked the host`. A: `Dlg_3890147A: forced dialogue left to the player who did the step`, `Complete Dlg_2F520AA1 for Player2: done here, 2 change(s)`. B then played the forced follow-up at the pond (screenshot: "Catch three fish..."); A stayed in the world (game state Default). |
| The follow-up's end on B | A: three `Reward Award "Reward_MTV_Completion_Fishing..." given by the story for actor 2: passed on to their game`, `Complete Dlg_3890147A for Player2: done here, 12 change(s)`. B: the three given there. Their household parts on A: `1 new Very Good Fish Cakes (a reward) into the Recipes`, `2 new Old Noakes' Barrel Foot Rest (a reward) into the Storage` (A-05), `Player2 unlocked "Unlock_Fishing_Rod_Level_1" (1 item(s)...): its 1 item(s) made here under the same IDs`, `Unlock_Loot_Table_Fish` (A-11). Both: the Farmer Cotton step active, fingerprint `CA0EDEC74B01A02B`. |
| A completes the Farmer Cotton step (`multiplayer_test_quest`: the harness could not reach Farmer Cotton at his stall) | A: `Told everyone 2 quest change(s) (Dlg_C814787B Complete, DFr_92DDD569 Active), 6 global(s)`. B: applied, `DFr_92DDD569: reward left to the player who did the step`; fingerprints equal (`880553EA7C7A061A`). |
| Fingerprint checks, first build | 4 mismatches on B, each while its own global changes were on their way; each whole story (1.5 KB packed, 165 quests, 78 globals) changed no quest. Fixed (no check while a client's requests are out); the second build's same run: 0 mismatches, 5 checks deferred. |
| B leaves and joins again | Synced 15.8 s after joining; fingerprints equal at once. B's log: only BUG-50's guide-bird errors of the in-place reload. |
| Not seen | A quest behaviour step by a client (a catch, a pick, a planting), a look-at step (the harness's Use does not enter the game's look mode; the Stone Bridge's interactable was not usable on the host either), a client's dialogue left early, two players at one step, a story cutscene in play, the credits, Steam. |

## 2026-11-22 — the build check on join (4.9), Photon, one machine

Build of `57a632c` plus 4.9 (deployed 17:25), A hosting "Continue", B joining. Saves backed up as `20261122-172454-build-check-4-9` and restored at the end (**restore succeeded**; only `UserPrefs.dat` had changed).

| Check | Result |
|---|---|
| Same build: B joins with the Multiplayer button | Synced as before. Both: mod build `f809e60a`, game 1.0.2.1 build `1aea1207`, 1 other plugin (ModdingTools; TOTS_Control left out); B's `hostBuild` the same; no plugin difference. |
| B claims another mod build (`multiplayer_test_build {modBuild: deadbeef}`), leaves and joins again | A: `Refusing Player2's join: the Multiplayer mod differs (host 0.1.0 build f809e60a, joiner 0.1.0 build deadbeef)`, `joinsRefused` 1, no snapshot made. B, within a second: `The join failed: the host refused the join: …`, out of the room, its world untouched. |
| A's check off (`hostCheck: false`), B joins again | A: `Not refusing Player2's join (test aid …)`, sent the snapshot. B: `The join failed: this game cannot join this host: the Multiplayer mod differs …` before applying anything; out of the room, no world load, no remote hobbit. |
| Both reset, B joins again | Synced; a remote hobbit on each. |
| Not seen | A real older build on either side, a game version difference, a plugin difference, Steam. Nothing is shown on screen when a join fails (5.9). |

## 2026-11-22 — a gap in the host's packets (4.2), Photon, one machine

Build of `79f882e` plus 4.2 (deployed 17:16), A hosting "Continue", B joined with the Multiplayer button. Saves backed up as `20261122-171648-resync-4-2` and restored at the end (**restore succeeded**; only `UserPrefs.dat` had changed).

| Check | Result |
|---|---|
| `multiplayer_test_resync {mode: gap}` on B (WorldActionService) | At the host's next world-action result (a forage refresh, within 3 s): `WorldActionResult #32 from the host, but #31 was expected: #31-#31 never arrived. Applying it, and reloading the host's world (4.2)`; B left the room, the banner "Out of step with the host. Reloading the host's world…" up; back in the room within 10 s (`LoadingWorld`), **synced 13.2 s after the rejoin**, banner gone. A: Player2 left and joined, dressed from its record, its inventory taken again. |
| Exceptions on B during the reload | 1 204 `NullReferenceException`s from the old world's game code as it was replaced (875 `NPCDialogue.IsInDialogue`, 310 `TravelToMapLocationActivity.Run`, a few `MapLocationRequester`, `GrowthMedium`, `NavigationBird`): BUG-50's in-place swap, as after 4.4's recovery reload; none after the old world was gone, long before the sync. |
| `mode: now` on B right after | Refused: `the last reload was under 120 s ago`. On A: `this game is the host`. |
| Not seen | A real gap (none has ever been logged), Steam, a rejoin that fails. |

## 2026-11-22 — BUG-73 found and fixed, BUG-74's lake check, BUG-70, Photon, one machine

Builds of `0d960b2`, then with the perf probe, then with the BUG-73 fix (all deployed before each start), A hosting "Continue", B joined with the Multiplayer button, both at the home, the display on. Saves backed up as `20261122-164735-bug73-74-70`.

| Check | Result |
|---|---|
| BUG-73: `multiplayer_perf {seconds: 20}` on both at once | Both about 55 fps, **a 70-75 ms frame every 1.01 s on both games** (not 2 s), in phase, without a garbage collection (the GCs, every 1.5-3 s, cost about 25 ms frames). Main thread 17 ms a frame. |
| B leaves the room, measure again | No long frame on either game (A alone in its room: 60 fps, max 24 ms, main thread 10.9 ms; B offline: one 42 ms frame). So the spike is work done for a remote player. |
| `multiplayer_test_perf_probe` (new), scope mod | The mod's own updates and the packets' receive: 0.2-0.4 ms in each long frame. |
| Probe, scope mod and game | Every long frame: `TotS.ScriptsUpdater.Update` 53-61 ms, of it `Lab42.Platforms.PlatformManager.ScriptUpdate` 51-55 ms (its performance managers). Cause: the mod's prefix on `FishPerformanceManager.ManualUpdate` (A-07) refreshed its remote hobbit list with `FindObjectsOfType<RemotePlayer>()` once a second. |
| After the fix (`RemotePlayer.All`), both again, 20 s | **No long frame on either game**: 59 and 58.5 fps, max 31 ms, p99 28 ms, main thread 16.1-16.3 ms. |
| BUG-74: B runs to Cotton Farm Pond (77 m from the home; A stays home) | `Pond_Farm` (World_3_1): the same fingerprint on both, A decides it from 79 m; a claim from B (`multiplayer_test_fish`, nearest shadow) granted by A ("Ruffe: Claim for Player2"); released. (`fish_catch` could not run: B has no rod in this save.) |
| BUG-74: B runs on to Noakes' Jetty (the lake, World_3_3) | Lake_Log, Lake_Bench, Lake_End: the same fingerprints, A decides them from 106-122 m; B's claim granted ("Blue-finned Gudgeon"). No `Not loaded here` line in A's log all run; `switchedOnForRequests` 7 (so the 65 m margin alone is not enough). BUG-74 closed. |
| BUG-70: B, away (World_3_1 and World_2_1 unloaded on B), warped into the home by day | Every loaded area matched before and after (World_2_1, World_2_2, World_3_1, World_3_2), every World_3_1 spawner field by field; spawner 247's Butterfly Cups was hidden on both (a `RemoveAll`). Not reproduced; leads in `BUGS.md`. |
| Not seen | A night (none in this run), a real catch with a rod, Steam. |

## 2026-11-22 — the host leaving (4.3a), drops (4.4 cases 1-3), BUG-74, Photon, one machine

Builds of `65ceb36` (first round) and then with the notice fixes below (deployed 16:01 and 16:07), A hosting "Continue", B joined with the Multiplayer button. Saves backed up as `20261122-155715-test-4-3a-4-4` and restored at the end (**restore succeeded**; only `UserPrefs.dat` had changed).

| Check | Result |
|---|---|
| The notice's popup (`multiplayer_test_notice` on B) | First round: never shown, for two reasons, both fixed: walking about the current state is `InGame > Interaction > Default`, not `InGame` (the "free" check only took `InGame`), and a notice queued in a room was dropped as "in a room again". Then shown in the game's DLC popup with one OK (the Quit button hidden), but blank: the message went into the popup's heading text, which is off. Now in its `PromptText`: "The host has left. / You are now playing offline in a copy of their world." (screenshot). OK closes it (`ui_click OK`). |
| 4.3a: A leaves the room (`multiplayer_leave`) | B, in the same second: `HostLeft queued (the host of 'E9E4B322' left)` and shown; B out of the room, `saves.role` offline, `canManualSave` true; the metre says "Offline: in no room" (screenshot). |
| 4.4 case 1: B drops (`multiplayer_test_drop {seconds: 5}`) | Photon timed B out (`Left the room: the connection was lost (client state Disconnecting, cause ClientTimeout)`, then the disconnect), the banner "Connection lost. Reconnecting…" (screenshot), `Recovery ended: Rejoined after 1 try and 4.6 s`, "Reconnected. Loading the host's world…", the host's snapshot (5 pieces, 79,512 bytes), `Synced with the host, 12.846 s after joining`, banner hidden. A: B inactive, left (hobbit removed, record kept at (0.82, 9.46, -62.77)), joined, dressed from its record. Afterwards one B hobbit on A at its record's place, B's coins 200 on both, `multiplayer_item_ids` ok on B. B logged 1,331 `NullReferenceException`s from game code while its old world unloaded (NPC tracker, fish shadows, NPC activities: BUG-50's pattern for a reload from inside a world), none after the sync. A second drop later: rejoined after 1 try and 5.1 s, banner hidden once synced. |
| 4.4 case 3: B drops for 40 s, A leaves while B is cut off | B's tries failed while the outage lasted (1, 2, 3, 5 s apart), then `Recovery ended: RoomGone after 5 tries and 29.6 s (last: [32758] ... Game does not exist)` at the first refusal; the host-left message shown. |
| 4.4 case 2: B drops for 90 s | `Recovery ended: GaveUp after 7 tries and 53.8 s`; "Could not reconnect to the host. You are now playing offline in a copy of their world." shown; B out of the room and may save again. |
| B's own leave (`multiplayer_leave` on B) | Nothing shown (`roomsEnded` and `shown` unchanged). |
| BUG-74 | On each of B's joins A logged `River_Forest_1 (World_3_2) was loaded but off here: switched on for actor 2's request, kept on for 15 s (BUG-74)` (B's game asks for a location's state as its locations wake at the load, before its own distance check switches them off); before the fix this was the "not loaded here" refusal. No refusal in the run. Not done: B fishing at a lake far from A. |
| Not seen | Case 4 (now host migration, not built), Steam, a drop in the middle of a world action, A's own drop. |

## 2026-11-22 — BUG-73's perf tool and BUG-75, Photon, one machine

Build of `efd4cc4` plus the BUG-75 fix, deployed 13:39. Saves backed up as `20261122-133457-bug73` and restored at the end (**restore succeeded**, identical, 18 files; no save was written).

| Check | Result |
|---|---|
| `multiplayer_perf {seconds: 20}` on A alone, hosting and then out of any room | The new fields work: `frameMs` from real intervals (and `unityDeltaMs`, Unity's own, equal here), `longFrames`, `gc`. Both readings: **3.9 fps, frames about 255 ms, the GPU's frame time about 250 ms**, a GC every 1.03 s; the same in and out of a room. The display was presumably off or locked (the user was away), so BUG-73's spikes could not be measured. |
| BUG-75, kitchen: A (host, alone) starts cooking, B joins and uses the same kitchen | A: `The world is shared again while this game cooks at #CookingController: holding it (BUG-75)` and announced it; B's request refused, `notReady: Player is cooking at the kitchen`. |
| BUG-75, villager: A (host, alone) talks to Rosie Cotton, B joins and uses her | A: `Rosie_Cotton: the world is shared again while this game talks to them: holding them (BUG-75)`; B, from its join snapshot: `Rosie Cotton: Player is talking to them; this player's Use is refused` (refused at once, no request sent). |
| `multiplayer_test_clock_heartbeat` | Not used (the spikes could not be measured). |

## 2026-11-22 — scheduled soak test (triage run), Photon, one machine

Run by the scheduled check-in's triage (in the check-in session itself, `docs/CHECKINS.md` 2026-11-22 12:01), build `22656f3` (deployed 00:03, no code change since). A ("Player", the user's save via Continue) hosted; B ("Player2") joined with the Multiplayer button. 12:16 to 12:56 NZST, about 40 minutes of the hour asked for (the checks ran faster than planned; two idle stretches of 5 and 10 minutes and one of 10 with B walking filled the rest). Saves backed up first as `20261122-121435-soak-20261122`; at the end the four saves the run wrote were discarded (`save_discard_new`), both games quit and the backup restored: **restore succeeded**, the save folder identical to the backup (18 files, `save_backups {verify}`). `game_transport` was set to Photon with no bot, which is what the config already held (left so; its remembered values from an older run, Steam and the bot on, were not restored).

| Case | Result |
|---|---|
| Join from the main menu (four times) | Worked each time: snapshot 78-80 KB in 5 pieces in about 0.25 s, synced about 13 s after the join. |
| Two players race for one forageable (peach 893, same millisecond) | The host (the area's authority) got it; B refused with `gone` and the game's failed-pick sound. |
| Two players race for the pantry's one Flour | The host moved it; B refused with `gone`, nothing doubled. |
| Host save with a client present (twice) and a client's save | Each host save collected B's inventory in about 0.5 s and wrote 2 player records; B's direct `SaveGame` refused, no file. |
| Client leaves 130 ms after asking for a pantry item | The host granted Beans into B's record as B left; B's rejoin brought them back. Nothing lost or doubled. |
| A forced in-world join (`multiplayer_join {force}`), left again 28 s later while still loading | B ended offline in the loaded world, playable, with its record's items. The old world's unload logged 1,125 game exceptions on B (`NPCDialogue.IsInDialogue` from `NPCMovement.LateUpdate` 963 times, `ActivityRunner`, `NavigationBird`, `GrowthMedium`): BUG-50's pattern for a forced join, not a menu join. |
| Hard drop: B's process killed about 3 s after a granted pantry move | The host marked B Inactive, then removed it and kept its record; B's rejoin from the menu put it where it stood, with its picks and the Brown Tater. The TOTS bridge lost its tools for a minute after the kill (harness, came back by itself). |
| Join while the host cooks | **BUG-75.** A started cooking while alone in the room; B joined and its Use on the same kitchen was granted while A was still on the recipe screen. |
| Two players race to talk to Rosie Cotton | The host got her; B refused. |
| Join while the host is in a dialogue | **BUG-75.** B quit and rejoined during A's dialogue with Rosie; B's talk to her was granted, both games drove her (the host ignored B's 54 villager packets as from the wrong driver). |
| Join while the host watches a cutscene (intro manager scene) | B's join snapshot said A was watching it; its end reached B. |
| Shared night from the host's bed | B warped beside the bed; both woke at 06:00; every area's forage fingerprint matched. |
| Shared pass-out at midnight | Both passed out and woke at 07 Summer 09:00; forage fingerprints matched in all four areas. |
| Movement and foraging (B ran to the orchard and back, 4 picks) | Every pick granted in about 0.5 s. |
| Idle stretches (5 and 10 min) | No mod errors; one BUG-50 guide-bird exception on A. |

**Traffic** (`multiplayer_perf`): idle, the host sends 1.2-1.6 KB/s, almost all `NpcState` (13-15 packets/s); a client sends about 70 B/s. `WorldActionResult` about 1 a second even idle (fishing locations' states and forage refreshes): the host announced **896 forage refreshes** in 40 minutes with two nights (275 at the first night), most of the steady stream BUG-73 noted. 50-55 fps on both. Memory: A's private bytes 11.8 GB, Mono heap 380 MB in use of 486 MB.

**Errors:** none from this mod. The game's own: BUG-50 (guide bird, once on A; the flood on B's forced join), BUG-67's `Multiple detector entries attempted` (2 on each), `ParticleSystem with name Dirt/Specks not found` once on A, `Failed to create agent because it is not close enough to the NavMesh` (2 on A). TOTS_Control's usual `Start() can not take parameters`.

### Found
- **BUG-75** (Medium): a kitchen or villager the host was using while alone is granted to a player who joins.
- **BUG-74** seen live: 4 fishing requests in a row refused as B ran to the orchard, one in an area the host had loaded (`FishingSync.Locations` lists only active locations).

### Not exercised
Decorating during a join (the code has BUG-75's pattern), shops, gifts, gardening, fishing itself, styling, mail, shared meals; the Steam transport.

## 2026-11-22 — the user's manual trial (after BUG-71, BUG-72, A-17), Photon, one machine

The user played both copies by hand on build `22656f3`: A ("Player") hosted by Continue (Auto Continue, the user's save), B ("Player2") joined with the Multiplayer button. Saves backed up first (`20261122-091800-before-manual-trial-2`).

| Note | Finding |
|---|---|
| A noticeable lag spike every few seconds: in both windows, about every 2 s (the user's estimate, first 3 s) | **BUG-73** (High). The clock's heartbeat is this mod's one 2 s timer (B received a clock every 2 s, but corrected its clock only twice in 20 s); garbage collection (A's Mono heap 373 MB in use) and memory pressure (A: 11.4 GB private, 2.3 million page faults) also fit. Measured while both ran: `multiplayer_perf` cannot show it (every frame read as 16.65 ms at 44 and 52 fps); the host broadcast a steady stream of world-action results (about 1 a second, each logged on both games); traffic about 1.3 KB/s. Evidence in `%LOCALAPPDATA%\TOTS_MCP\manual-test-20261122\`. |

## 2026-11-22 — the name over a hobbit (A-17), Photon, one machine

A-17: the tag over a remote hobbit shows the hobbit's own name (the user's decision), a rename shows on the other games at once, and the `Player Name` setting is the player's name in the room. Two instances as in BUG-71's run (A hosts by Continue, B joins from the main menu), saves backed up first (`20261121-230748-before-bug71`) and put back at the end (17/17). Three game starts of each: the first build, then one with the rejoin fix below. Renames through `multiplayer_test_look {firstName, lastName}` (the name screen's own call, `PlayerManager.SetPlayerName`, with the wardrobe open), timed by polling the other game's `multiplayer_look` every 0.1 s.

| Step | Seen |
|---|---|
| **After a join** | A's tag over B: "Balbo Smallburrow" (B's hobbit's localised name, from its look); B's over A: "MrPlayer Tunnelly" (a typed first name, shown as typed). Not "Player2" / "Player", the room names. |
| **B renames its hobbit "Bilbo"** (the wardrobe open) | A's tag over B "Bilbo Smallburrow" 0.57 s after the rename (through the host), the wardrobe still open on B; B's `renamesSent` 1; after B closed the wardrobe the whole look came and A did not dress B's hobbit again (the same recipes). On A's screen the tag reads "Bilbo Smallburrow", no markup showing (`a17_A_sees_B_renamed_Bilbo.jpg`, notes folder). |
| **A renames its hobbit "Rosie Cotton"** | B's tag over A "Rosie Cotton" 0.60 s after the rename (`a17_B_sees_A_renamed_Rosie.jpg`). |
| **The host's save and a rejoin** (A's autosave after its rename; both quit; A Continued it; B joined) | A wore "Rosie Cotton" (its save) and B's tag over A said so. **Found:** B came back as "Balbo Smallburrow": its record in the save was named "Bilbo", but B had changed only its name that session, so its record's recipes equalled its own save's and the rejoin's swap (BUG-71) compared recipes only. Fixed: the swap also takes the record when its name differs. On the next start B came back as "Bilbo Smallburrow" on both games, logged "wears its own look … this world's record of this player (hobbit 'Bilbo …')". |
| **Checks** | Meshes equal on both games (BUG-71's check) after each step; no exception on either game. |

### Found and fixed
- A returning player who had changed only its name came back with its own save's name (row above).
- The host's own record in its world kept the name it was loaded with ("MrPlayer Tunnelly" after the rename, `multiplayer_save_contents`); the host's hobbit always comes from the game's `Player` block, so nothing showed it, but it is now written with the game's current name.

### Not exercised
- The real name screen by mouse or pad (the tool makes its call), a name picked from the game's lists after the join (both renames were typed), the backpack's "Give to" hint with a hobbit's name (compiled), a test bot's tag (it has no look, so it shows its room name, by the code), more than one client, Steam.

## 2026-11-21 — looks that turned into the default hobbit (BUG-71), Photon, one machine

Two instances: A hosts (Continue: the user's `MrPlayer Tunnelly 04th Summer 1390, 09_30 AM`), B joins from the main menu (its look from `[AutoSave]Balbo Smallburrow 01st Summer 1390, 10_30 AM`). Saves backed up first (`20261121-230748-before-bug71`) and put back after every restart (A's wardrobe autosaves rotate older autosaves away, B's appearance save among them). Seven game starts of each, one build per step of the cause. New tools: `multiplayer_look` (every hobbit's wardrobe slots, colours, override DNA and the mesh UMA built, against the look it was dressed in) and `multiplayer_test_look` (one look field changed through the game's own wardrobe: `OpenWardrobe`, the screens' `EquipRecipe` / `EquipColor` / `ApplyPersonality`, the Back's save and close; or remote hobbits dressed again in their look, either way).

| Step | Seen |
|---|---|
| **The host's own hobbit, on the old build** | A wore 5 wardrobe slots (short hair in white, a basic shirt, braces trousers), no face, gender, weight or skin recipe, no personality: the prefab's look (`bug71_A_host_undressed_before_fix.jpg`, notes folder). Its save holds a 15-slot look (3680/2316/1394 chars, `Personality_Basic`). The game's post-read (`UpdatePlayerFromSave`) had run before this mod made the hobbit. The manual run's A started in that look (its join snapshot: 3680/1673/1380). |
| **The user's step on the old build: A's weight to the highest** (`test_look {weight: 100}`) | A: those 5 slots plus `BodyHbt_Weight_100_Recipe`, white hair: "the default hobbit at the highest weight". B dressed A's hobbit in exactly that. |
| **Fix 1: the post-read runs again once the hobbit exists** | A wore its save's 15 slots (`ShortQuiff` hair, brown, `Personality_Basic`), logged "The game's post-read ran before there was a hobbit to dress … runs again now (BUG-71)"; on B too, for B's own hobbit. |
| **A remote hobbit's mesh** | After A changed only its personality, B's copy of A held A's recipes exactly but its mesh had 15,720 vertices to A's 14,802; on B's screen A showed short hair and braces trousers, A's look before its changes. `multiplayer_test_look {redress: 3, oneBuild: false}` (each dress three UMA builds, as before) left 15,720 vertices for A's 14,509 in both same-frame trials; the mesh's slots were `WdrHbt_Hair_Short`, `WdrHbt_Shirt_Basic`, `WdrHbt_Pants_BasicSsp` (with `_Suspenders`): UMA's default wardrobe, while the avatar held `ShortQuiff`, `ClassicLoose`, and A's face, gender and weight recipes. Once B's own hobbit showed the same default mesh (`bug71_B_view_default_mesh_old_way.jpg`), and once B's own hobbit came out of a join with it: both hobbits on B's screen were the default hobbit, as the user saw. |
| **Fix 2: one build per dress, and a settle build** | With `oneBuild` all six same-frame trials gave A's 14,509 vertices; with B's own hobbit dressed in the same frame (`local`), ten trials of up to four dresses each, both meshes right every time, with the settle build alone (over the old three builds) too. |
| **One field at a time, on the fixed build** (12 changes: weight to 100 on each, hair `LongCurly` on B and `HeadbandCoils` on A, shirt `ClassicLoose` on B, skirt on A, hair colour `Hair06` on B and `Hair02` on A, skin `Skin70` on A and `Skin55` on B, personality `Wary` on B and `Jolly` on A) | After each: the changed player's recipes and colours equal on both games (fingerprints equal; colours within 1/255, UMA stores them as bytes), its mesh's vertex count equal on both, the other player's fingerprints unchanged on both. Screenshots from both games match (`bug71_A_view_after_matrix.jpg`, `bug71_B_view_after_matrix.jpg`). Weight changes no vertex count (it is DNA on the same mesh); the DNA recipe's fingerprint stays `dd64ba3d` for both players throughout: it holds only the race's defaults, so it was never the clue the manual run's status suggested. |
| **The host's save and a rejoin** | B changed weight, hair and hair colour, A its hair; A saved (`save_checkpoint`); both quit; A Continued that save; B joined. A wore what it had saved; B wore its changed look, logged "wears its own look … this world's record of this player" (first its own save's, then the record's once the records were read); every slot equal before and after, meshes equal on both games (`bug71_B_view_after_rejoin.jpg`). A player new to the world (B at its first join) still wore its own save's look: the host wrote B's record with no look until B's arrived. |
| **Checks** | No exception from this mod; the game's settle builds counted in `multiplayer_look` (`settleBuilds`, `lastSettle`). |

### Found and fixed
- The joiner's hobbit was named after its record (the room's player name, "Player2") when the post-read's re-run dressed it: `WearJoinerLook` now names it from its look whenever the hobbit exists.
- A returning joiner wore the look of its own save, not the one it had last had in the host's world (G-21's "rejoins as they left"); it now wears its record's, and the host writes each record with the look its player sent rather than one read back off a remote hobbit (none while it has not arrived).

### Not exercised
- A real wardrobe visit by mouse or pad (the tool calls the screens' own methods), the name screen, outfits saved in the wardrobe, accessories, a third player, Steam, a look arriving during a load.

## 2026-11-21 — a client's black screen after a shop's service bell (BUG-72), Photon, one machine

BUG-72's fix: ringing a shop counter's service bell is a talk the host decides (one talker per villager), the ringing game drives the villager from the ring to the end of the dialogue the bell starts, a ring with no dialogue 20 s later is given up with the screen shown again, and a puppet keeps the shop its driver keeps (`17-npcs.md`, Shop counters and service bells). Two instances: A hosts (Continue: 4th Summer 1390 at the Ivy Bush), B joins from the main menu. Saves backed up first (`20261121-222017-before-bug72`). Four game starts of A and five of B: the first on A-08's build (the repro; B started again once for the shop check), then three builds of the fix (the first broke the game's screen fader, below; the last adds the watchdog's test fault and the chained-dialogue fix). Tools: `multiplayer_npcs` (now with `bells`, `ringing` and each villager's `shop`), `multiplayer_test_bell` (new), `multiplayer_test_talk`, a scratch sampler reading both games every 0.65 s.

| Step | Seen |
|---|---|
| **Repro, A-08's build** (the host's Young Tom Cotton working his stall in the town centre) | B touched his bell: `NullReferenceException` in `ServiceBell.IsNPCAvailableForServiceBellScenario`, as in the user's log. B pressed it: the screen went black and stayed black, game state `Default`, no `NpcTalk` sent. On B no shop had a shopkeeper (the host had seven): a puppet never works its counter, so B's bells only called their villagers. B's talk to Young Tom Cotton at his stall (granted, A-02) offered only "Goodbye": no shop. |
| **What the game has** (`multiplayer_npcs` `bells`) | Every bell's sequence fades out at the ring itself (1 s), keeps the screen black at least 1 s, fades in at the bell scenario's activity 2 once the villager keeps the shop, then starts his dialogue. While the shopkeeper works his counter the bell is his Talk; it calls him over only while his stall's calendar event is on and he is away from the counter. |
| **Puppets keep their driver's shop** | On B every shopkeeper the host had at a counter kept the same shop ("its shopkeeper here too (its bell is its Talk)"). At 5 PM and 6 PM (`debug_time` on the host), when the host's shopkeepers had left their stalls, every bell but Sandyman's was back to calling on both games, the same villagers at the same places. |
| **B presses Young Tom Cotton's bell, nobody talking** (real input) | The bell was his Talk on B as on the host: asked, granted, the dialogue opened on B with "What have you got for sale?"; B drove him, the host showed him driven by Player2 at the same place (0.0 m) and kept him its shopkeeper from B's packets. The shop option opened his shop on B (`bug72_B_shop_opened_from_bell.jpg`, notes folder); the dialogue ended as the shop opened and he went back to the host at once, at his stall, keeping the shop on both. |
| **B presses it while A talks to him** (the user's case) | B's Talk prompt greyed (`bug72_B_talk_greyed_while_A_talks.jpg`); B's press refused at once ("Player is talking to them"), the screen shown, B able to move. The bell's own ring (`multiplayer_test_bell`) on B was refused at once too: no fade, the bell not rung. |
| **B rings the bell's call route, nobody talking** (`multiplayer_test_bell`) | Granted in about 0.4 s; B drove him through the bell's scenario (fading out at once, black about 1.5 s, his shop taken at 3.3 s, faded in), and the dialogue opened on B 5.2 s after the ring, with the shop option (`bug72_B_bell_dialogue_opened.jpg`); A showed him driven by Player2 at the same place (`bug72_A_sees_B_at_counter.jpg`). After Goodbye the host drove him again at his stall and B's bell was reset. |
| **B rings in the call window with real input** (11 AM) | A talked to him and ended the dialogue; while the host's Young Tom Cotton went back to his counter B's bell was calling, its prompt enabled (the availability check on the puppet, which threw before), and B pressed it: asked, granted, B drove him to the counter, the dialogue opened 3.0 s after the ring (`bug72_B_real_bell_ring_dialogue.jpg`). No exception. |
| **The host rings Farmer Cotton's bell; B talks to him 0.3 s later** | The host held him from its ring; B's request reached the host after it and was refused ("Player is talking to Farmer Cotton"), B's screen shown. The host's own bell sequence ran as the game's (dialogue 6.6 s after the ring), B showing the host's villager. |
| **A ring whose dialogue never comes** (`multiplayer_test_bell {noShopkeeper}`: Farmer Cotton never takes the counter on B) | B black from the ring; 20 s later "the ring is given up ...; the bell is reset and the screen shown": B's screen back, B able to move, Farmer Cotton frozen on B and driven by the host again at his stall. When the host's packets made him B's shopkeeper again the bell's sequence went on to its dialogue, which was skipped ("came after its ring was given up here"). |
| **A quest dialogue on B** (Old Noakes, B's quest "Finding Your Feet") | Granted; the quest branch ran on B, then its scripted fade to Old Ruby's Pond (black about 2 s, Noakes and B moved there) and the dialogue there, ending with the fishing rod unlocked on both games (A-11) and its tutorial. **Found:** the quest's second dialogue took Noakes before the host had the first one's end, so the host drove him at his home while B talked to him at the pond (fixed below). On the fixed build: "this game's next dialogue took them before the host had its last one's end; telling the host again", the host showing Noakes at the pond driven by Player2; afterwards the host drove him on from the pond, B showing him about 0.4 m behind. |
| **Checks** | After each test: the host driving all 17 villagers, none frozen; B showing all 17 as the host's puppets; no talker, ring or dialogue left; both screens shown. On the last build no exception at all on either game and no warning from this mod. |

### Found and fixed
- The first build of the fix read the game's `ScreenFader` for a status field, and the harness polls the status at the main menu: the fader's type initializer reads the game's UI, which did not exist yet, so the fader failed for the whole session (about 60,000 `TypeInitializationException`s on each game, and the player's interaction stuck). The fader is now touched only once the game's UI exists (`NpcBells.FaderReady`), from methods of their own (seen: none on the next two builds).
- On a client, a dialogue chained after another on the same villager (a quest's next dialogue) lost the talk on the host: the client told the host the first one had ended, the next one took the villager before that end came back, and the client did not tell the host again. A dialogue that takes a villager while this game's end for it is on its way is told again (seen fixed, row above).

### Not exercised
- A client's ring refused because the host's own villager is busy (a quest scenario), a client leaving in the middle of a ring, the bells of the other shops (only Young Tom Cotton's and Farmer Cotton's were rung), a dialogue the story starts by itself on a client without a Use, more than one client, Steam.
- Twice A's own presses did nothing (the game's interaction waits until every input is idle): first while the fader was broken, then while the shared fishing-rod tutorial was pending on A. The test aid talked for A meanwhile.

## 2026-11-21 — the user's manual run (after A-08), Photon, one machine

The user played both copies by hand on the build of A-08 (`1f2218a`): A ("Player") hosted by Continue (ModdingTools' Auto Continue, 4th Summer 1390 on the user's save), B ("Player2") joined with the Multiplayer button. Their notes, with what the logs and `multiplayer_status` showed while both still ran (evidence in `%LOCALAPPDATA%\TOTS_MCP\manual-test-20261121\`):

| Note | Finding |
|---|---|
| Emotes are not synced | Not built: G-07 left emotes out. Backlog **A-15**. |
| Changing my name doesn't update on the other screen | The tag over a hobbit shows the `Player Name` setting (`RemoteHobbitNameTag`), not the hobbit's in-game name. A's hobbit had been renamed to "MrPlayer2" and that name did reach B in A's look, but the tag still showed "Player". Which name to show is the user's decision: backlog **A-17**. |
| Player has a feather on the mailbox (unread mail) and Player2 does not; Player has 2 letters, Player2 none | As A-05 designed: mail is each player's. B was new to this world, so it had no letters; A's two (`Mail_Meal_Thank_You_Orlo`, `Mail_Sleep_First_Orlo`) are A's own, unread. Who gets story letters is A-01's. |
| Changing Player2's weight to the highest made its hobbit the default hobbit (white hair) at the highest weight, and turned Player on Player2's screen back into the default hobbit; changing Player's weight did the same to Player | **BUG-71** (High). Fixed the same day (section above): the host's hobbit had never worn its save's look, and a dress could leave the game's default hobbit showing. |
| Can't see the other players on the map | Not built. Backlog **A-16**. |
| Player2 talked to a villager; the screen went black and never came back | **BUG-72** (High). B's game was in the world and its player could move, but the frame stayed black (screenshot). When the user quit A to the main menu, B left the room, its screen came back and the dialogue started; B had sent no talk request to the host (its log). B had rung Young Tom Cotton's service bell while A talked to him; fixed the same day (section above). |
| The settings' player name appears above the hobbit, the in-game name nowhere | As built (G-08); part of **A-17**'s decision. Done 2026-11-22: the tag shows the hobbit's name (section above). |
| With A at the main menu and both "Connected", A's Multiplayer button would not join B's game | As built, and confusing: when the host left, B left the room too (BUG-65's rule) and carried on alone in its copy of the world, in no room; "Connected" means connected to Photon, not hosting. A's two joins failed with 32758 ("Game does not exist", A's log). Rooms are only made by Continue / Load Game. Backlog **4.3** (what a client left alone should do) and **5.8** (host a world already being played; say when a player is offline). |

## 2026-11-21 — shared meals (A-08), Photon, one machine

Backlog A-08: the household's one queued meal and who runs it are the host's (`SharedMeal`, a global world action); the runner's game plays the meal and drives its guests (A-02's driver rule extended); the other games show the guests, the runner's dishes (copies) and the players at the table; everyone at the table gets the guests' friendship, the runner the thank-you letters. Two instances: A hosts (Continue: 4th Summer 1390 on the test save, the Home venue unlocked, seating exactly two guests at a three-chair table), B joins from the main menu. Two game starts each; the second on the build that was committed.

| Step | Seen |
|---|---|
| **B invites** Nora and Fosco at its letter desk (`shared_meal_invite`) | B asked, A decided and queued it: the same meal (UUID `84c6a0e8…`) for 5th Summer on both, 0.56 s from B's request; the cravings fingerprint equal on both (`2ac0600c7890`). |
| **A moves it to today** (`debug_shared_meal {today}`, the host's own replace) | A announced the new meal; B replaced its copy (new UUID, today) 0.3 s later; the bell active and the RSVP letters mailed on both games (each player's own). |
| **The dishes** | A debug-gave a porridge and moved it into the pantry with the game's `Transfer` (shared by G-15; the pantry's screen is blocked by a story prompt on this save): ID 1973 in both pantries. B debug-gave one into its backpack (4294967439). |
| **B rings the bell** (`shared_meal_start`) | Granted in 0.51 s; B's game ran the meal: "Nora_Smallburrow: a guest at this game's shared meal". On A: Nora and Fosco frozen as puppets driven by "Player2", at their chairs' positions (0.0 m), the seated idle playing; A's bell off. |
| **B sets the table** (`shared_meal_place`), A 1.5 m from the table | B took its backpack dish and the pantry dish; A showed both as copies (1974, 1975) at the same places, `inScene` false. |
| **B starts the meal** (`shared_meal_eat`, cutscene skipped) | Asked and granted in 0.53 s, B's two other players listed: A "beside it (no free chair)"; on A the pantry dish 1973 eaten ("1 of Player2's dishes came from the household"). End 4.6 s later: Nora +30, Fosco +40 on B (level 2 each), in A's record of B (`4a738147714b`) and on A's own friendship; both guests' level rewards waiting on both games (each player's own); the cravings `5a3d689fb307` on both; the queued meal gone on both; the copies destroyed; Nora and Fosco back on A's calendar scenario, puppets of the host on B; B's two thank-you letters queued on B only. `multiplayer_item_ids`: 2109 items on both, none in two places or missing. |
| **A runs a meal** (Orlo and Lily), B standing at the table | A's own invitation reached B in 0.26 s. During A's meal B's talk to Orlo (`multiplayer_test_talk`) was refused at once ("a guest at Player's shared meal"); B showed A's two dishes as copies in its own range (4294967440, 4294967441). Screenshots: on A the guests seated with both dishes and B's hobbit at the table (`a08_A_meal_table_B_beside.jpg`), on B Orlo seated with his dish (`a08_B_sees_A_meal_table.jpg`, notes folder). End: Orlo +40 and Lily +40 on B (A's record of B `e9ae515978eb`), A's two craving-reward letters (quality 3) on A only, cravings `f9cb4d8a7f29` on both, items clean and identical. |
| **B runs a meal and leaves the room with the table set** (`multiplayer_leave`) | B's last inventory message carried its two table dishes (Backpack 6); A's record kept them. A, now alone, cleared the runner and its copies, and the guests went back to A's calendar scenario, **but A's bell stayed off** (found, fixed below). |
| **Save and rejoin**: A saved (`save_checkpoint`), both quit, both restarted on the fixed build, B joined | The save: B's record with friendship `e9ae515978eb`, the queued thank-you letters, both table dishes in its own inventories (2111 item records). After the join B had the same friendship, the same waiting rewards (`e2060f84b517`), its letters (thank-yous still queued, six RSVPs) and both dishes in its backpack; the queued meal (Farmer Cotton, Sandyman, today) the same on both with its bell active; cravings equal. |
| **On the fixed build**: B ran that meal and set its table; A saved; B left | A's save had neither copy (1973, 1974: in no inventory, not in `ItemManager`; `copiesKeptOutOfSaves` 2) and B's dishes in B's record. When B left: "Player2's meal is not shared any more: given up here", A's bell active again, the meal still planned, the guests back on A's calendar scenario. |
| **Checks** | No exception or warning from this mod on either game. |

### Found and fixed
- A runner who left so that the host was alone ended no meal: a world with one player is not shared, so the host's leaver check never ran; the copies and the runner went, but the bell stayed off until a reload. Leaving shared play now gives another player's meal up as `Left` (seen fixed, last row).
- Harness (TOTS_MCP): `shared_meal_start` and `shared_meal_invite` threw `NullReferenceException` reading the label of a button the game had already destroyed (a client's start prompt closes when the host's answer arrives, a moment after the press; the desk's tutorial does the same). `Api.Label` now answers "(gone)" for a destroyed button (seen: no error on the second build).

### Not exercised
- A refused invitation (two invitations in the same moment), a refused Start Meal (a pantry dish another player took meanwhile), a joiner seated in a chair (the home seats exactly two guests; the other venues were locked on the test save), a meal cancelled by walking out of the circle, a late answer, a player joining during a meal, the test aid's quick meal (`simulate`), more than one client, Steam. A's hobbit looked unclothed on B's screen during A's meal (a look issue, not investigated; G-08's area).

## 2026-11-21 — cutscenes (A-09), Photon, one machine

Backlog A-09: each player watches their own game's cutscenes and the others carry on; no cutscene suppresses the villagers or sets the shared clock for the others; a cutscene manager scene hides the villagers and the other hobbits on the watcher's game only; every game tells the others what its player watches (`CutsceneState`), shown on that player's name tag. Two instances: A hosts (Continue: 4th Summer 1390 at the Ivy Bush), B joins from the main menu. Saves backed up first (`20261121-204955-before-a09`). Two game starts of A and three of B; the second start of both was on the build that was committed (a scene's reset let through when its markers had set the clock, below). Tools: `multiplayer_cutscenes` (new), `multiplayer_npcs`, `debug_cutscene_play`, `cutscene_skip`, `cutscene_wait`, `cutscene_status`, a scratch sampler reading both games every 1.5 s.

| Step | Seen |
|---|---|
| **What the game has** (`multiplayer_cutscenes {definitions}`, `cutscene_status {all}`) | The cutscene manager holds only the two intro scenes ("Before Character Customisation", 58.6 s: one time marker, to 15:36; "After", 176.6 s, the player's look loaded: nine time markers in its three segments, 13:09 → 22:12 → 07:19 → 14:24, nine sun markers), both resetting the clock to where it was at their end; the quests that start them are complete on the test save. The loaded scenes hold 23 quest cutscenes, none skippable. |
| **A plays "Before" (manager scene), B at the Cotton Farm, 130 m away** | On A: "The game's suppression of every villager for this cutscene skipped", "A cutscene's time marker (04/01/1390 15:36) skipped"; A hid its 15 villagers (its own visibility request) and the 17 renderers of B's hobbit; **no villager suppressed, every one running its calendar scenario**. On B for the 62 s: A's tag "Player / watching a cutscene" 0.33 s after A's start; Lily and Orlo walking on both games, 0.1-0.7 m apart (A-02's 0.3 s), Orlo starting an operate ("Waiting" on both, then on). **Both clocks ran together 12:11 → 1:15 PM** (B roaming: one sample 1:04 vs 1:05). At the end "reset of the clock skipped", "Shown again: 15 villagers, 17 renderers"; nothing hidden, B's tag back to "Player2". |
| **B plays "After" (manager scene) beside A's hobbit** | Screenshot on A: B's hobbit standing where it was, "Player2 / watching a cutscene" over it, villagers around it talking and walking (A's world unaffected). On B: its own look in the scene (Balbo), its 15 puppets and A's hobbit hidden, two time markers skipped. `cutscene_skip` (the hold, 8.6 s in): ended in 1.59 s, B's world back at once (screenshot: A's hobbit and tag, villagers), nothing hidden; clocks equal throughout. |
| **A plays "Before" while B runs 125 m across the village**, A skips by the hold after 7.6 s | B's run and its world went on (screenshot: B running among villagers); A followed B's hobbit while hiding it (21.6, 12.6 → 23.6, -9.8 in 9 s); the clocks equal; after the skip nothing hidden on A. |
| **Quest cutscenes** (`TGT_ChickensEstablishingShot_Cutscene` on A, `BVM_EstablishingShot_Cutscene` on B) | Screenshot on B: A's hobbit "Player / watching a cutscene" among the villagers. On A for B's: B's tag "watching a cutscene", visible, A's villagers moving; on B its own tags hidden ("this game plays a cutscene"), nothing hidden, no villager suppressed. |
| **B joins while A plays "After"** (B quit to the desktop, launched again, Multiplayer) | The join snapshot was taken mid-scene in 1.05 s (77,981 bytes); B synced (13.9 s, `CutsceneService` in the list) and its tag for A read "watching a cutscene" with the scene's age (44 s) from the snapshot. A had started the scene alone, so the game had suppressed its villagers: at B's arrival A lifted it ("suppression ... skipped") and hid them instead; all 15 unsuppressed and running. |
| **The same, the scene's markers applied before the join** (committed build; A at 10:06 AM, the scene's markers set 13:09 while A was alone) | After B's join one marker skipped; at A's skip: "A cutscene's reset of the clock let through: its time markers set the clock before the world was shared", both clocks back at 10:14 AM together. |
| **Both games end the same** (after each run) | Every villager out on both at the same place (0.0 m, walkers 0.34-0.59 m), A running each one's schedule and B showing puppets, both clocks equal and running, no villager hidden or suppressed, no renderer of a remote hobbit off, no tag left; `CutsceneState` sent at every start and end (A 6 sent, 6 received in the first game start), none unreadable. |
| **Checks** | No exception and no warning from this mod on either game. On A two "m_Director destroyed!" errors as the intro scene was cancelled (the game's `TimedActionMixer`, on cancelling a manager scene). |

### Found and fixed
- A scene that started while the host was alone (its time markers set the clock, as in a game on one's own) skipped its reset when a client had joined by its end, leaving the clock at the scene's time (1:38 PM instead of about 4:35 PM). A scene whose markers set the clock now lets its reset through (`CutsceneSync.SkipTimeReset`); seen fixed in the last row above.
- Harness (TOTS_MCP): a quest cutscene replayed by `debug_cutscene_play` left the screen black, because its timeline fades out at its end and only the quest step that follows fades back in. The test aid now fades the screen back in when the replay stops (seen: `screenFader` FadedIn after the replay). The definitions listing now reads the scene's segments too (the long intro's markers are there).

### Not exercised
- A story cutscene reached in play (the manager's scenes are the intro's only, and the test save's quests are past or before every quest cutscene; all were replays through the test aid, which leaves the quest alone and does not run a quest cutscene's warp beforehand); a cutscene's locations loaded by a client (no scene has any: `StreamingTriggerCutscene`, 14's case 2); the credits; the night starting during a cutscene; two clients; Steam.

## 2026-11-21 — villagers (A-02), Photon, one machine

Backlog A-02: the host runs every named villager and a client shows the host's (interpolated 0.3 s behind); the player talking to a villager runs it for the dialogue; one talker per villager, decided by the host (`NpcTalk`); in a shared world no player's dialogue or menu freezes the villagers; the host animates villagers near a client's hobbit. Two instances: A hosts (Continue: 4th Summer 1390 at the Ivy Bush), B joins from the main menu. Saves backed up first (`20261121-193804-a02-start`). One run before any change (the baseline), then two game starts of each: the first build, then the build that was committed (the host holding a villager from its own Use, the culling fix, the NPC code's frame timer). Tools: `multiplayer_npcs` (new), `multiplayer_test_talk` (new), `multiplayer_perf`'s `traffic` (new), TOTS_Control's `/npcs` on both games at once.

| Step | Seen |
|---|---|
| **Baseline, before A-02** | Both games ran the same scenario for every villager (the shared clock), shopkeepers at the same place, but every walker 1-15 m apart (Rosie 14.9 m, Lily 12.9 m, Orlo 9.3 m). B talked to Farmer Cotton: the dialogue was a scenario on B's copy only; A's kept working. |
| **B joins** | "Service is now synced with the host", then all 17 villagers "a puppet here now (driven by the host)", 15 taken out of the pool at the host's places. The two games within 0.6 m for walkers (Lily 0.54-0.60, Orlo 0.41-0.47, Rosie 0.49), standing ones equal; B's scenarios none (frozen). |
| **Smooth on B** | A walking villager sampled every ~0.15 s on both games for 25 s: speeds 0.33-0.77 m/s on B (0.35-0.86 on A), no step over 0.13 m. Puppet buffer 0.13 s, no late packets, no warps. |
| **B talks to Marigold Potts** (`player_interact_with`, walked up) | The dialogue opened 1.4 s after Use (1.0 s in the baseline: the host's answer). "Asked the host ... The host granted the talk ... run by this game again ... in a dialogue on this game"; on A "a puppet here now (driven by Player2)". **Marigold at the same place and facing on both** (23.43, 3.23, 17.20, yaw 201.2), B's hobbit 1 m away at a bearing of about 211°; A's screenshot shows her turned to B's hobbit, gesturing. After B's goodbye: "its dialogue here is over ... a puppet here now" on B, "run by this game again" on A, Marigold back to "Prepare the Ivy Bush" at the same spot on both (23.01, 17.90, yaw 196.2). On the committed build again: yaw 178.4 on both, B at a bearing of 188°. |
| **A talks to Marigold** | Marigold faced A's hobbit on both (yaw 270, bearing about 280). **Orlo kept walking on A while A was in the dialogue** (game state Dialogue: 36.46 → 34.04 in 4.5 s) and the other villagers matched on both. B's screenshot: Marigold in A's conversation beside A's hobbit ("Player"). |
| **Both talk to Marigold at once** (`multiplayer_test_talk {at}` on both) | Fired 1 ms apart: A (the host) got her, B refused "Player is talking to Marigold Potts", no dialogue on B. Committed build, fired 10 ms apart with B first: the same (the host's own Use always wins within a round trip). **B a second first: B got her, A's Use refused at once** ("Player2 is talking to them"); the test aid called her from 140 m away, so the game's midpoint blocking put Marigold and B's hobbit halfway (9.31, 9.09, -50.07, yaw 181.7 on both). After B's goodbye the host took her back where B left her and she walked back to the Ivy Bush, B 0.3 m behind. **Every race ended with Marigold at the same place and facing on both games, no talker left.** |
| **The Talk prompt** | With A talking to Marigold, B walked up to her: the game highlighted her and the Talk prompt was greyed (screenshot); B's Use did nothing (refused at once, `refusedOwn` 1). After A's goodbye the prompt was normal again (screenshots side by side). |
| **A villager near B, 138 m from A** (B warped to the Cotton Farm) | First build: on the host Rosie walked but **her generic animations stayed "Waiting"** while B's copy played them: her routine would have stalled on the host (an animator culled for invisibility does not evaluate; the host does not draw her). Fixed (the host animates such villagers always while a remote hobbit is near). Committed build: the host's Rosie animator `AlwaysAnimate`, `animatedForRemoteHobbits` 1, her operate animation "Playing" on both, and for 2 minutes she went operate → end → walk → operate (-9.3, -103.7 and -7.3, -105.2) on the host, B showing each new generic (#1 to #7). |
| **Bandwidth and frame time** (`multiplayer_perf {seconds: 10}` on both) | The host sent `NpcState` at 623 bytes/s in 6.19 packets/s (100.6 bytes each) for 15 villagers out, B received the same; a whole host's traffic 897 B/s (`HobbitMove` 69, `Clock` 33, `WorldActionResult` 172). Both games at 57-58 fps (vsync 60), frame time 16.65-17.24 ms mean. The NPC code itself (committed build's timer): **about 0.07 ms a frame on either game**, its maximum over 10 s 0.1-0.6 ms; single spikes of 3.1 and 7.1 ms on B once each. |
| **A shared night** (`debug_time {hour: 21}` and `sleep` on A) | At 9 PM twelve villagers walked off at once, each 0.5-0.8 m behind on B. A's bed ended the day for both (G-23). **In the morning every villager matched** (same scenarios on A, the same places on B; walkers within 0.47-0.53 m, standing ones equal; 8 s later all equal but three walkers). B released its villagers at the date change and took them out again at the host's places. A's autosave written (discarded afterwards). |
| **B leaves and rejoins** (quit, main menu, Multiplayer) | B back at its bedside spot (G-21); every villager equal on both but Orlo (0.41, walking). |
| **Checks** | No exception from this mod on either game; A: one `NullReferenceException` in `NavigationBird.ChangeStatus` (the game's, BUG-50's kind) and BUG-67's two detector errors. |

### Found and fixed
- On the host a villager near a client's hobbit and far from the host's own never finished a generic animation: the host hides its renderers and the villagers' animators cull completely when not visible, so its operate's end animation never ended (its routine would wait until the next scenario). The host now sets the animators of the villagers it animates for a remote hobbit to animate always, and puts their culling back when the hobbit leaves (`NpcSync.TickAnimationReach`).
- A client's request could have been granted in the frames between the host's own Use and its dialogue registering its scenario: the host now holds the villager from its Use.

### Not exercised
- A villager's props or art offset (sitting) on a puppet; a dialogue a client's story starts by itself (told); a talker leaving mid-dialogue; two clients; an area a client decides (`Host Streams For Remote Hobbits` off); Steam.

## 2026-11-21 — relationships and fellowship (A-03), Photon, one machine

Backlog A-03: each player's friendship with the villagers, what they know of them and the rewards waiting for them in a villager's dialogue are their own (a client's kept in its record on the host, with A-11's progress); the village points (the fellowship meter, "Become a Local") are the household's, a global world action told, not asked. Two instances: A hosts (Continue: 4th Summer 1390 at the Ivy Bush; A's friendship: Orlo level 2, everyone else level 1; 31 village points), B joins from the main menu, new to the world. Before B joined, A queued a reward of its own with Old Noakes (`debug_reward_queue`, Reward_LST_Completion). Saves backed up first (`20261121-191604-before-a03-relationships`). Two game starts of each, both on the build that was committed (TOTS_Control's change below deployed for the second). Fingerprints are `multiplayer_progress`'s `relationships`.

| Step | Seen |
|---|---|
| **B joins, new to the world** | "This player has no RelationshipManager in this world: new to this world: every villager at the start level (the save's, the host's, was ... Orlo_Proudfoot 2 (30 XP)); the household's 31 village points kept"; "no DialogueRewards ... (the save's, the host's, 1 taken out: Reward_LST_Completion from Old_Noakes)". B: no friendship above the start level, no waiting reward, 31 points. A's record of B: the same fingerprints (`e8e6598a1319`, `18d14ed3041c`). |
| **A reward for B, waiting with Old Noakes** (`debug_reward_queue` on B) | In A's record of B 5 s later; A's own list unchanged (its LST reward, `2d830d07c482`). |
| **B claims it in Old Noakes' dialogue** | B talked to Noakes (its copy of the story is the host's, so the opening story conversation played on B; its first run also took B through Noakes' fishing tale on B's game, which unlocked the rod for both: A-11). "I heard you have something for me?": Cream and Milk into B's backpack, 20 coins, **+15 village points: told the host, on A 0.23 s later (31 → 46)**, B's waiting list empty on B and in A's record. The reward gives no friendship. Met Old Noakes: true on B, still false on A. |
| **Village points from the host and a set** | A's `debug_fellowship {add: 5}`: B 46 → 51; B's `debug_fellowship {villagePoints: 60}`: told the host, A 51 → 60. Each change in both games' round logs; B's record's friendship fingerprint unchanged by points (the block leaves them out). |
| **B's friendship with Noakes to level 2** (`debug_relationship`) | On B and in A's record (Old_Noakes 2, 20 XP; `c21ff7778149`), the game queued the level's reward with Noakes **on B only** (Reward_Old_Noakes_Level_2, in B's record); A's Noakes still level 1, A's waiting list unchanged. |
| **A saves, both restart, B rejoins** | A's checkpoint held B's record (`save_contents`: Noakes 2, the level reward). After A's Continue and B's join: "This player's RelationshipManager from the host's record: Old_Noakes 2 (20 XP) (the save's, the host's, was ... Orlo_Proudfoot 2); the household's 60 village points kept", "DialogueRewards ...: 1 waiting: Reward_Old_Noakes_Level_2 (the save's, the host's, 1 taken out: Reward_LST_Completion)": **the same fingerprints as before the save** (`c21ff7778149`, `6d211391292e`), 60 points on both. |
| **B claims the level reward after the rejoin** | In Noakes' dialogue ("I do, you've done well..."): its recipe, Magnificent Summer Fish Soup, **into the household Recipes on both games under B's ID 4294967447** ("[StorageMove] Done here for Player2: 1 new Magnificent Summer Fish Soup (a reward) into the Recipes", A-05's path); its village point told and taken (60 → 61 on both); the waiting list empty on B and in its record. |
| **Friendship gates a villager's offers: B at level 3** | `debug_relationship {level: 3}` on B (the level 3 reward queued on B only). Noakes offered B "Would you like to trade, Mister Noakes?" (his trades are for levels 3 to 10): `debug_handins` 4 valid trades on B, none on A (level 1). B traded 2 Ruby Taters for a Dunno on the game's trading screen (`dialogue_trade`): **the taters out of B's backpack and A's mirror of it, the Dunno in both under B's ID 4294967450**. |
| **Checks** | No errors from this mod on either game; one `NullReferenceException` in `DialoguePanel.InitDialogue` on B during the story dialogue (in the harness's postfix's frame, not this mod's). |

### Found
- No reward in the game's data gives friendship XP: 0 of its 473 rewards (TOTS_Control's `debug_rewards`, which now shows each reward's points); each villager's friendship level reward gives 1 village point. Friendship rises only from dialogue scripts (story steps and their hand-ins), shared meals and the debug panel. Every cost hand-in ("a gift in dialogue") is a later step of the story than the test save's, so none was reached; friendship rose through the debug panel's calls, which are the same `RelationshipData` calls the Articy instructions make.
- `NPCKnownInfoLookup` (what a player knows of a villager's likes) is only filled by the game's debug panel in this build: kept per player, seen only empty.

### Harness (TOTS_MCP, not this mod)
- `modal_advance` hit A-11's `NullReferenceException` at the rod tutorial's second action prompt (the game's `TutorialPrompt.OnConfirmButtonClicked` closes the prompt, then `ActionSimulator.Simulate` throws on a prompt with no action) on both games; the fishing job closed the tool wheel. Fixed in TOTS_Control: the throw is caught (the prompt has closed), and a tool wheel left open with no prompt on it is a blocker `modal_advance` closes (`InteractionGameState.CloseToolWheel`). Deployed for the second start; the rod tutorial did not come up again, so the fix is not seen in game.
- `debug_rewards` shows each reward's friendship XP, village points, coins and club XP, and `friendship: true` keeps those with friendship XP (seen: none).

### Not exercised
- A story hand-in or a shared meal raising friendship; a preference learned in play; two players earning village points in the same moment; a reward mailed from a dialogue ("have it delivered") on a client; a rejoin without a save; more than one client; Steam.

## 2026-11-21 — unlocks, clubs, tutorials (A-11), Photon, one machine

Backlog A-11: unlocks are the household's (a global world action told, not asked); each player's clubs, club missions and tutorials are their own, a client's kept in its record on the host. Two instances: A hosts (Continue: 4th Summer 1390 at the Ivy Bush; the clubs not yet joined on this save, 19 unlock keys), B joins from the main menu, new to the world. Saves backed up first (`20261121-184528-a11-start`). Three game starts of A and four of B; the last two of each on the build that was committed (the first had the bug below; the second lacked `multiplayer_test_club_mission` and `save_contents`'s `progress`). Fingerprints are `multiplayer_progress`'s.

| Step | Seen |
|---|---|
| **B joins, new to the world** | B's clubs started afresh (all level 1, 0 XP: the save's, A's, were the same), no claimed mission, the world's board (20 missions, 04/01) and tutorials (9 of 64 done) kept. Run 1: B's `TutorialManager` never counted as read, so B never sent its progress (fixed, below). |
| **B unlocks the clubs** (`debug_unlock Feature_Clubs`) | Told to the host, repeated on A ("Player2 unlocked Feature_Clubs: unlocked here"): `clubsFeatureUnlocked` true on both, unlock fingerprints equal. |
| **A unlocks the fishing rod** (run 1) | On B 0.3 s later, its tool **made under A's item ID 1973** ("its 1 item(s) made here under the same IDs"); each game showed its own "Fishing Rod Unlocked!" card and B recorded the fishing overview tutorial as its own. `multiplayer_item_ids` clean on B. |
| **B unlocks the rod** (run 2, a fresh world) | The tool made on B as 4294967441 (slot 1 #145) and **on A under the same ID** in the Tools inventory; both games 21 keys, fingerprint `775d3694d0e3`; each showed its own rod tutorial. |
| **B earns club XP** | `debug_club cooking addXp 40`, then two Blackberries picked (`gather`: Foraging +2) and a Honeyed Chub caught at Ruby's Pond with the game's minigame (`fish_catch`: Fishing +2): **on B and in B's record on A** (Cooking 40, Foraging 2, Fishing 2; fingerprints equal, `e5a6b01332a4`), **A's own clubs all 0**. The catch showed B the game's "Fishing has two parts" tutorial step: **B's only** (A's `TUTORIALS_FISHING_CATCHING` still not seen). One more key was unlocked on the way (22 on both, equal fingerprints; which one was not looked up: likely the map place B walked into). |
| **A saves, both restart, B rejoins** | A's checkpoint wrote B's record (`multiplayer_progress` on A, `save_contents`). After A's Continue and B's join: B's clubs back (fingerprint `90e6e8bfe437`, as before), its missions' fingerprint as before, its seen tutorial step still seen and still unseen on A (the only difference in the two games' tutorial lists); the clubs feature and the rod held on both (22 keys, `85e9cd78f9af`). The loading tips' tutorial moves a step at every load, so the tutorials' whole fingerprint is not compared across loads. |
| **Club missions** | B claimed two foraging missions (`multiplayer_test_club_mission`: Penny Bun and Hedge Mustard, 8 each); picking three Hedge Mustard counted 3/8 on B and in A's record (fingerprints equal), Foraging 5 XP; A has no missions. B quit and joined again with no save in between: both missions back from its record at 3/8, and a fourth pick counted 4/8. |
| **A unlocks the chickens** (`debug_unlock Unlock_Chickens`) | On B at once; 24 keys on both (`1d91dc406bf9`); each game showed its own "Chicken Coop Unlocked" slideshow. |
| **A shared night** (`sleep` on A, B brought beside the bed) | Each game drew its own board for 05/01 (A's missions `dfed0fe38b5f`, B's `74f5e6ee32eb`); B's claimed missions kept; A's night autosave held B's record with the new board (`save_contents` `progress` fingerprint `c4bedbab33ad`, B's own). |
| **Checks** | `multiplayer_item_ids` clean on both games at the end; no errors from this mod on either (A: BUG-67's detector error twice and one NavMesh warning from A's walk to bed). |

### Found and fixed
- The game's `TutorialManager` is one of its persistent systems and reads a world's save before the first world has made this mod's records' manager, so the joiner's read went unnoticed and its progress was never put in place nor sent (run 1). The reads are noted statically now (`Progress_Patches`).

### Harness (TOTS_MCP, not this mod)
- `modal_advance` stops with a `NullReferenceException` after the rod tutorial's "Open the Tool Wheel" action prompt, leaving the tool wheel open; `ToolWheel/CloseMenu` does not close it while that prompt runs. A fishing job (`fish_catch`, which closes the wheel through the game's `EquipTool`) got both games out.

### Not exercised
- A club level up (its toast, its reward with the club's leader) and a mission handed in: no XP source on the test save reached 150 XP, and the hand-in is the leader's dialogue.
- A cooked meal's XP (the fishing catch stood for "cooks or fishes").
- An unlock from a quest step or a letter's reward, a home room or garden area, an unlock whose listener is not loaded on the repeating game, a refusal (`noAnswer`).
- A player new to the world whose own save had other tutorials (they start from the world's), the skip-tutorials setting per player, more than one client, Steam.

## 2026-11-21 — the host's bed ends the day (G-23), Photon, one machine

Backlog G-23: the host's bed ends the day for everyone (every other player warped beside it), a client's bed only says so, at midnight everyone passes out where they stand. Two instances: A hosts (Continue: 4th Summer 1390 at the Ivy Bush), B joins from the main menu. Saves backed up first (`20261121-181500-before-g23`). One game start of each, on the build that was committed. Times are each game's wall clock (UTC, one machine), from `multiplayer_status` `night` and the logs' `[Night]` lines.

| Step | Seen |
|---|---|
| **B's `debug_time`** (20:00) | Refused: "Not setting the clock to 04/01/1390 20:00: the host owns the clock ... (G-10)"; B's clock unchanged. |
| **Night 1: B at the orchard, A goes to bed** (`sleep` on A at 8:07 PM; B 174 m away at (-142.5, 11.3, 35.6)) | A's plan (wake 05/01 06:00, B's spot (2.50, 9.46, -61.11) beside the bed, the bedside spot farthest from A) at 05:17:25.970; **B warped there at 26.242** (272 ms; 174.3 m), its bed night set up 4 ms later, its question skipped as it showed (26.260). Night cutscene: A 27.125, **B 27.350** (225 ms apart). Both woke **05th Summer 6:00 AM**, A where it stood at the bed, B at its spot; A shows B's hobbit there. A autosaved; B: "Not autosaving". |
| After night 1 | `multiplayer_forage` 4 areas on both, all equal; `multiplayer_shops` 7 shops equal; the garden equal (empty). |
| **B uses the bed** (8:31 PM; the harness's `sleep`, from 3 m away: next to the bed the `LE_Intro_Bed1` prompt takes the highlight, as in G-19) | The page: "In multiplayer the host ends the day: you will sleep when the host goes to bed.", **Confirm greyed out** (screenshot); the harness closed it with Cancel (`phase: refused`). Opened again with Use: the same; **a forced confirm (`modal_answer confirm`) refused**, the page kept. Clocks: 9:07 PM on both, running; 9:26 PM on both while B's page was up. |
| **Night 2: A goes to bed while B's page is up** | A's plan at 05:20:39.688; B went on from its page into the host's night at 39.926 (238 ms; "the host's bed (from its own bed's page)"). Night cutscene 40.820 / 41.100 (280 ms). Both woke **06th Summer 6:00 AM**. Forage, shops, garden equal. A planted two lettuces after it (equal on both). |
| **Night 3: nobody in bed, A at home and B at the orchard** (`debug_time 23:56` on A) | At midnight: A's plan 05:22:28.733, B's 29.117; both "passing out" where they stood (A at (2.56, 9.52, -58.42), **B at (-142.49, 11.29, 35.61), not warped**: A's view of B unchanged). Passing-out cutscene A 30.479, B 30.238 (**241 ms**). Both woke **07th Summer 9:00 AM** at the home: A at the bedside, B at (0.25, 9.46, -65.95), the game's pass-out spawn by the home. Forage, shops, garden (the lettuces' stage and progress) equal. |
| **Night 4: B at the orchard again, A goes to bed** (A's view of B sampled at 4 Hz) | A's plan 05:23:40.015; B warped at 40.239 (224 ms); **A showed B at the bedside by 40.779** (≤ 0.76 s after the plan; the sample before was at the orchard). Night cutscene 41.258 / 41.579 (321 ms). Both woke **08th Summer 6:00 AM**. Shops and garden equal; **forage differed** (BUG-70, below). |
| **A's autosaves** (4) | Each held both records (`multiplayer_save_contents`: B at its bedside spot (2.50, 9.46, -61.11), its inventory, fishing counters and mail). B wrote no file; it refused four autosaves. The save folder had only A's `[AutoSave]MrPlayer Tunnelly ...` files. |
| Errors | None from this mod (the harness's usual `Start() can not take parameters` at launch). |

**Found BUG-70:** after night 4, two `Forageable_Butterfly_Cups` items (World_3_1 and World_3_2, one each) were shown on A and in the Null context on B, the same item IDs; every other spawner equal. B warped away and back by day, reloading both areas from A's copy: still different, so a client's area reload, not the night.

**Not seen:** a client busy in a menu, dialogue or cutscene when the host goes to bed; more than one client; a bed with no free bedside spot; the host's debug "next day" with a client; G-19's waiting (off); Steam.

**After the run:** `save_discard_new` deleted A's four autosaves; both games quit; `save_restore {20261121-181500-before-g23}`: 17/17 identical (checked against its manifest); `game_transport {restore: true}`: the config byte-identical.

## 2026-11-21 — mail (A-05, BUG-69), Photon, one machine

Backlog A-05: each game's mail is its own player's, a client's is kept in its record on the host, and a reward's items for a household inventory are the household's (`StorageMove` op `Add`). Two instances: A hosts (Continue: 4th Summer 1390 at the Ivy Bush; A's mailbox: two unread letters from Orlo, one archived), B joins from the main menu, new to the world. Saves backed up first (`20261121-174202-before-a05-mail`). Four game starts of each; the last on the build that was committed (the third lacked only the save check's `mail`). Letters were sent with the harness's `debug_mail` (a letter by ID, as the game's debug panel; or a reward in the giver's instant overflow letter, as "please have the goods delivered" does) and read and claimed through the game's own mailbox screen (`mail_open`, `mail_read`, `mail_check`).

| Step | Seen |
|---|---|
| **The join** (first build) | B's mailbox showed A's three letters: the game registers `MailManager` after the world's read and reads its block as it registers, so the apply at the records' read found no `MailManager` ("no MailManager"). **Fixed:** the apply waits until the records, `MailManager` and `RewardsManager` have all read, whichever is last. |
| **The join** (rebuilt) | B: "This player has no mail in this world (after the mail read): an empty mailbox … the save's 3 letter(s) and 0 mailed reward(s) (the host's) taken out"; its first inventory message carried its (empty) mail. A's mail unchanged. |
| **A reward letter for B that waits for the morning** (`debug_mail {mail: Mail_Meal_Reward_Nefi_1}` on B) | Queued on B with its reward; in B's record on A within a second (`multiplayer_status` `inventories` `mail`: queued 1, reward `Reward_Nefi_Completion_Shared_Meal_1`); A's mail unchanged. |
| **Willow's level-10 reward mailed to B** (`debug_mail {reward, giver: Willow_Took}`: her instant overflow letter) | B's mailbox screen listed that letter only, none of A's. B claimed it: Willow's Other Pillow and a Curved Barrel Bench into B's Storage, and **into A's Storage under B's IDs 4294967439 and 4294967440** (`StorageMove` op `Add`, asked of the host). |
| **The first night** (both in bed) | **Found BUG-69:** B left the room as the night began ("the host's world did not arrive within 120 seconds"), carried on alone and wrote an autosave of its own. The join wait polled the game's save operation every 100 ms, but a load from received bytes holds it for a frame or two, so the wait missed it and gave up 120 s on. **Fixed:** the wait also ends when the join handshake reaches its world-loading phase (`SyncPacketService.Phase`), on a real-time delay; the stray autosave was moved aside. A's autosave kept B's record, its mail included (Nefi's letter still queued, Willow's read and claimed). |
| **B's rejoin** (both restarted; A continued from its autosave and hosted) | B: "Multiplayer loading world (join LoadingWorld)"; "This player's mail from the host's record (after the mail read): 1 letter(s) in the mailbox … 1 queued … 1 reward(s) put in"; fingerprint `08163a7e431f` on B and in its record on A. |
| **A shared night** (both in bed, 5th → 6th Summer) | **Nefi's letter arrived on B** (unread, its attachment waiting), Willow's archived; B's record on A the same (`7840abd4e127`). **A's mail unchanged:** its two unread letters, nothing new. Only A wrote an autosave. |
| **B claims** (Nefi's: a Dwarven Bench; Young Tom's level-10 reward in his overflow letter: an Outdoor Table, Beef, Mutton) | The furniture into Storage on both games under B's IDs (4294967443 and the table); **Beef and Mutton into B's backpack and A's mirror of B under the same IDs, 4294967445 and 4294967446**; B's mail and its record equal (`d839a60e17bf`). A letter that came while the screen was open showed only after the screen was opened again (the game's own). |
| **Per player both ways** | A reward mailed to A (Daisy's overflow letter) showed on A only; B's mailbox never showed A's letters, nor A's B's. |
| **A's save, a reload of both, B's rejoin** (B with Daisy's meal letter queued and Noakes' overflow letter unread; `save_checkpoint` on A: B's inventory and mail collected in 0.49 s) | The save (`multiplayer_save_contents`, new `mail`) held B's record with both (`6b8d8bd7607a`). Both quit, A continued and hosted, B joined: **B's mail `6b8d8bd7607a` again** (the queued letter, the unread letter with its reward; "the save's 4 letter(s) and 1 mailed reward(s) (the host's) taken out, 2 reward(s) put in"); A's own (`16abc68a6a49`) as before the save. B claimed Noakes' letter: two Longfin Eels into B's backpack and A's mirror (4294967449, 4294967450), a Bundle of Reeds into Storage on both. |
| **The host's own reward** (A claimed Daisy's letter: The Dearest Sheep, two Strawberries) | The painting announced and in B's Storage too; the strawberries A's own. |
| `multiplayer_item_ids` | `ok` on both after the claims (2374, later 2378 items, the same on both; no ID in two places, none missing). |
| Errors | None from this mod. The game's `NullReferenceException` in `MailListUIItem.UpdateMailStateIndicators` at every read and claim (the harness's notes: it does its work first). |

**Not seen:** a refusal of a reward's household items (the storage has no limit); a reward given in a giver's dialogue (the same hook; mail only was tried); a client's own "please have the goods delivered" in a dialogue (the test aid mails the same way); a story letter or a pass-out letter; a third player; Steam.

**After the run:** `save_discard_new` deleted the checkpoint and A's two autosaves; both games quit; `save_restore {20261121-174202-before-a05-mail}`: 17/17 identical; `game_transport {restore: true}`: the config byte-identical.

## 2026-11-21 — fishing (A-07), Photon, one machine

Backlog A-07: a fishing location's fish shadows are its area's authority's (`FishingSpots`, announced), every other game mirrors them, and a shadow is one fisher's at a time (`Fishing`, claimed when it notices a lure). Two instances: A hosts (Continue: 4th Summer 1390 at the Ivy Bush; the Beginner Rod given with `debug_unlock` before B joined, as the save has none), B joins from the main menu (its record in A's save puts it 14 m from Pond_Home). Saves backed up first (`20261121-165836-before-a07-fishing`). Run 1 on the first build; run 2, after A's autosave, both games restarted and B's rejoin, on the build that was committed. The harness's `fish_catch` plays the game's own minigame (cast, hook, reel, keep or release).

| Step | Seen |
|---|---|
| **The join** (run 1, first build) | B had Pond_Home with one shadow of its own (key `02000001`, spawned before it was synced) and no state from A; A had no Pond_Home: **the game switches a location off when the local player is over 50 m away** (`FishPerformanceManager`), and A was 53 m off. B's state request was refused `gone` ("not loaded here"). **Fixed:** in a shared world a location stays on while any hobbit, remote ones included, is that close. |
| **The join** (rebuilt) | A decides Pond_Home (World_2_2) and announces it; B's three shadows are A's (keys `01000001`, `01000008`, `01000009`): fingerprint `ae3c35b6` on both, places within 0.8 m (read a moment apart). |
| **B catches a fish** (`fish_catch`) | A Honeyed Chub, kept: claim granted, retire told (`decidedForOthers` 2 on A, `catchesCountedForOthers` 1); count 0 → 1 and the shadow gone **on both**, fingerprint `3c626277` on both, places within 0.02 m. The fish in B's backpack and in A's mirror of B as **4294967440** (B's range); B's counters (total 4) in its record on A, A's own 0. |
| **A watches B** (A walked onto the pier; `multiplayer_status` remote hobbit animation sampled every 1.5 s) | B's hobbit on A: walking with the rod, then the fishing generic animation; **waiting: `GenHobbit_Fishing_Idle_02a`** on the "OVR Action" layer; **reeling: `GenHobbit_Fishing_Spectrum_B_01a` / `_N_01a`** blended; A's table showing B holding its shadow (`01000021`) meanwhile. Screenshots: A's view of B at the pier's edge, rod out over the water, while it waited and as it reeled; B's own view of the fight at the same moment. 879 animator values recorded on B for one catch. |
| **Day-period changes** (Morning → Afternoon by the clock; Afternoon → Evening with `debug_time` on A; Evening → Night) | The game's own despawn on both, the host's respawn mirrored: count reset and the same new shadows on both (`8a628d91`, `368475de`). |
| **One shadow, both at once** (`multiplayer_test_fish {key, at}` on both, the same millisecond) | A (the host) claimed it at once; B's request refused `gone (held by actor 1)`; held by A on both games, fingerprints equal. B 0.3 s first: **B got it** (granted), A's own claim refused at once ("held by actor 2"); held by B on both. Release (`op: release` on B): free on both. |
| **Both fish Pond_Home at once with the minigame** (`fish_catch` on both, started together; A on the south-west bank, B on the pier) | Each lure drew its own shadow: A held `01000065`, B `01000067`, on both games; both reeled at the same time; **A landed a Bywater Bleak of 4.12, B one of 3.66: the weights of the shadows they held**; afterwards the same three new shadows on both (`ee0ed789`). In an earlier try, with B 0.8 m in front of A, A's rod would not cast from that spot (the harness aims from a spot whose 3 m test point was over the pier; it also failed there with B away), while B caught. |
| **A shared night** (`debug_time` 23:58 on A: both passed out at midnight, the day summary's Continue on each) | 05th Summer 9:00 AM on both; **all five loaded locations equal** (Pond_Home `18b4524c`, three new shadows; the four empty river locations). A's autosave written. |
| **The save** (`multiplayer_save_contents` on A's autosave) | B's record with `fishingCounters: 31 fish, 5 not caught lately (total 28)`. |
| **Reload** (both quit; A continued from the autosave and hosted, B joined from the main menu; run 2) | B's log: "This player's fishing counters from the host's record (after the save read): … total 28"; its first inventory message carried them back. Spots equal (`3cca1279`). Claim race again: A got it, **B showed A as the holder at once** (run 1 showed "someone" until the next state; fixed). B caught a Dawn Dace (released: B's backpack was full): count 0 → 1 and fingerprints equal (`f388a0b3`); A applied B's cross-fades (3 played, 1 skipped: a state the animator lacks) and 148 values on the remote rod's animator. |
| `multiplayer_item_ids` | `ok` on both after every step (no ID in two places, none missing). Each game makes a held copy of the rod when its player equips it (in no inventory). |
| Errors | None from fishing on either game. `Animator.GotoState: State could not be found` / `Invalid Layer Index '-1'` at every cast: the game's own (BUG-68), repeated on the remote hobbit in run 1; no longer repeated in run 2. |

**Not seen:** a refusal reaching a fisher whose shadow was coming to the lure, or after the hook; a shadow losing interest because the lure moved (only the test aid's release); a client-owned area (`Host Streams For Remote Hobbits = true`); a full backpack's swap; the line, lure and fish in hand on the other game (not done); a third player; Steam.

**After the run:** `save_discard_new` deleted A's autosave; both games quit; `save_restore {20261121-165836-before-a07-fishing}`: 17/17 identical; `game_transport {restore: true}`: the config byte-identical.

## 2026-11-21 — cooking (A-06), Photon, one machine

Backlog A-06: the kitchen is one cook's at a time, and a meal's pantry ingredients and a meal stored in the pantry are world actions the host decides; the cook plays the meal on their own game. Two instances: A hosts (Continue: 4th Summer 1390, at the Ivy Bush; warped into the home), B joins from the main menu (new to the world: Oats, Milk, 2 Rhubarb of 2 stars in its backpack) and warps into the home. Before each run A put better ingredients into the pantry with `debug_give` (Oats, Milk, Rhubarb, 4 stars; shown as 3) so the cook job's "best quality offered" takes the pantry's. One kitchen (`CookingController`, in no streamed scene). Run 1 on the first build, run 2 with the cook's animation, run 3 (the committed build) after a fix found in run 2. Saves backed up first (`20261121-161646-before-a06-cooking`).

| Step | Seen |
|---|---|
| **B cooks into the pantry** (run 1; `cook {recipe: Silky Porridge with Tangy Rhubarb, store: pantry}` on B) | The kitchen granted in **0.56 s**, the four pantry ingredients (Rhubarb 1977, 1978, Oats 1973, Milk 1975) in **0.51 s**, the meal stored in **0.48 s**; 33 s in all. Both pantries: the four IDs gone, the meal **4294967439** (B's range) in both; B's backpack untouched (its own Oats, Milk, Rhubarb, also in A's mirror). |
| **A uses the kitchen while B cooks** (`multiplayer_test_cook {op: start}` on A) | Refused at once on A: "Player2 is cooking there". |
| **B closes; A cooks; B tries** | The kitchen free on both games; A cooking at once (the host); B's Use refused at once ("Player is cooking there"). |
| `multiplayer_item_ids` | `ok` on both (2117 items). |
| **What A saw of B's hobbit** (run 1) | At the counter's animation origin, the generic animation started, but standing idle: the "Cooking Action" layer in an empty state (B's own played `GenericHobbit_Cooking_Recipe_Idle_01a`). The cook's poses are animator integers and triggers the game sets; G-07 did not carry them. **Added:** the animation block carries them while cooking. |
| **B cooks into the backpack** (run 2) | Four pantry ingredients again; the meal 4294967439 in B's backpack and in A's mirror of B under that ID; the pantry equal on both. **A showed B's poses**, sampled every 1.7 s for 45 s: recipe idle, chop select / action / deactivate, assembly at the chopping board, powder, liquid, the same clips as B's own, at most a step behind. |
| **The last Milk, at once** (B's slots holding four pantry items; `multiplayer_test_cook {op: confirm, at}` on B, `multiplayer_test_storage_move {item: Milk, to: backpack, at}` on A, the same millisecond) | A (the host) took Milk 1976; B refused `gone` ("1 of the 4 items are no longer in the Pantry"), back on the recipe screen, its Rhubarb ×2 and Oats back in the pantry on both games, the Milk not (`slotItemsNotPutBack` 1); no ID in two places (2118 items, `ok` on both). |
| **B 0.3 s first** (A put the Milk back; B's slots filled again) | **Found:** B refused its own confirmation at once ("Milk 1976 was taken by another player meanwhile"): it still remembered the Milk from the race, although the Milk had come back to the pantry and B had picked it again. **Fixed:** a pick into a slot forgets that mark. Run 3: **B got all four** (0.50 s), A's take found no Milk; B finished the meal and stored it in the pantry (0.48 s): the meal in both pantries, the pantries equal, `ok` on both. |
| **The kitchen, at once** (`multiplayer_test_cook {op: start, at}` on both) | The same millisecond: the host cooked, B refused `notReady` by the host in 0.46 s. B 0.3 s first: B cooked (granted in 0.58 s), A refused at once. |
| **B leaves the room while cooking** (`multiplayer_leave`) | A's table emptied (A alone in the room), and A could cook. |
| Errors | None from cooking on either game. |

**Not seen:** a seasoning from the pantry (Hedge Mustard put in the pantry, but the porridge, the one recipe B could cook, has no seasoning step; with it in the pantry the harness's cook job took about 10 s per preparation step, not looked into), a full pantry when storing (the meal then goes to the backpack), late answers, the host announcing a leaver's kitchen to a third player, more than one client, Steam.

**After the run:** no save was written (`save_discard_new`: nothing new); both games quit; `save_restore {20261121-161646-before-a06-cooking}`: 17/17 identical; `game_transport {restore: true}`: the config byte-identical.

## 2026-11-21 — home styling (A-12), Photon, one machine

Backlog A-12: a styling screen's commit is a world action the host orders; every game repeats it with the game's calls. Two instances: A hosts (Continue: 4th Summer 1390), B joins from the main menu; both walked into the home (`HouseInterior`, 173 styled surfaces in 16 categories, unlock area 1 of 5 unlocked). The build that was committed.

| Step | Seen |
|---|---|
| **The join** | `multiplayer_styling` fingerprint `abbbb6d49708` on both, no universal styles. |
| **B restyles a room's walls** (`multiplayer_test_style {category: WallStyling, style: WallPinstripeRed, room: 01}`, Apply here) | 9 surfaces saved on B; the host decided it, B's answer in **0.48 s**; A styled the same 9; fingerprints equal (`05bbd0b75846`). |
| **B a floor** (FlooringTile02) | 1 surface: the game's "room" for Apply here was a passage (`Passage03`, its own `DecorationAreaContents`); equal on both. |
| **A puts the walls back** (FlowersLight02 on the same surface) | Announced by A, applied by B (9 surfaces); equal. |
| **Both at once**, one surface, different colours (`test_style {at}` on both) | Fired 8 ms apart: A's own decided first, B's request after: **both ended on B's BrickRed**. B 0.3 s first: B's request took 0.65 s, A's still decided first: both on B's GrungeOlive. B 1 s first: B's decided first, A's last: **both on A's PinstripePurple**. Fingerprints equal each time; B applied A's change and then its own again, in the host's order. |
| **Apply everywhere** (B, floors, FlooringStone01) | Every floor of the unlocked rooms Stone01 on both, the universal style `FloorStyling = FlooringBaseStyle / FlooringStone01Style` on both; A's screenshot shows B's stone floor (`a12_A_sees_B_stone_floor.jpg` in the session notes). |
| **The styling screen on B** (decorate mode, aim at Room02's wall, Style; StylingUI PrevStyle twice, ApplyStyle) | The game's Home Styling page (Wall Colours); Apply Here sent the change (5 surfaces, FlowersDark02), applied on A; equal (`80e1cfe874f5`). |
| **A restyles the wall B's open page is on** | B's page refreshed and showed A's Sunny Sky Pinstripe as applied (`stylingPagesRefreshed` 1); closing B's screen changed nothing (`abf0ee7b9c7e` on both, no previews left). Opening the screen re-saved nothing (no set-up change sent). |
| **A saves, B leaves and rejoins** (`save_checkpoint` on A; B quit, joined from the main menu) | `abf0ee7b9c7e` on both, the universal style kept. |
| **Reload** (both quit; A continued from that save and hosted; B joined) | `abf0ee7b9c7e` on both again. |
| **A window's shape** (B: WindowStyling WindowBrickSemiCircle on one window, an item-by-item category) | 1 surface; the linked categories in that surface and the linked exterior wall (`HouseInterior#349`) took the brick shape on both; the brick window's prefab made on both games; equal (`a859f69c80f2`). |
| Errors | None from styling on either game. |

**Not seen:** a refusal and its putting back, a set-up re-save, a client-owned home scene, more than one client, Steam.

**After the run:** `save_discard_new` deleted A's checkpoint; both games quit; `save_restore {20261121-154541-before-a12-styling}`: 17/17 identical; `game_transport {restore: true}`: the config byte-identical.

## 2026-11-21 — shops (A-04, BUG-63), Photon, one machine

Backlog A-04: the shops' stock is the host's, a purchase is a world action the host decides, the coins are each player's, and only the host restocks (BUG-63). Two instances: A hosts (Continue: 4th Summer 1390 at the Ivy Bush, "Player", 220 coins), B joins from the main menu ("Player2", 200 coins, its record in A's save). Saves backed up first (`20261121-151701-before-a04-shops`). Run 1 on the first build; run 2, after a fix found in run 1, on the build that was committed.

| Step | Seen |
|---|---|
| **The join** | 7 shops (251 items) with the same fingerprint on both games (`multiplayer_shops`); items by slot equal (slot 0 1966, slot 1 143). |
| **B buys through the shop screen** (`shop_buy {item: Egg, npc: Young Tom Cotton}`) | The confirm ran; the coins moved **545 ms later** (the harness's new `pending` wait): B 200 → 179, an Egg in B's backpack. On A: Young Tom Cotton's stock 36 → 35, B's mirror 179 coins with the Egg under the host's ID (1732), A's own 220 unchanged; B's stock the same (fingerprint equal). |
| **Furniture** (B: `shop_buy {item: Washing Brush, npc: Fosco Burrows}`) | 527 ms; B 179 → 169. The brush (1876) in the Storage on both games, Rollo's stock 95 → 94 on both, A's mirror 169. |
| **The last one, at once** (`multiplayer_test_buy {item: Coney, at}` on both) | Fired 8 ms apart. A (the host) got Coney 1721 (220 → 181); B refused `gone`, its 169 coins kept, none held back. The Coney only in A's backpack; stock 34 on both. |
| **B first** (B at T, A at T + 0.6 s, the last Chicken) | B got it (169 → 119, mirror 119, Chicken 1716 in B's record on A); A's fired with none left. |
| **A's own screen with a transaction open** (A: 2 Beef, max; B: `multiplayer_test_buy` 1 Beef) | **Found:** B was refused `gone`, and A's confirm bought 1 of 2 (paid 78). The host's screen previews its selected stack's first item (a shown context), and the host counted a shown item as held. A's purchase still reached B (stock 32 on both). **Fixed:** a shop preview no longer counts as held (it still stops the item from being destroyed). |
| **B sells** (`shop_sell {item: Egg}`) | B 119 → 135, on A's mirror 135; the Egg destroyed on A (G-14's message); the stock unchanged on both (32). |
| **Night 1** (A's clock to 23:58; both pass out together) | Before: slot 0 1965, slot 1 143 on both; stock 246. After: **every shop's fingerprint equal on both games**; B skipped its own date change (5 times: the event fires more than once in a night) and took the host's stock: 7 restocks, 241 items made under A's IDs, 246 of its copies of the old stock destroyed; **slot 1 stayed 143**; A destroyed the 246 unsold old items as it restocked, **slot 0 stayed 1965** (G-19's run: about 240 more a night on each game). A announced 21 times (3 date events × 7 shops): the host now leaves out shops unchanged since it last told them. |
| **Run 2: the join after a restock** (both quit, the build with the fixes deployed, A continues from night 1's autosave, B joins) | Stock equal on both; B's 135 coins from its record. |
| **A previewing, B buying it** (Willow Took; A's screen in a 2-chair transaction; B's `multiplayer_test_buy` 1 chair) | B got chair 2189, the one A's screen previewed (135 → 95, mirror 95), into the Storage on both games. A's confirm then: "1 of 2 were bought by another player first; buying the 1 left": A paid 40 (103 → 63), chair 2190 into the Storage. Both chairs in the Storage on both games, no ID in two places, Willow's stock 29 on both. |
| **Night 2** | Every fingerprint equal again; B made 244 items, destroyed 239; slot 1 still 143; A replaced 239 unsold items with 244 (net +5; night 1: −5). A's second date event that night: "0 shop(s), 7 unchanged since last told". |
| Errors | None from the shops. BUG-67 twice on A (the game's own). |

**Not seen:** a client buying through its own shop screen on run 2's build (run 1 did; run 2's client purchase went through `multiplayer_test_buy`, which runs the same grant without the screen), purchases into the wardrobe or seed bag, a full backpack or storage (`noRoom`), a request timing out and its late answer, the debug restock, a client in a shop when the host's restock arrives, more than one client, Steam.

**After the run:** `save_discard_new` deleted A's two night autosaves; both games quit; `save_restore {20261121-151701-before-a04-shops}`: 17/17 identical (the two autosaves the nights had rotated out back). `game_transport {restore: true}`: the config byte-identical (Steam, test bot on).

## 2026-11-21 — "Multiple detector entries attempted" (BUG-67), multiplayer off, one game

Why the games log `InvalidOperationException: Multiple detector entries attempted` from `TriggerAreaDetector.OnTriggerEnter`, in pairs. **It is the game's own, not this mod's.** A trigger area detector in the home's interior (`HouseInterior/Areas/LocationArea/Colliders/room/sphere`) has two trigger boxes on its object, one inside the other. Unity sends `OnTriggerEnter` once per box, and the game's `AreaDetectorAggregator` counts a visitor's entry per detector and throws when the same detector is entered again. The object carries the detectors of two areas (`LocationMusic` and `AudioOcclusion`, the home's music and audio occlusion), hence the pair. The visitor was the game's own hobbit; nothing of this mod is on the path (a remote hobbit's visitors are never found, G-07). No change to this mod. TOTS_MCP's `TOTS_Control` has a watch for it (`AreaWatch`, `GET /areas/detector-watch`), which only observes.

| Step | Seen |
|---|---|
| **4.10's logs** (the run before, both games' last process) | Neither names the detector. A's first pair came right after its own world load, before B joined (A alone in its room); A's other two pairs as B released areas; B's as B came home, just before it opened the pantry. |
| **Multiplayer off, alone** (`Multiplayer` / `Active` off, the user's config otherwise; Continue: 4th Summer at the Ivy Bush) | No error at the load. Walked home (107 m, by the road graph). At (4.43, 9.55, −60.75) the hobbit's one collider (`Player(Clone)/Collider`, a trigger capsule) entered `…/room/sphere` at frame 3989, then **entered it again 6 frames later, through the same capsule**: the object has two trigger `BoxCollider`s. **The game threw twice**, once for `LocationMusic` and once for `AudioOcclusion`, the same stack as in the multiplayer runs. |
| **The detectors that can do it** (the watch's survey: every loaded `TriggerAreaDetector`) | Of 115 loaded, only the home interior's `LocationArea` has detectors with more than one collider, each object serving both areas: `room/sphere` with a box (x 2.64 to 3.93, z −60.91 to −59.79) inside another (x 1.97 to 3.98, z −61.69 to −59.79); `backExit/colliders` with three overlapping boxes (x −18.2 to −14.3, z −58.95 to −55.17); and another `room/sphere` with a box and a zero-size sphere. |
| **Not every time** | Four more walks into the house from the east (to the pantry nook, to just inside the boxes) and a load of a save made in the nook: no repeat. It needs the second box entered while the first is still counted, so it depends on the path. |

**After the run:** the nook checkpoint deleted (`save_discard_new`), the game quit, `save_restore {20261121-144732-before-bug67}`: 17/17 identical; the config put back byte-identical (Steam, test bot on, `Active` on).

## 2026-11-21 — the pantry that stopped opening (backlog 4.10, BUG-66), Photon, one machine

Why neither game could open the pantry in G-22's world. **It was the test harness, not the game or this mod.** The game highlights the kitchen pantry (`HouseInterior/KitchenPrefab/Pantry`) only from inside its nook, south of the object; its touch test (`InteractionInput.GetGamePadTouchedInteractable`: a sphere one step in front of the feet, then a line to the collider that nothing on a blocking layer may cut) reaches it from 6 of the 20 stand points the harness finds around it. The harness's approach tried the 8 with the shortest walk from the player. Coming into the house from the east (back from the orchard, or from where G-22's save stood) none of those 8 is in the nook, so it reported "the game highlights nothing" from every side. No change to this mod; TOTS_MCP's `TOTS_Control` now tries the stand points the game's own test reaches from first.

| Step | Seen |
|---|---|
| **G-22's save, alone, multiplayer off** (`Multiplayer` / `Active` off; G-22's saves put back from backup `20261119-195154-pre-discard`) | "MrPlayer Tunnelly 07th Summer 1390, 03_45 PM": the pantry's `Interactable` on, its collider on, nothing blocking it (`GET /storage {debug}`). From the save's spot (1.59, 9.52, −70.23) the old approach tried 8 stand points east and north of it: nothing highlighted. Walked into the nook, (−4.43, 9.40, −71.47), and pressed Use: **the pantry's screen opened**, holding G-22's 2 Sperage and Puffball from B. The save was never broken. |
| **The 4th Summer test save, multiplayer off** | Within 1.1 m of the pantry on six other sides nothing was highlighted; from the nook it opened (after the look-at prompt `LE_Intro_Pantry1`). |
| **The harness fixed** (TOTS_Control `Targets.StandPoints` / `InReachFrom`) | G-22's save again, from the save's spot: its first stand point the nook (`20 beside it, … the game's touch reaches it from 6`), **opened in 6.8 s**. |
| **Two instances, the walk** | A hosted (Continue, 4th Summer), used the look-at prompt and opened the pantry; B ("Player2", new to the world) joined from the main menu. Both walked to Day Dreamer's Orchard (A 229 m; `World_2_2`, the home, unloaded on A) and back into the house from the east, A to G-22's save spot. **A opened the pantry from 6.8 m in 5.7 s, B from 2.4 m in 3.7 s.** B stored a Rhubarb through its pantry screen (the quantity picker, asked, done 0.51 s after the pick); A's pantry had it (7 stacks, 9 items). |
| **Three shared nights** | In bed, A first each time: both woke on 5th, 6th and 7th Summer 6:00 AM. Then from the bed, across the house: **B opened the pantry in 5.2 s and took the Rhubarb back out through its screen (0.51 s); A opened it in 6.7 s**, the Rhubarb gone from it. |
| Errors | None from the pantry or the storage moves. BUG-67 again: 6 on A, and for the first time 2 on B, the client (the game's own: see the section above). TOTS_Control logs `Script error (…Job): Start() can not take parameters` at load on both, from its jobs' `Start(HttpRequest)` methods, which this change does not touch. |

**Harness snags:** after a save restore with the game closed, Steam stopped the next launch on a cloud conflict (`console_log`: "waiting for user response to SynchronizingCloud cloudconflict") until the user kept the local files. A's game then read its mouse's left button as held (`release-stuck` held for a moment only; a restart cleared it). `LE_Intro_Bed1` won the bed's highlight on B (night 1) and A (night 2) until used once.

**After the run:** `save_discard_new {backup: 20261121-104827-before-bug66}` deleted A's three night autosaves; both games quit; `save_restore`: 17/17 identical. `game_transport {restore: true}`: the config byte-identical (Steam, test bot on).

## 2026-11-19 — goal acceptance run (G-22), Photon, one machine

Backlog G-22, the goal's check in one session: B joins A; both walk to the orchard and forage; A gives B items; B stores some in the pantry; both plant and water; B places furniture; both sleep to the next day; they harvest; A saves and quits; A loads and hosts again; B rejoins; everything is where it was, both inventories intact. **The goal is met**, with one gap: the pantry's own screen would not open (BUG-66), so step 4 went through the game's `InventoryManager.Transfer`, which is what that screen runs. (BUG-66 was the harness's approach, not the pantry: see 2026-11-21 above.)

**Setup:** Photon region USA, East, two instances driven through the harness, `Host Streams For Remote Hobbits` on (the user's setting: the host decides every area). Saves backed up first (`20261119-190833-before-g22`). Before B joined, A (host, "Player", MrPlayer Tunnelly, Continue: 4th Summer 1390, 9:41 AM at the Ivy Bush) unlocked the watering can, `debug_give` 2 Cottage Dining Chairs into Storage (1974, 1975), used the pantry's look-at prompt once, and set its clock to 240 s a game hour for the daytime steps (60 s again for the nights). B ("Player2", wearing Balbo Smallburrow from its own save, G-08) was new to the world. Steps 1 to 9 ran on the build of G-21 (1922002); A's quit in step 9 found **BUG-65**, fixed (cd3b605), and steps 9 to 12 were then run twice more from the save step 9 wrote, entirely on that committed build (below). Steps 1 to 8 do not touch what the fix changed (the Photon layer's handling of the host leaving the room).

| Step | Seen |
|---|---|
| **1. B joins A** (19:12) | B asked for the snapshot 0.001 s after joining; the snapshot came 1.03 s later (67,142 bytes deflated from 487,399, 5 pieces, 0.22 s on the wire); synced 19.5 s after joining (its world load), 39 parked world actions replayed. B new to the world: 200 coins, Milk, Oats, 2 Rhubarb, slot 1. `areas_compare`: tables agree (14 areas, all the host's, B a replica of each); `multiplayer_item_ids` `ok` on both. |
| **2. Both walk to the orchard and forage** | Both `player_walk_to` Day Dreamer's Orchard at once: **A 192 m in 61.5 s, B 150 m in 48.3 s**, by the road graph; each game showed the other's hobbit at the other's own position to the centimetre. The forageables within 60 m matched (one at the 60 m edge excepted). **B picked 2 Sperage** (each `pending`, then picked 0.48 s later, the host deciding; longest answer 0.51 s), **A 2 Puffballs** (announced). `multiplayer_forage`: **the fingerprints of World_1_2, World_1_3, World_2_2 and World_2_3 equal on both**. |
| **3. A gives B items** | `multiplayer_give` 2 Puffballs (1978, 1979; the host decides its own gift at once), then **the in-game way: A's backpack screen 3.0 m from B's hobbit showed "Give to Player2"** on the Penny Bun (1685); picking it opened the screen's quantity picker, confirming gave it. **B's backpack: 1978, 1979 and 1685 under the same IDs, A's mirror of B the same**, A's backpack 3 fewer. |
| **4. B stores some in the pantry** | B's game read its mouse's left button as held (the G-15 and G-18 quirk); B quit and joined again from the main menu: **at the spot it had left, (-2.57, 9.46, -70.44), with its 9 items under the same IDs**. The pantry did not open on either game (BUG-66), so B moved 2 Sperage with `storage_move {direct}` (the game's own `Transfer`): asked, `done here for Player2` on A, **4294967440 and 441 in the pantry on both, out of B's backpack and A's mirror**. |
| **5. Both plant and water** | `debug_give` 2 Lettuce Seeds to each. **A planted one** (bed 533, announced), **B two** (beds 533 and 531, asked and granted: items 1983, 1984 in the host's range); `garden_status` on both: the same three plants at the same places. **A watered bed 533, B bed 531** (B: 11 requests, 3.32 water): **both beds 3/3 and every plant watered on both**; each can kept its own water (A 9.98, B 9.68). |
| **6. B places furniture** | B `decorate_place` a Cottage Dining Chair from storage at (5, −65), 90°: take and place each asked and granted; **A and B: chair 1974 at (5.00, 9.52, −65.00), yaw 88.0°** (`worldActions.decor.items`, `matchesDecided` on both); **storage 2 → 1 on both** (1975 left). |
| **7. Both sleep to the next day** | Three shared nights. **Night 1 (bed, A first):** A confirmed the bed at 8:13 PM and waited, its page "Waiting for the others to go to bed (1 of 2 in bed)..."; B's clock ran on; B's `sleep` lost the bed's highlight to the look-at prompt `LE_Intro_Bed1` (a known harness quirk) until B used the prompt once; B confirmed at 9:22 PM: **both nights started on "everyone is in bed"**, both woke on **5th Summer 6:00 AM**; A's autosave waited 0.48 s for B's inventory, B refused its own. **Night 2 (bed, B first):** B waited, A then used the prompt once and slept: **both on 6th Summer 6:00 AM**, autosave collected in 0.44 s. **Night 3 (passing out):** from 10:30 PM both roamed: **both fell asleep at 11:58 PM and passed out at midnight together** (seen by a poll every 2 s within the same 0.06 s; each started its night 1-2 ms after the plan), both on **7th Summer 9:00 AM**, autosave collected in 0.44 s. After every night the gardens and the home areas' forage fingerprints were equal on both games. |
| **8. They harvest** | Lettuces need two watered days: night 1's growth was halved on both games (a test-aid artefact: `debug_time` to 8 PM had raised the game's date-changed event and taken a day of water, below), night 2 brought them to CropGrowth, night 3 to Harvestable, on both alike. **B harvested 2** (asked and granted: Lettuce 4294968171, 172, B's range), **A 1** (2720); the plants gone on both; B's Lettuces in A's mirror. `multiplayer_item_ids` `ok` on both. |
| **9. A saves and quits** | B stood by the chair at (6.54, 9.52, −64.12). A saved ("MrPlayer Tunnelly 07th Summer 1390, 11_00 AM") with B present: **waited 0.46 s for B's inventory**; the file (`multiplayer_save_contents`): **both records, B's at (6.54, 9.52, −64.12) with 200 coins and a backpack of 9; every item of the run in one place** (the Sperage in the Pantry, chair 1975 in Storage, chair 1974 only in the scene data, B's items in B's record, A's in A's inventories). **A quit with B in the world: Photon made B master client and B's game took itself for the host** (`saves.role: host`, its own clock), keeping room `E9E4B322` and its name (**BUG-65**). Fixed (the room now ends for everyone, as on Steam), built, deployed, committed (cd3b605); B quit. |
| **10-12, first time (committed build)** | A's Continue loaded the 11_00 AM save **at its saved spot (1.59, 9.52, −70.23)** and hosted. B joined from the main menu: **at (6.54, 9.52, −64.12)**, its own inventory from its record. Compared with the state recorded before the save: **positions, coins, every inventory by item ID (backpacks, seed bags, pantry, storage, tools), garden, both records, the date and B's slot identical on both games**; the chair at (5.00, 9.52, −65.00), 88.0° on both, storage 1. The forage fingerprints of World_3_1 and World_3_2 were equal on both games but each had one harvestable forageable fewer than at the reference, taken two game hours before the save; not explained (the second time, below, the save and reload kept them spawner by spawner). |
| **9-12, second time (committed build)** | A gave B the Lettuce 2720 (0.02 s), B stored Puffball 1978 in the pantry; A saved ("… 03_45 PM", collected in 0.50 s). **A quit with B in the world: B logged `The host Player left the room: there is no host migration, so this player leaves it too` and was out of the room in the same second**, nothing sent as host, carrying on offline; B quit. A's Continue loaded it at its spot and hosted, B's record kept (away, at (6.54, 9.52, −64.12)). **B rejoined there** (snapshot 0.99 s after asking). **Everything identical on both games to the state before the save**, the forage spawners of World_3_1 and World_3_2 one by one included; the chair in place, storage 1; the orchard tiles' stored copies (World_1_2, World_1_3) unchanged across both saves; `areas_compare` agrees; `multiplayer_item_ids` `ok` on both. |
| Errors | The last session of each game (A's reload, B's rejoin): none. Before: A logged the game's `NullReferenceException`s in `ViewConeFadeManager` and `BarkPlayer.Init` at its first load (seen before, G-08) and four `InvalidOperationException: Multiple detector entries attempted` from area triggers as B joined and as B left the orchard (**BUG-67**, the game's own: 2026-11-21); B one guide-bird `NullReferenceException` (BUG-50) on its first world load of a process. |

**Harness snags:** B's mouse button read as held from its start (third time; `release-stuck` held for one `gather` only; a restart of B cleared it). The look-at prompts `LE_Intro_Pantry1` and `LE_Intro_Bed1` win the highlight beside the pantry and the bed until used once on each game. `debug_time` to another time of the same day raises the game's date-changed event, and the garden's handler removes a day of water from every bed without growing the plants (`GrowthMediumAspect.Instance.DateChanged`; growth counts whole days): set the evening first, then water. `player_interact_with {object: CookingController}` walked A 90 m towards the controller's root at (0, 0, 0).

**Not seen:** the pantry's own screen (BUG-66; seen 2026-11-21), the Steam transport, more than one client, a client's in-world rejoin (BUG-50), the shops (BUG-63, A-04).

**After the run:** `save_discard_new {backup: 20261119-190833-before-g22}` deleted exactly A's five saves (three night autosaves, two manual saves; B wrote none); both games quit; `save_restore` of that backup: verified, 17/17 identical. `game_transport {restore: true}`: the config file byte-identical (Steam, test bot on).

## 2026-11-19 — leaving and rejoining (G-21), Photon, one machine

Backlog G-21: the host keeps every absent player's record and writes it into its saves (BUG-55); a remote hobbit is made where its owner's record says, so a rejoiner stands where it left (BUG-64); a dropped player is reported `Inactive`, not `Joined` (BUG-48). `systems/09-world-sync-and-save-data.md`, sections 2 and 6.

**Setup:** one run, on the build that was committed, Photon region USA, East. Saves backed up first (`20261119-184815-before-g21`). A (host, "Player") Continue at the Ivy Bush (4th Summer 1390); before B joined, A set `Host Streams For Remote Hobbits` to false so that B owns the areas A has not loaded. B ("Player2", wearing Balbo from its own autosave, G-08) joined from the main menu, new to the world, at the spawn point (-1.49, 4.49, -30.62), with 200 coins, Milk, Oats and 2 Rhubarb; `debug_give` 3 Carrots and `debug_money +150` (350 coins); warped to Day Dreamer's Orchard (-141.75, 11.15, 35.63), where A granted it World_0_2, 0_3, 0_4, 1_2, 1_3 and 1_4.

| Check | Seen |
|---|---|
| **1. A gift answered while the giver leaves (G-16's note)** | B gave A 1 Carrot (`multiplayer_give {at}`) and left 27 ms later (`multiplayer_leave {at}`, the new test aid). A decided the gift (`decided here for Player2: gift #1`): **A's backpack +1 Carrot (4294967439), B's record 2 Carrots**. B's own game, out of the room before the answer, put its Carrot back (3 there, offline): the world that holds them is not shared any more. |
| **2. B leaves (`multiplayer_leave`)** | On A: **B's hobbit removed, its record kept** (`hasHobbit` false, `recordPosition` (-141.75, 11.15, 35.63), 350 coins, its backpack); **all six areas B owned unowned, A keeping B's last periodic copy of each** (`its owner Player2 left the room; the host keeps its last copy (v2 …)`). |
| **3. B joins again** | B quit and joined from the main menu: **it stood at (-141.75, 11.15, 35.63)**, where it had left; 350 coins and 2 Carrots, Milk, Oats, 2 Rhubarb under the same IDs (4294967440, 4294967441; the given Carrot stayed given); wearing its own Balbo (wardrobe `b28bb9c8`); slot 1 again. A showed B's hobbit at the same spot in the same look. |
| **4. A saves while B is away (BUG-55)** | B warped to (-100.64, 13.76, 34.27), `debug_money +25` (375), left. A saved ("MrPlayer Tunnelly 04th Summer 1390, 02_15 PM"): `Wrote 2 player record(s), 1 of them for players who are not here`. The file (`multiplayer_save_contents`): **B's record, Balbo Smallburrow, at (-100.64, 13.75, 34.27), 375 coins, a backpack of 6**. |
| **5. A quits, reloads that save and hosts; B rejoins** | A quit and Continue loaded it: A at its own position (20.61, 3.25, 13.41), B's record in memory (not in the room, (-100.64, 13.75, 34.27), 375 coins). B joined from the main menu: **at (-100.64, 13.76, 34.27)**, 375 coins, the same backpack and IDs, its own look. A: `Creating remote player for user: a500b49b…, where their record says`. |
| **6. A saves with B present, B's process killed (BUG-48)** | B warped to (-141.54, 9.42, 27.89) and `debug_give` 2 Brown Onions; A saved ("… 04_00 PM", B's record from its hobbit there, backpack 8). B's `TotS.exe` killed. A, polled every 0.5 s: **8.2 s later B listed with `isActive` false, its hobbit still there** (`Player Player2 is now inactive.`, `Player status changed: Player2 status: Inactive`); **1 s later B gone and its hobbit removed** (`status: Left`, `keeping their record (at (-141.54, 9.42, 27.89), …)`); no `Joined` anywhere; B's four orchard areas unowned, A keeping their last copies. |
| **7. G-20's BUG-64 case: reload a save written with B present** | A quit and Continue loaded "… 04_00 PM"; B launched and joined: **B at (-141.54, 9.42, 27.89)**, 375 coins, 2 Brown Onions, 2 Carrots, Milk, Oats, 2 Rhubarb; A's copy of B's hobbit at the same spot. |
| Errors | None from the mod. A logged one `NullReferenceException` in `BarkPlayer.Init` and six in `ViewConeFadeManager.DialogueFocusPosition` during its last world load, before anyone joined (seen before, G-08's run 2). |

**Not seen:** Photon refusing B's rejoin with 32746: Photon let B's old actor go 9 s after the kill, before a new B could start (about 40 s), so the refusal cannot be reached with this rig. A join snapshot written before the host has made the joiner's hobbit (with Photon the join event always comes first; such a record would now be written from what it holds). A client that loses its connection in a room: it now rejoins without creating the room unless it hosted it (`RealtimeConnectionController`), not run. More than one client, Steam.

**After the run:** `Host Streams For Remote Hobbits` back to true; `save_discard_new {backup: 20261119-184815-before-g21}` deleted A's two saves (and nothing else); both games quit; `save_restore` of that backup (`save_checkpoint` had taken a second backup before the second save): verified, 17/17 identical. `game_transport {restore: true}`: the config file byte-identical (Steam, test bot on).

## 2026-11-19 — saving: only the host writes (G-20), Photon, one machine

Backlog G-20: a client in a room never writes a world save; the host collects every client's inventory and every client-owned area's snapshot before it writes; items in other players' decorate-mode hands are written into the inventory they came from (BUG-62). `systems/09-world-sync-and-save-data.md`, section 5.

**Setup:** one run, on the build that was committed, Photon region USA, East. Saves backed up first (`20261119-182504-before-g20`). A (host, "Player") Continue at the Ivy Bush (4th Summer 1390, 9:46 AM); before B joined, A set the test aid `Host Streams For Remote Hobbits` to false (so B owns the areas A has not loaded, as in G-11 and G-12) and `debug_give` 3 Cottage Dining Chairs into Storage (IDs 1973-1975). B ("Player2") joined from the main menu, new to the world (200 coins, Milk, Oats, 2 Rhubarb).

| Check | Seen |
|---|---|
| **1. B tries to save** | `POST /saves/save {force: true}` on B: 409, "the game does not allow a manual save now" (`CanManualSave` false on a client). `multiplayer_test_save` (the game's `SaveGameManager.SaveGame` called directly, past the menu's checks), manual and automatic: **refused, no save started, 15 save files before and after**. The Lorebook's Options page: **Save Game greyed out, and picking it shows "In multiplayer only the host saves the world."** (screenshot `g20_B_lorebook_save_refused.jpg` in the session notes). |
| **2. A saves with B owning areas** | B warped to the orchard (-121.5, 8.6, 19.5) and owned World_0_2, World_0_3, World_1_2 and World_1_3; it picked a Penny Bun there (World_1_3's spawner 135, then empty). A saved at once (`save_checkpoint`, "MrPlayer Tunnelly 04th Summer 1390, 12_30 PM"): **the save waited 0.52 s for B's inventory (#3) and B's fresh snapshots of its four areas**, then wrote. The file (`multiplayer_save_contents`): **both players' records** (A's; B's with 200 coins and a backpack of 5, the Penny Bun among them, at (-123.0, 8.33, 19.6)), and **World_1_3 with the hash of B's latest snapshot** (`9690c8ea4e43d9e8`, the host's copy v3). |
| **3. BUG-62: an item in B's hand** | B at home in decorate mode took chair 1973 out of storage into its hand (`multiplayer_test_decor_take`; the hands table on both games: actor 2, from Storage; A's live storage 2 chairs). A saved ("… 01_15 PM"): collected in 0.51 s (B's inventory #4 and the homestead's areas B owned: HouseInterior, World_2_1, World_3_1); `BUG-62: 1 item(s) in other players' hands written into the inventories they came from`. **The file lists chairs 1973, 1974 and 1975 in the Storage** (and in the `ItemManager` block). |
| **4. A loads that save alone** | B put the chair back (storage 3 on A), went to the main menu (out of the room). A quit and Continue loaded "… 01_15 PM", alone in its room: **3 chairs in storage**; at the orchard **World_1_3's forage fingerprint `b25241d1755c` and World_1_2's `c6c3901da836` are B's at the time of the save**, spawner 135 empty, no Penny Bun where B picked it. |
| **5. B joins the reloaded world (G-14)** | B joined from the main menu: **its own inventory from its record in A's save**: 200 coins, Milk, Oats, 2 Rhubarb and the Penny Bun, under the same IDs (the Penny Bun 4294967440, B's slot); A's mirror the same. A's join snapshot did not collect (`saves.collected` 0): a snapshot is not a save. |
| Errors | None from the mod in either log. B logged the game's guide-bird `NullReferenceException` (20) after its second world load of the session (BUG-50). |

**Found, not fixed:** after the rejoin (check 5) B's hobbit stood at (-1.49, 4.49, -30.62), where it had stood after its first join (inside the quest area `TGT_Pond_Lockdown`), not at the position in its record (5.00, 9.52, -64.00), though the mod made the hobbit from that record (`Creating local player`). Cause not looked into: BUG-64, G-21.

**Not seen:** the host's autosave (the night's) with a client in the room since this change (it goes through the same pre-write step), a client that does not answer (the save goes on after 5.5 s), an owner leaving during the collection, a client loading the host's world while the host saves, more than one client, Steam. BUG-55 (a player away when the host saves) is untouched (G-21).

**After the run:** `save_discard_new {backup: 20261119-182504-before-g20}` deleted A's two saves (and nothing else); both games quit; `save_restore` of that backup: verified, 17 files (`save_checkpoint` had taken a second backup, `20261119-182941-g20-save2`, before the second save, so the restore named the first). `Host Streams For Remote Hobbits` back to true, then `game_transport {restore: true}`: the config file byte-identical (Steam, test bot on).

## 2026-11-19 — sleeping and the day transition (G-19), Photon, one machine

Backlog G-19: the shared night (a player who confirms the bed waits for the others; the host starts the night for everyone with one wake-up date and time; each game plays its own) and BUG-61 (only an area's authority refreshes its forage spawners; the others take its refresh). `systems/15-clock-and-weather.md`, The night; `systems/16-world-actions.md`, Forage refresh.

**Setup:** two runs, Photon region USA, East. Saves backed up first (`20261119-174627-before-g19`). A (host, "Player") Continue at the Ivy Bush (4th Summer 1390, 10:54 AM); B ("Player2") joined from the main menu, new to the world. Run 1 (nights 1-3) on the first build; run 2 (night 4) on the build that was committed (one fix, below). Timings between the games come from a script polling both games' `GET /time` every 50 ms (wall clock).

| Check | Seen |
|---|---|
| **0. After the join** | `multiplayer_forage` on both: the six world tiles both had loaded (World_2_1 to World_3_3) with the same fingerprints, and the same item counts (slot 0: 1,966, slot 1: 143). |
| **1. A goes to bed (`sleep`), B stays up** | A confirmed "Go to sleep?" at 9:14 PM and stayed at the question: **the page said "Waiting for the others to go to bed (1 of 2 in bed)...", Confirm greyed out, Cancel live** (screenshot `g19_A_waiting_in_bed.jpg` in the session notes). Run 1: A waited 171 s while B roamed, then at midnight the host started the night (`night 1: wake 05/01/1390 09:00 (PassOut, midnight) (Player2: up)`): A's bed went on 3 ms after the plan, B passed out 11 ms after it arrived; both on **5th Summer 9:00 AM**. Night 2: A waited 81 s from 8:17 PM; **both clocks ran together** (8:20, 8:29 … 9:25 PM on both, sampled every 10 s). |
| **2. B goes to bed** | (Night 2.) B's `sleep`: its first approach lost the bed's highlight to the story "look at" prompt beside it (a known harness quirk); warped 4 m away and slept again. B reached the question at t = 135.05 s; **A's night began at 136.377 s (RoamingToSequenceFade), B's at 136.742 s: 0.37 s apart**. Both day summaries on **6th Summer 6:00 AM**; A's job and B's both ended `done`, to 6:00 AM. |
| **3. Only the host saves** | Over the four nights **B wrote no save file** (B's `night.autosavesRefused` 1 a night; `save_discard_new` found exactly A's four night autosaves new). **A's autosave `[AutoSave]MrPlayer Tunnelly 06th Summer 1390, 06_00 AM` holds both players' user IDs** in its `NetworkPlayerSaveData` block. |
| **4. Passing out together (night 3)** | `debug_time 23:54` on A, both roaming at home: both fell asleep at 11:58 PM; at midnight A passed out and started the night; **fades 0.2 s apart** (A 209.397 s, B 209.596 s); both on **7th Summer 9:00 AM**. |
| **5. A busy at midnight (night 4, run 2)** | A in its pause menu (the Lorebook) from 11:50 PM, B roaming. At midnight A's game started the night but its player was busy (`This player is busy (Pause): their night starts when they are back in the world`); **B passed out 5 ms after the plan** and reached its summary on 8th Summer 9:00 AM while A's clock stayed at midnight; **B's clock did not move back** (no clock jump on B). A left the menu (`Lorebook/Back`) 86 s later and passed out at once; both on **8th Summer 9:00 AM**. |
| **6. BUG-61: forage after each night** | After every night, **every area both games had loaded (World_2_1, World_2_2, World_3_1, World_3_2) had the same spawner fingerprint on A and B** (IDs, shown, harvestable, places). B skipped 1,773 refreshes of its own over run 1 (1,100 in run 2) and took 935 (376) of A's; the new forageables were made on B with A's IDs (18; 3 in run 2); 2 of B's own were destroyed. `areas_compare` after night 2: the tables agree (version 22). |
| **7. Gardens** | Night 1: B skipped the game's day for 18 beds and took A's state for each (G-17's `GardenDay`). |
| Errors | None from the mod in either log. |

**Found and fixed:** in night 3 B's night changed its date 2.5 s before A's did, and a clock from A sent before that arrived: B set its clock back to midnight and then forward to 9:00 AM, two more outright sets with their date events. A client whose date changed first now ignores the host's clock until the host's own night has changed its date (checked by the host's count of outright clock settings). Night 4 (run 2) is that case: B's clock stayed on 9:00 AM.

**Found, not fixed:** **B's own-range items grew by about 240 a night** (143 → 388 → 628 → 873), and A's slot 0 by as many: nearly all furniture and decorations held nowhere, the shops' next-day stock each game rolls at a date change (BUG-63, A-04). The forage spawners agreed, so this is not BUG-61 and is most of what G-17's run counted as BUG-61.

**Harness:** TOTS_Control's sleep job now reports `waiting for the others` when the confirmed bed waits and follows the night when it starts; the bridge's `sleep` returns at that phase (compiled; this session's bridge was the old one, so the waits went through `game_api POST /sleep` and `GET /sleep`). **Do not poll `GET /time` many times a second:** a 20 Hz poll of both games slowed A to about one frame in two seconds during night 4 (each `/time` looks for beds), which also stretched the game's 5-second "falling asleep" stop to over a minute (A had its pause menu open). The same poll in run 1 (nights 2 and 3) did not visibly slow either game; why it did in run 2 was not looked into. Stopping it brought A back to about 54 frames a second.

**Not seen:** a player cancelling the wait (Cancel), a client waiting in bed while the host is up at midnight, a client in a dialogue or cutscene when the night starts, the host's debug "next day" with a client in the room (the client then plays the game's Debug night), a joiner arriving during a night, a client-owned area's spawners at a date change, more than one client, Steam.

**After the runs:** `save_discard_new` deleted A's four night autosaves (and nothing else); both games quit; `save_restore`: all 17 files match the backup (the four autosaves the rotation had removed are back). `game_transport {restore: true}`: the config file byte-identical (Steam, test bot on).

## 2026-11-19 — decorating (G-18), Photon, one machine

Backlog G-18: taking a placeable out of the household's storage and putting it away are global world actions the host decides; placing and moving it are decided by the authority of the area it lands in (`systems/16-world-actions.md`, Decorating).

**Setup:** two runs, Photon region USA, East; run 2 on the build that was committed (run 1's build differed in two fixes, below). Saves backed up first (`20261119-170910-before-g18`, `20261119-171858-before-g18-run2`). Each run: A (host, "Player") Continue at the Ivy Bush, warped home, `debug_give` 3 Cottage Dining Chairs into Storage (items 1973-1975, A's range), entered and left decorate mode once (its first-time tutorial); B ("Player2") joined from the main menu and warped home. The garden is `World_3_2`, which A has loaded: A decides it. In run 1 B's game read its mouse's left button as held (the interaction input stuck in Reset, decorate mode would not open; `/input/release-stuck` did not hold, as in G-15); restarting B fixed it.

| Check | Seen |
|---|---|
| **1. B places a chair from storage (`decorate_place {item: Cottage Dining Chair, x: 5, z: -65, rotation: 90}`)** | B's storage pick asked the host (`DecorTake of item 1973 … done by Player after 0.55 s`), and the chair came into B's hand 0.5 s after the pick; B placed it (`DecorPlace … done by Player after 0.50 s`). **A: chair 1973 at (5.00, 9.52, −65.00), yaw 88.0°, as on B** (`worldActions.decor.items`), on A's screen by the path stones (screenshot); **storage 3 → 2 on both**. The game's chain (the next chair into the hand) did not run on B (`chainsSkipped`). |
| **2. A moves it (`decorate_move` to (6.5, −63.5), 180°)** | Announced by A as the area's authority. **B: (6.50, 9.52, −63.50), yaw 178.0°**, the same as A. |
| **3. B stashes it (`decorate_stash`)** | B's game put it away at once and asked the host (`done by Player after 0.51 s`). **Gone from A's world** (no placed chair near the spot), **3 in storage on both.** |
| **4. Both take the top chair in the same millisecond (`multiplayer_test_decor_take {at}` on both)** | Both fired at the same millisecond for item 1974: A (the host) took it; **B refused `gone` ("no longer in the Storage (actor 1 took it first)") after 0.45 s**, and 1974 left B's storage. Twice (runs 1 and 2). With B 0.4 s first: B got 1975, A then 1973. |
| **5. Both in decorate mode, each holding a chair, place at once** | **Both games: 1973 (or 1974) at (6.50, −63.50) 28.0° and 1975 at (5.00, −65.00) 118.0°**, the storage 1 on both. |
| **6. Both move one chair at once** | A placed 1975 at (4.80, −67.80) first, B at (5.40, −64.00) 0.5 s later: **both games end with B's place, (5.40, 9.52, −64.00) 268.0°**; B's game kept its own move in hand when A's result came (`keptInHand 1`). |
| **7. A stashes a chair B is holding** | B picked 1973 (1974 in run 2) up; A stashed it 0.5 s later: B's log `This player is moving … which another player has just put away: the move ends here`; **in storage on both**, B back in decorate mode's idle state, no request from B. The harness's job on B, turning the chair, failed with a `NullReferenceException` as the chair went (the harness, not the game). |
| **8. B leaves the room with a chair in hand (`multiplayer_test_decor_take` then `multiplayer_leave`)** | Run 1: A emptied its hand table first (alone in the room, no longer a shared world) and the chair was in no inventory on A. Fixed (`DecorSync.Tick` returns leavers' items first). **Run 2: A put it back into its storage (`returnedForLeavers 1`), 2 in storage.** |
| **9. Item IDs** | `multiplayer_item_ids` on both after every step: `sharedCount 0`, `missingCount 0`, `ok`; each chair in one place (Storage, or `world World_3_2`). |
| Errors | None from the game or the mod in either log (TOTS_Control's known `Start() can not take parameters` lines, and its job's error in check 7). |

**Fixed between the runs:** the leaver case (check 8), and the host's own placement coming back to it while its Moving state was still ending was logged as "left in the hand" (harmless; it now checks the place first: `keptInHand 0` on A in run 2).

**Not seen:** a decorated area a client owns (the two steps across two games; with `Host Streams For Remote Hobbits = true` the host decides every area B loads), a refused placement, items standing on others, wall decorations, the chain on the host after a client's take, the Steam transport.

**After the runs:** nothing was saved (`save_discard_new` found no new files); both games quit; `save_restore` for each backup: all 17 files match. `game_transport {restore: true}`: the config file byte-identical (Steam, test bot on).

## 2026-11-19 — gardening (G-17), Photon, one machine

Backlog G-17: planting, watering and harvesting are world actions decided by the garden's area authority, and each bed's day is the authority's (`systems/16-world-actions.md`, Gardening).

**Setup:** one run, Photon region USA, East, on the build that was committed. Saves backed up first (`20261119-163927-g17-gardening`). A (host, "Player") Continue at the Ivy Bush (4th Summer 1390, 9:52 AM), `debug_unlock {key: Unlock_Watering_Can_Level_1}` (the save had no can), warped into the home garden; B ("Player2") joined from the main menu, new to the world, `debug_give` 3 Lettuce Seeds (B's slot 1), warped into the garden. The garden's six beds are dynamic items of `World_3_2`, which A had loaded: A decided every garden action. Comparisons by a script reading both games' `/garden` (bed water and plants: stage, growth, harvestable, quality, harvests left).

| Check | Seen |
|---|---|
| **1. B plants a lettuce (`garden_plant {seed: Lettuce, bed: 2}`)** | B's planting mode placed the seed; B's log `Asked to plant … in bed 529 (World_3_2); the seed is spent`, then `done by Player after 0.56 s`; `planted Lettuce plant at (5.47, 9.67, -69.43) (bed #2)`, B's seed bag 3 → 2. **A's `garden_status`: the Lettuce plant in bed #2 at the same place**, PlantGrowth, item 1974 (A's range) on both games. |
| **2. A waters it (`garden_water {bed: 2}`)** | A poured 0 → 3 (watered) with the game's code and announced the level 10 times in about 3 s. **B's `garden_status`: bed #2 water 3.0, watered.** |
| **3. A day step (`debug_next_day` on A)** | A's night to 5th Summer 6:00 AM; B's clock jumped to it. B's log `The day of bed 529 (World_3_2) from Player: water 0, 1 plant(s)` and the same for the other 5 beds; B's status `days.skippedHere 6`, `appliedFromOthers 6`. **Both: CropGrowth, growth 0, bed water 0.** |
| **4. B waters (the client's way)** | B's pour went as 8 requests (3.95 water asked, the bed's maximum 3), each `done by Player after 0.45-0.60 s`; B's log `This player's pour made bed 529 watered (3)` (the game's watered event on B). **A: bed #2 3.0, watered.** Each can its own: A's 9.5, B's 9.05. |
| **5. Second day step** | **Both: Harvestable, quality 1, harvests left 1**, bed water 0; B skipped and applied 6 beds again. |
| **6. B harvests (`garden_harvest {plant: Lettuce}`)** | `done by Player after 0.50 s`; B's game ran the game's own harvest: `harvested Lettuce ×1`, **Lettuce 4294967935 (B's range) in B's backpack**, and A's mirror of B listed it. **The plant gone on A and B.** |
| **7. A does it itself** | A planted a lettuce in bed #0 (announced; shown on B, `shownFromOthers 1`), watered it twice and grew it with two more day steps (both games CropGrowth, then Harvestable), and harvested it (announced): gone on B; A's Lettuce 2985 in A's backpack. |
| **8. Item IDs** | `multiplayer_item_ids` on both after each harvest: `sharedCount 0`, `missingCount 0`, `ok`; each Lettuce in one place (B's in B's backpack, and in B's record on A; A's in A's backpack). |
| Errors | None from the mod in either log (only TOTS_Control's known `Start() can not take parameters` lines). |

**Harness:** TOTS_Control's `garden_plant` and `garden_harvest` now wait up to 4 s for a planting or harvest that comes with the authority's answer (changed before the run: they waited 0.3 s and 0.5 s, less than the round). B's `garden_status` listed the planting twice: TOTS_Control's postfix on the game's planted event also ran for the call this mod skips while it makes the plant; it now checks `__runOriginal` (compiled and deployed, not run). `save_restore` with the default `latest` took the `pre-discard` copy that `save_discard_new` had just made and put the four discarded autosaves back; restoring the run's own backup fixed it, and the bridge's `latest` now skips those copies (TOTS_MCP, compiled, not run). B first stood just outside the homestead boundary, where the game does not allow planting (`DecorationManager.CanPlantDecorate` false); a step inside fixed it.

**Not seen:** a refused planting (the seed given back), two players taking one plant at once, digging up with the removal tool, seeds from a harvest (the lettuces gave none), a garden bed in no streamed area (the global fallback), a garden area a client owns, the Steam transport. Over the four day steps B's own-range item count grew from 147 to 639, a sign of BUG-61 (each game refreshes its forage spawners at a date change; G-19).

**After the run:** four autosaves were written (A's `debug_next_day`s), and four old autosaves rotated out. `save_discard_new` deleted the new ones while the games ran; both games quit; `save_restore {backup: 20261119-163927-g17-gardening}` put the rotated ones back: all 17 files match the backup. `game_transport {restore: true}`: the config file byte-identical (Steam, test bot on).

## 2026-11-19 — giving items between players (G-16), Photon, one machine

Backlog G-16: a player gives items from their backpack to another player. The host decides every gift (`Gift`, a global world action: `systems/16-world-actions.md`, Gifts): the giver must hold the items, the receiver must have room; the items keep their IDs and records. The in-game way is the game's own backpack screen with another player's hobbit within 3.5 m.

**Setup:** two runs, Photon region USA, East. Saves backed up first (`20261119-161437-before-g16`). A (host, "Player") Continue at the Ivy Bush; B ("Player2") joined from the main menu, new to the world (G-14's new-game state: Oats, Milk, 2 Rhubarb, a 10-stack backpack). Run 1 on a first build; run 2 on the build that was committed (the same gift code, plus the late-message test aids and a fix of the screen's hint, below).

| Check | Seen |
|---|---|
| **1. A gives B 2 Carrots (`multiplayer_give`)** | A had 5 (`debug_give`, IDs 1973-1977). Given at once on A (the host decides; gift #1): A's backpack 3. B's log `Received: gift #1: 2 Carrot from Player to Player2`; B's `/inventory`: Carrot ×2 **with IDs 1973 and 1974**, its change log `added Carrot 2 Backpack` (the game's item-added event). B's next inventory message said `gifts seen 1`; A's record of B listed both. |
| **2. B gives one back (`multiplayer_give`)** | B held 1973 out of its backpack and asked; `done by Player after 0.51 s` (gift #2). 1973 back in A's backpack. `multiplayer_item_ids` on A: 1973 in A's backpack, 1974 in B's record, every other Carrot in one place; `sharedCount 0`, `missingCount 0`. |
| **3. The in-game way: A's backpack screen** | B warped 1.8 m from A. A opened its backpack (pad Inventory) and selected the Carrot: the hint row showed **"Ⓐ Give to Player2"** beside Trash and Inspect (`g16_A_backpack_give_hint.jpg` in the session notes). A pressed A: the screen's own quantity picker opened, "Max: 4", with the transfer look (`g16_A_give_picker.jpg`); right → 2, A → gift #3: A's stack 4 → 2, B's log `Received: gift #3`. |
| **4. The in-game way: B's backpack screen** | B's screen showed "Give to Player" and a picker up to 9 (B's stack); 1 given: held, asked, `done by Player after 0.50 s` (gift #4), the Carrot in A's backpack. |
| **5. The receiver's game shows it as the game does** | B gave A 2 Rhubarb (0.59 s): A's screen showed the game's own "item gained" toast, Rhubarb ×2, backpack 9/10 (`g16_A_received_toast.jpg`). |
| **6. Giving more than you have** | B (1 Carrot) asked for 3: refused on B before anything was sent (`the backpack holds 1 Carrot, fewer than 3`). With `unchecked: true` (the missing two as IDs nobody holds) the host refused it, `notOwned: 2 of the 3 items are not in Player2's backpack`, in 0.47 s, and B's held Carrot went back into its backpack. A (the host, 4 Carrots) `unchecked` 6: refused on A the same way. |
| **7. Giving to a full backpack** | B's backpack filled to 10/10 (`debug_give` 999 Rhubarb, Carrot stack 9): A's gift of 2 Carrots refused, `noRoom: Player2's backpack has no room for 2 Carrot` (checked against A's mirror of B at the capacity B's game reported). A's filled the same way: B's gift of 1 Carrot refused `noRoom` by A's live backpack in 0.56 s, and B's Carrot came back. |
| **8. A late inventory message from the giver** (run 2) | B gave 2 Carrots with `staleMessage: true`: right after asking, B sent its inventory again, still listing the 2 (held for the gift, not yet answered). It reached A after A had decided the gift: A's log `Player2's inventory #4 was sent before it applied gift(s) the host decided (it had seen #1); 2 item(s) put right in its record`: B's record 5 items, not 7. |
| **9. A late inventory message from the receiver** (run 2) | `multiplayer_give {at: T}` on A and `multiplayer_test_send_inventory {at: T + 50 ms}` on B: B's message left after A had decided gift #3 and before B had it. A's log `#6 was sent before it applied gift(s) the host decided (it had seen #2); 2 item(s) put right in its record`: B's record kept the 2 Carrots (7 items); B's next message (gifts seen 3) listed them itself. |
| **10. Out of range** (run 2) | B where it joined, about 49 m away: A's backpack showed no "Give to" hint, and picking the Carrot did nothing (the game's own behaviour for an item that is not a seed). |
| **11. Every ID in one place** (run 2) | After 5 gifts and both late messages: the 7 Carrots made on A were 1973, 1974 and 1979 in A's backpack and 1975-1978 in B's record; `multiplayer_item_ids` `sharedCount 0`, `missingCount 0`. |
| Errors | None from the mod in either log. |

**Fixed during the run:** after a gift from the screen, the "Give to" hint was gone until the selection moved (the screen re-selects the cell as its picker closes, a frame before it clears its picker flag, and the hint skipped that). Run 2: the hint stays.

**Harness snags:** my first attempt to provoke a late message by timing (`multiplayer_give` on B then `debug_give` on B) was too slow: the change went out in the message after the answer. The test aids above make it deterministic. `debug_give` with a count that does not fit makes the items that do not fit and leaves them in the game's `ItemManager` (the IDs jumped by the 945 not added); harmless here (nothing saved), but it inflates a save written afterwards (TOTS_MCP).

**Not seen:** a gift between two clients (needs a third player); a request that times out and its late result (the giver puts the items back, the late result takes them out again); a giver leaving the room with a gift unanswered (the items go back); an item forced into a full backpack (`forcedIn` stayed 0); the Steam transport.

**After the runs:** no save was written (`save_discard_new` found none); both games quit; all 17 save files match the backup; `game_transport {restore: true}`: the config file byte-identical (Steam, test bot on).

## 2026-11-19 — shared storage (G-15), Photon, one machine

Backlog G-15: the household's inventories (pantry, storage, chicken trough and the rest) are the host's. A client's move into or out of one, and the storage screen's trash, is a request the host decides against what is still there (`StorageMove`, a global world action: `systems/16-world-actions.md`, Storage); the host keeps that player's mirror (G-14) in step.

**Setup:** Multiplayer 0.1.0 with `StorageMoveHandler`, TOTS_Control with `storage_move`'s wait for a move another game must confirm and the new `POST /storage/trash`, Photon region USA, East. Saves backed up first (`20261119-154105-before-g15`). A (host, "Player") Continue at the Ivy Bush, warped into the kitchen, used the look-at prompt in front of the pantry once, opened the pantry (6 stacks: Brown Tater 2, Brown Onion 2, Flour, Oats, Maize, Beans; IDs 5-12). B ("Player2") joined from the main menu, new to the world (G-14's new-game state), `debug_give` 3 Carrots (4294967439-441), warped into the kitchen and opened the pantry too. Timings by a script polling the other game's `/inventory {inventory: Pantry}` every 30 ms from the moment the move was sent. A first run found the stack count above the storage grid ("Pantry (6/500)") not updated after a move another game decided; fixed, and every check below repeated on the build that was committed.

| Check | Seen |
|---|---|
| **1. B `storage_move`s 2 Carrots from its backpack into the pantry** | B's screen: quantity picker 2 of 3; nothing moved at the pick; B's log `request 1 … sent to the host (the host decides it)`, then `done by Player after 0.53 s`, and the Carrots moved with the game's own `Transfer` 524-564 ms after the pick (`storage_move`: `pending`). **A's pantry showed both 0.69 s after B's request was sent** (B's screen steps included), under B's IDs 4294967439 and 440; A's log `Done here for Player2: 2 Carrot from the Backpack to the Pantry`. A's mirror of B: backpack 5 (one Carrot), the two Carrots left B's record without being destroyed (`multiplayer_item_ids` on A: each in one place, the pantry). |
| **2. A takes one out with its own screen; B's screen is open** | A's move ran at once (`done here as the host; telling everyone`). B's pantry dropped from 2 Carrots to 1 0.79 s after A's request was sent (A's own screen steps took 0.49 s of that). Screenshot on B (`g15_B_screen_after_A_took_one.jpg` in the session notes): the pantry grid with one Carrot and "Pantry (7/500)". |
| **3. Both take the last one at once** | `multiplayer_test_storage_move {item: Carrot, to: backpack, at}` on both, fired 0-3 ms apart: A (the host) moved 4294967440 at once; B's request reached A 0.25 s later and was refused, `gone: it is no longer in the Pantry (someone took it first)`; B's log `refused by Player after 0.45 s`, its backpack unchanged (the refusal plays the screen's failed-transfer sound; not listened to). Again with B firing 0.3 s before A (after A put a Carrot back): B's request won (granted in 0.50 s, 4294967439 into B's backpack), A's own take found `no Carrot in the Pantry when it fired`. After each race: the pantry empty on both, **`multiplayer_item_ids` on A: no ID in two places** (each Carrot in one place: A's backpack, B's record, or the pantry). |
| **G-14's mirror through the moves** | After each move A's record of B followed at once (the host moves the IDs as it decides), and B's next inventory message said the same (backpack 7 → 5 → 6 items); no item record destroyed on A; `mirrorItemsLeftOut` stayed 0 (no stale message arrived). |
| **Trash from the storage screen** | B `POST /storage/trash {item: Beans}` (the screen's Trash and quantity picker): asked, granted, and the Beans (12) destroyed on both games; A trashed the Flour (9) with its screen: gone on B. Both pantries listed the same 4 stacks afterwards; neither game has items 9 or 12. |
| **B puts a Carrot in, quits, joins again** | B moved 4294967441 into the pantry (A's pantry 0.69 s after the request), quit and joined again from the main menu: B's backpack had 4294967439 only, its pantry (from A's world in the join snapshot) 4294967441, nothing doubled. |
| Errors | None from the mod in either log. |

**Harness snags:** B's game first read its mouse's left button as held from its start (`/input/release-stuck` released it, and it read as held again), so Use never ended (`QuickUsing`); restarting B cleared it, as in an earlier session. The look-at prompt `LE_Intro_Pantry1` wins the highlight in front of the pantry until it is used once; after A used it, B's game (joined since) did not have it. The bridge's `inventory` tool has no `instance`: select the instance first.

**Not seen:** the chicken trough (its collider is off on this save) and the storage inventory (furniture, through decorating: G-18); a stale inventory message from a client listing an item the household holds (the host leaves it out; never happened); a granted take-out that no longer fits the backpack (sent back to the household); a third player; the Steam transport. `multiplayer_item_ids` listed a client's own items twice on the client (its game's inventory and its copy of its own record from the join snapshot): the check now skips a client's own record (compiled, not run).

**After the run:** no save was written (`save_discard_new` found none); both games quit; all 17 save files match the backup; `game_transport {restore: true}`: the config file byte-identical (Steam, test bot on).

## 2026-11-19 — personal inventories and money (G-14), Photon, one machine

Backlog G-14: each player's backpack, wardrobe, gardening, seed bag and coins are their own; a client's game sends its own to the host at every change, and the host keeps it, with the item records, in that player's record (`systems/09-world-sync-and-save-data.md` section 4).

**Setup:** Multiplayer 0.1.0 with `PlayerInventoryService` (packet 73) and save block version 2, Photon region USA, East. Saves backed up first (`20261119-141112-before-g14`). A (host, "Player") Continue at the Ivy Bush: 220 coins, backpack Beef, Brown Tater, Chanterelle, Hedge Mustard, Oil, Penny Bun, Wild Beef (IDs up to 1686), 139 wardrobe items. B (`Player2`) joined from the main menu. TOTS_MCP unchanged.

| Check | Seen |
|---|---|
| **B joins, new to the world** | B's log: `This player has no inventory in this world (after the save read): emptied the host's (220 coins, Backpack 7, Wardrobe 139 …)`, then the game's new-game state: 200 coins (the world's `InventoryManager` before any read), backpack Milk, Oats, 2 Rhubarb (IDs 4294967425-428, B's slot 1), 139 wardrobe items, empty gardening and seed bag. B sent it at once (`#1 (full)`, 143 item records, 11,193 bytes, 4,426 deflated); A's `multiplayer_status` `inventories` listed it 4 s later as Player2's `mirror` (`143 item(s) made`). |
| **B `debug_give` 3 Carrots, `debug_money {add: 100}`** | Carrots 4294967439-441 on B. A's mirror, one message (#2): 300 coins, backpack Carrot 3, Milk, Oats, Rhubarb 2 (`3 item(s) made`). A's own: 220 coins and the same 7 items, in the status and in TOTS_Control's `/inventory` on A. |
| **B picks (G-13)** | B `gather {item: Blackberry}`: `pending`, then picked; A's mirror #3 had the Blackberry (4294967442) 5 s later. |
| **B sells (`shop_sell`)** | B sold 2 Carrots to Farmer Cotton for 60 (300 → 360). A's mirror #4: 360 coins, 1 Carrot; `2 destroyed here` (A destroyed its copies of the two sold carrots; `multiplayer_item_ids {type: Carrot}` on A then listed one Carrot, 4294967441, held by B's record). |
| **B leaves and joins again** | `game_quit` on B: A removed B's hobbit and kept B's record (360 coins, its backpack; `inRoom: false`). B launched again and joined from the main menu: B's log `This player's inventory from the host's record (after the save read): 360 coins, Backpack 6 …`; TOTS_Control's `/inventory` on B: 360 coins, Oats, Milk, 2 Rhubarb, Carrot, Blackberry under the same IDs as before. B's full send updated A's 145 records and made none. |
| A test bot joining | `SimulatedPlayerInventoryService` took its snapshot part and synced; the bot's record shows `source: none`. |
| Errors | None from the mod in either log (only TOTS_Control's known `Start() can not take parameters` lines). |

**Not seen:** A saving and reloading with B's record in it (G-20; a record of a player away when the host saves is still dropped, BUG-55); a client opening the wardrobe with its new-game wardrobe; an item changing in place in a backpack (the 15 s record check); the Steam transport.

**After the run:** no save was written (`save_discard_new` found none); both games quit; all 17 save files match the backup; `game_transport {restore: true}`: the config file byte-identical (Steam, test bot on).

## 2026-11-19 — foraging (G-13), Photon, one machine

Backlog G-13: picks are world actions (`systems/16-world-actions.md`). The game that decides a forageable's area picks it with the game's own code and tells everyone; any other game asks it, and the picker gets the item from the answer.

**Setup:** Multiplayer 0.1.0 with `WorldActionService` and `ForagePickHandler`, TOTS_Control with `gather`'s `pending` step, Photon region USA, East. Saves backed up first (`20261119-134620-before-g13`). A (host, "Player") Continue at the Ivy Bush; B ("Player2") joined from the main menu. Item IDs and areas from `multiplayer_test_pick {list}` on each game, outcomes from the status's `worldActions`.

| Check | Seen |
|---|---|
| **1. A and B by the same forageables** | Both warped beside four Hedge Mustards in `World_3_2` (items 911, 912, 913, and one further off); both games listed the same IDs, A with `decidedHere: true`, B `false`. Both backpacks held one Hedge Mustard (B's is read from A's save, G-14). |
| **2. B `gather {item: "Hedge Mustard", count: 1}`** | B's Use at 70.00 s recorded `pending` (the item would fit, nothing added); B's log `request 1 … sent to the host`, then `done by Player after 0.50 s; this player gets its share`, and `gather` reported `picked Hedge Mustard (1*) → Backpack` at 70.50 s. A's log `request 1 from Player2: done here as the area's authority` and A's list without item 913 (A destroys the plant as it decides, so within B's 0.50 s round trip). Backpacks: B's Hedge Mustard 1 → 2, A's 1. |
| **3. Both pick one plant at once** | `multiplayer_test_pick {itemId: 912, at}` on both: fired 1 ms apart. A (the authority) picked it at once and announced it; B's request reached A about 0.25 s later and A refused it: B's log `refused by Player after 0.49 s (gone: the forageable is gone (picked already))`, `[ForagePick] This player's pick of the Seasoning_Hedge_Mustard was refused`. A's Hedge Mustard 1 → 2, B's still 2; 912 gone from both lists. Again with B firing 0.3 s before A (item 911): B's request reached A first and was granted (0.49 s), A's own pick found the plant `gone before it fired`; B's Hedge Mustard 2 → 3. |
| **4. B picks where A is not; A arrives later** | B warped to the orchard (-121.5, 8.6, 19.5); A, 135 m away, loaded `World_0_2`, `0_3`, `1_2`, `1_3` for B's hobbit (host decides them, B a replica); both listed the same 15 forageables. B `gather {count: 2}`: a Penny Bun (1678) and a Sperage (1098), each `pending` then picked 0.5 s later, each `done here` on A. B warped home: A unloaded the orchard tiles (`World_1_3` copy v2 from A's unload). A warped there: 13 forageables, 1678 and 1098 gone. |
| **5. Fallback: B-owned area** | A home, `multiplayer_configure {hostStreamsForRemoteHobbits: false}` on A, B quit and joined again from the main menu. B warped to the orchard: granted all four tiles (owner). B saw the 13 (A's copy). B `gather {count: 2}` as owner: a Puffball (1111) and a Chanterelle (1677), no `pending` step; B's log `done here as the area's authority; telling everyone` twice; A applied both (results applied 5 → 7, no warning) and its copy of `World_1_3` went to v3 from B's periodic snapshot (45 item records, 2 fewer). Then A warped in while B picked 0.6 s later (`test_pick {item: Sperage}`): B logged `the host is taking it over; frozen here` for the four tiles, and its pick of 1674 went to A as a request, decided by A and granted in 0.46 s (A's load was already done: nothing was held). Both games then listed the same 10 forageables, 1111, 1677, 1674, 1678 and 1098 gone. |
| A's pick reaching a replica | In the orchard, A picked 1092 (`test_pick`): gone from B's list 0.8 s later. |
| A bush | B picked a Raspberry bush (1112, not destroyed on pick): not harvestable on both games, a Raspberry in B's backpack (granted in 0.48 s). |
| Errors | None from either game's mod (`Exception` only in BepInEx's own banner line); no `does not own the area` warning. |

**Not seen:** a request held by the host during its own load or a pending grant (`heldForAuthority` stayed 0), a request passed on to an owner (needs a third player), whether a forageable has the failed-pick sound (logged since the run, deployed untested), a backpack filling up between request and answer, the Steam transport.

**After the run:** `Host Streams For Remote Hobbits` back to true; no save was written (`save_discard_new` found none); both games quit; all 17 save files match the backup; `game_transport {restore: true}`: the config file byte-identical (Steam, test bot on).

## 2026-11-19 — area state transfer (G-12), Photon, one machine

Backlog G-12: a client loads an area only from the host's latest copy (its load waits before `LoadEnd` for it), and in the fallback (G-11) an area's owner keeps the host's copy current with periodic, final and requested snapshots (`systems/14-authority-and-areas.md`, Area state transfer). Driven by an agent through TOTS_Control and the bridge on both copies; this mod's `multiplayer_status` `areas` gained each area's `version` and a `state` section.

**Setup:** Multiplayer 0.1.0, Photon region USA, East (ping about 215 ms). Saves backed up first (`20261119-130231-before-g12`). A first start of A alone (no multiplayer change) to look at where forage state lives. Then A hosted from Continue (at the Ivy Bush), clock set to 9 AM at 240 real seconds a game hour; B joined with the Multiplayer button. Phase 1 with the host streaming for remote hobbits (the default); phase 2 with `hostStreamsForRemoteHobbits: false` on A, B started again and rejoined; then a short third run on the committed build (one fix, below).

| Check | Seen |
|---|---|
| Where forage state lives | `world_streaming` on A: `World_Additive_Foraging` has no static or dynamic items (a 28-byte buffer: an empty scene state); each `World_x_y` tile has 90-120 static items (the forage spawners among them, named for their tile, e.g. `Forageable_Location_Sperage_1_3_D`) and its shown forageables are its dynamic items (`World_2_2`: 176). **Forage state is per tile** |
| **1. A picks in the orchard while B is elsewhere, goes home; B warps there** (streaming on) | A picked a Chanterelle and a Penny Bun (19 usable forageables within 40 m before). B's six orchard tiles were each held after Unity loaded them (`holding it before it reads its state until the host's copy arrives`) and read A's copy 0.74-1.80 s after asking: A, which had unloaded them, reloaded them for B's hobbit and wrote them live (`World_1_3 HostLive v2 (11,477 bytes, 47 item record(s))`; `World_1_2`: 2 items made on B, 60 updated). **On B: 17 usable within 40 m, the Chanterelle and the Penny Bun gone.** Without G-12 B would have read its own copy from A's save at the join, which had them |
| **2. An area A has loaded and B has not visited since the join** | A picked a Hops and a Pepperwort by the Green Dragon and stayed (A's copy of `World_2_3` live the whole time; B had loaded that tile only in its join's world load and unloaded it when it went to the orchard). B warped there: `World_2_3: got the host's copy (HostLive v1 (10,212 bytes, 34 item records))` 0.46 s after asking; **both plants gone on B** (the Hops spawner showed 1 left; A's showed 2 before the pick) |
| **3. Fallback: B owns the orchard tile, picks, warps home; A warps there** | A at the Green Dragon; B rejoined and warped to the orchard: B was granted the four tiles A lacked (`HostStored` copies 1.0 s after asking: A's grace for its own load). `World_1_3` (the orchard itself) was A's through its Green Dragon tiles until A went home; then `handed to Player2 … the host left it`. B picked a Penny Bun and a Sperage there: **A's copy of `World_1_3` went from v3 to v4** (`took Player2's periodic snapshot (11,220 bytes): the host's copy is v4; 45 updated`, two records fewer). B warped home: `took Player2's final snapshot (16,384 bytes, hash f55ad89a…)`, the same content (still v4). **A warped there: both plants gone on A** |
| **4. B killed mid-change while it owns an area** | B, owner of `World_3_2` and `World_3_3` (A at the orchard), picked two Hedge Mustards (each reached A by a periodic snapshot, `World_3_2` v6 then v7), picked a third, and its process was killed 0.25 s later. 20 s on, on A: `World_3_2: its owner Player2 left the room; the host keeps its last copy (v7, hash 28cc6d4a…, from Player2's periodic snapshot, 33.9 s old)` and `(it owned it; unowned now)`. A warped home and loaded the tile: **the first two picks gone, the third plant back** (spawner `Hedge_Mustard_3_2`: 1 left, at the third pick's spot). The change after the last snapshot is lost, as the rule says |
| **5. A join while B owns areas** | B owned two home tiles and had just picked; a test bot joined (twice): `asked its owner Player2 for a fresh snapshot (Bot_1 is joining)` for both tiles, then `Before Bot_1's join snapshot: asked the owners of 2 area(s) for fresh snapshots; 0.46 s; World_3_3 (Player2): got v5; World_3_2 (Player2): got v6`, then the snapshot went out (481,966 bytes, deflated to 68,566). Bot_2: 0.47 s, v6 and v7. Both times B's periodic snapshot had already brought the pick, so the asked-for one had the same content. A bot takes no world, so this shows the host's save had B's latest, not a second game loading it |
| Loads held, times | B's held loads waited 0.46-2.22 s for the host's copy, most of it the host's own load of the tile (one at a time, 0.25-1.77 s after the request); a copy of a tile the host had loaded went out in the same frame. None timed out. Copies from 28 bytes (empty tiles) to 31,518 bytes with 177 item records |
| `multiplayer_status` `areas` | each entry's `version` (host: its copy; client: the copy it last received), and `state`: the host's copies (version, hash of the content, bytes, item records, where from, age), a client's received copies (and whether a load used them), counters and a log |

**Found and fixed in the run (no BUG number):** an owner writes its final snapshot at `UnloadStart`, which can come before the five-a-second poll that sends its release. The host took the final, then, on the release, began waiting for a final it already had: its own loads of those tiles held 5 s (`the host loads its own copy: Player2's snapshot did not come in time`), though with the right buffer. On the committed build the host remembers the final; the third run showed four finals arriving before their releases and no wait (A loaded the orchard at once, B's picked Penny Bun gone on A).

**Also seen:** a version goes up whenever a copy's bytes differ from the last one, and a tile written again without a change can differ (the host's live write after its own unload write; tiles with moving things in an owner's periodic snapshots: `World_3_3` v3 to v6 without a pick). So a new version means "written again and different", not always a player's change. B, warped to the orchard's place point, walked onto the ruins there and could reach no forageable (`the NavMesh path only reaches part of the way`); warped to open ground nearby it picked at once (the harness's warp point, not this mod). B's picks put items in a backpack that came from A's save (G-14). No exception in either log apart from the harness's known `Start() can not take parameters` lines.

Not seen: three real players (an area owned by one client and loaded by another), the Steam transport, a client's camera or cutscene loading a tile the host lacks, garden and decoration items (they travel the same way; G-17, G-18), a joiner loading a world while a client owns part of it (bots take no world).

**After the run:** `Host Streams For Remote Hobbits` back to true; no save was written (`save_discard_new` found none); both games quit (B's second process was killed in check 4); all 17 save files match the backup; config restored byte-identical (transport Steam).

## 2026-11-19 — area inspection in the harness (H-03), Photon, one machine

Backlog H-03: TOTS_Control's new `GET /world/streaming` (bridge tool `world_streaming`) and the bridge's new `areas_compare`, which reads every running copy's area table (`multiplayer_status` `areas`, G-11) and streaming list in one call. Driven by an agent; this mod unchanged (the build of G-11, cfcc4e2). `areas_compare` was run through a fresh build of the bridge fed JSON-RPC on stdin, since the session's own bridge predated it.

**Setup:** Multiplayer 0.1.0, Photon region USA, East (ping about 215 ms). Saves backed up first (`20261119-124710-before-h03`). A hosted from Continue (at the Ivy Bush); B joined with the Multiplayer button. Three game starts of A (the first showed the route working and that it counted the streaming manager's own `DontDestroyOnLoad` scene as a disagreement with Unity; fixed and redeployed), two of B (the second to join after A's `hostStreamsForRemoteHobbits` was switched off).

| Check | Seen |
|---|---|
| `/world/streaming` on A | 48 streaming scenes, 45 with a `LoadCount`, 36 of them the `World_x_y` tiles (`World_0_0` to `World_5_5`), 32 with a buffer. Loaded: 13, the same as `/state` `scenes` apart from `DontDestroyOnLoad` (the manager's own scene, state `Always`; Unity's scene list leaves it out) and `EmptyPlaceHolder` / `GameManager` (Unity scenes the manager does not stream, now listed as `unityOnly`). `notAsUnitySays` empty on both copies all run |
| Buffers | every buffer read to its end sentinel (no `problem`); the loaded tiles' buffer item counts equal their live counts (`World_2_2`: 176 dynamic items, all with an item ID in slot 0, 121 static; `Tales`: 120 static items). Unused capacity after the data: e.g. 31560 of 32768 bytes |
| **One call, both copies: B joined** | `areas_compare`: **agree**, both at table version 13, 14 areas, all A's (`LoadCount` 1), B a replica of each; B's 14 loaded areas exactly its holdings in A's table |
| B warps to Day Dreamer's Orchard (streaming on) | **agree**, v22, 17 areas: the six orchard tiles A's and B a replica; A's four home tiles A's with no holder; nothing loaded on B that A lacked |
| Streaming off on A, B rejoins and warps to the orchard | **agree**, v37: **B owner** of `World_0_2` to `World_1_4` (A's `LoadCount` 0), listed as loaded on B and not on A (`loadedHereNotOnHost`) |
| A warps there, compares with `settle: 0` | the first read: A at v38 (it had taken the six tiles over: `host; Player2 replica`), B still at v37 (`owner Player2`), reported as 7 differences; every read from 0.5 s later agreed at v38 |
| Buffer hashes, A and B (`world_streaming {hash: true}`) | 41 of 45 world scenes the same bytes on both (B's world came from A's save); the 4 differing are A's home tiles, written again by each game when it unloaded them: the same item counts, different bytes |

No exception in either log. Saves 17/17 unchanged (nothing was written), A's config byte-identical after `game_transport {restore: true}`, `hostStreamsForRemoteHobbits` back on.

Not seen: three or more copies; a copy with no world loaded (the route answers 409, the compare reports it).

## 2026-11-19 — area claims for areas the host has not loaded (G-11), Photon, one machine

Backlog G-11: a client claims every area (streamed scene) it loads; the host refuses the claim while its own `LoadCount` for the scene is above zero, otherwise grants the first claim to arrive and records the owner; it takes an area over when it loads it, and hands it on when the owner or the host lets go (`systems/14-authority-and-areas.md`, Area claims). No area state moves (G-12). Driven by an agent through TOTS_Control on both copies; this mod's `multiplayer_status` gained an `areas` section (the area table and the host's decision log) and the test aid `multiplayer_test_area_race`. A scratch script (not in the repo) printed both tables.

**Setup:** Multiplayer 0.1.0. Photon region USA, East (ping about 215 ms). Saves backed up first (`20261119-122138-before-g11`). A hosted from Continue (`MrPlayer Tunnelly`, at the Ivy Bush) and set its clock to 9 AM; B joined with the Multiplayer button. Four game starts: a first build (bots only, then quit for a fix), a second (B's join and the warp of check 1, then quit to batch the table sends), a third (checks 1 to 4 and the host-leaves case), and the build that was committed (checks 2 to 5 and the host-leaves case again). B's ownership checks ran with `Host Streams For Remote Hobbits` off on A; B joined after it was switched off (third build: `multiplayer_leave` and `multiplayer_join {force: true}`; committed build: from the main menu).

| Check | Seen |
|---|---|
| A alone | the table lists A's own areas, each A's (`LoadCount` 1): the four tiles round the Ivy Bush and seven scenes loaded on every game wherever the hobbits were (`Audio`, `Background`, `Clouds`, `Tales`, `World_Additive_Foraging`, `World_Additive_MapLocations`, `World_HighDetail`) |
| **Found on the first build** | `StreamingWorld` holds world state but has no `LoadCount` (no `StreamingWorldScene`): a client would have claimed it and been granted it. Fixed before B ever joined: only scenes of the streamed world are areas, and a scene without a `LoadCount` is always the host's |
| B joins | B claimed its 14 loaded areas the moment it was synced; the host refused all 14 at once (`the host has it (LoadCount 1, 0.00 s after the claim)`); B's table matched A's (same version). On the batched build those 14 claims gave one table, not 14 |
| **1. Streaming on: B warps to the orchard, walks, warps home, walks 96 m** | 27 claims, **0 granted**, every one refused at once with A's `LoadCount` 1 (A loaded B's tiles through B's hobbit); B released 16 as it went. `multiplayer_status` on A: every orchard tile `Player (host)`, B a replica. B's camera loaded no tile A lacked |
| **2. Streaming off (B joined after): B warps to the orchard** | A lists **Player2 as owner** of the six orchard tiles A has not loaded (`World_0_2` to `World_1_4`): `granted to Player2 (claim #19, the first); the host has not loaded it`, 1.1-1.4 s after each claim (the 1 s wait for A's own load, plus up to one 0.2 s check). Already at B's join spot, the three tiles A lacked there (`World_2_1`, `World_3_1`, `HouseInterior`) were granted to B. B's table: `this game decides it` |
| **3. A warps to the orchard** | within one check, all six: `the host has loaded it (LoadCount 1): the host decides it from now; Player2 is a replica`; **owner A, B listed as a replica** on both tables |
| **4. B warps home** | B released the six orchard tiles (`Player2 released it`); **B is no longer listed there**, and since nobody else held them the orchard left A's table except as A's own areas. B's home tiles: refused (A had them) or, with A elsewhere, granted to B |
| The host leaves an area a client still holds | A warped home again from the orchard while B stayed: `the host no longer has it loaded; Player2 still hold(s) it: the earliest gets it in 3.0 s unless it lets go first`, then 2.9 s later `handed to Player2, the earliest still holding it (claim #19): the host left it` |
| **5. Two claims of one scene together** (`multiplayer_test_area_race`, two bots on A, A at home, A's `LoadCount` 0) | both claims of `World_0_2` reached A **0-17 ms apart**; after the 1 s wait **the first to arrive was granted**, the second `refused: Bot_x owns it`, a replica. Four races: twice the bot that sent first arrived first; twice the one that sent second arrived first (each connection sends at its own next service tick) and won, which is the rule: the host's arrival order. The bots' own tables agreed (`this game decides it` / `a replica: Bot_2 decides it`) |
| A claim of an area the host has | race on `World_2_2` (A's own tile): both bots refused at once, replicas |
| Hand-on | Bot_1, owner, released `World_0_2`: `handed to Bot_2, the earliest still holding it`. Bot_1 removed while owning `World_0_3`: `Bot_1 left the room (it owned it; handing it on to Bot_2)`, then handed to Bot_2 |

**Found and fixed in the run (no BUG number):** a table sent before the host had B's release still listed B in those areas, and B logged a role for areas it had just let go (`claimed; the host is waiting for its own load`); the host also logged its own hand-on after leaving an area as "granted". On the committed build B logs roles only for areas it holds, the pending text says the host may be waiting after leaving the area, and the host logs the hand-on as such.

No exception from the area service in either log. On the third build B's forced rejoin from inside a world logged 963 `NullReferenceException`s from game code while its old world was replaced (`NPCDialogue.IsInDialogue` from `NPCMovement.LateUpdate` 896 times, `MysteryFishable`, `MapLocationRequester` and others), all before B was synced and before any claim: added to BUG-50. The committed build's run, B joining from the main menu, logged none.

Not seen: a client's camera or cutscene loading a tile the host lacks (case 2 of the owner rule; the camera never did here), two real clients, a client dropping (process killed) while owning an area, the Steam transport. No area state moves yet (G-12).

**After the run:** `Host Streams For Remote Hobbits` set back to true; no save was written (`save_discard_new` found none); both games quit cleanly; all 17 save files match the backup. Transport config restored byte-identical.

## 2026-11-19 — shared clock, calendar and weather (G-10), Photon, one machine

Backlog G-10: the host's clock, calendar and weather for everyone; the clock runs while at least one player's own game would run it, and in a room no pause menu pauses the game (`systems/15-clock-and-weather.md`). Driven by an agent through TOTS_Control on both copies; this mod's `multiplayer_status` gained a `clock` section. A scratch script (not in the repo) read both statuses at the same moment and compared the clocks to the second.

**Setup:** Multiplayer 0.1.0. Photon region USA, East (ping about 220 ms). Saves backed up first (`20261119-115401-before-g10`). A hosted from Continue (`MrPlayer Tunnelly`, 04th Summer 1390) and set its clock to 9 AM; B joined with the Multiplayer button. 60 real seconds a game hour (a game minute a second). Run 1 on the first build; run 2, a short one, on the build that was committed (the fix below, exact minutes in the logs, no per-packet log lines for votes, a speed-scaled correction threshold).

| Check | Seen |
|---|---|
| The join | B's snapshot carried the host's clock (`#1 04/01/1390 09:39 +0.80s, running (the host is roaming)`); the first `Clock` packet after B's world loaded moved B's clock on by the load time (+14.4 game minutes; +12.0 in run 2), then B voted (`would run`) |
| **After the join, 5 min 40 s** | 18 paired samples, every 20 s: A and B **at most 0.34 game minutes apart** (mean 0.14; a game minute is a real second), through a stop and restart, and no correction needed after the join's: the two clocks run at the same speed and the gap is the network delay. Run 2: at most 0.24 over 40 s |
| **`debug_time {hour: 20}` on A** | B showed **8:00 PM 0.43 s** after A's change (B's log: `Following the host's clock: … 03:45 PM -> 08:00 PM (the host set its clock)`; `ShireTime.ToString` rounds to the quarter hour, so 03:45 was 3:53, as the samples show); back to 9 AM: 0.31 s |
| **B in a dialogue** (Young Tom Cotton) | B's vote `would stop (Dialogue)`; A's clock and B's kept running (`the host is roaming`), 0.34 game minutes apart |
| A in its pause menu (Lorebook) and B in the dialogue | both clocks stopped at 11:28 (`every player is busy (host: Pause, Player2: Dialogue)`); **A's `timeScale` stayed 1** (`Pause would pause this game; in a room with others it keeps running`) |
| B leaves the dialogue, A still in the menu | both clocks ran again (`Player2 is roaming`) |
| **B warps 165 m to Day Dreamer's Orchard while A is in its menu** | A loaded the six orchard tiles (4 → 10 tiles, B's hobbit in 12 zones) without leaving the menu. In G-06's follow-up a paused host had stayed at 4 |
| **`debug_time {weather: Rainy}` on A** | B: `The host overrides the weather: Rainy.`; rain falling at the orchard on B's screen a few seconds later (`g10_B_before_rain.jpg`, `g10_B_rain_from_A.jpg` in the session notes); `/time` on B read Rainy |
| **`debug_time` on B** (hour 6, weather Dry) | **Refused**: B's log `Not setting the clock to …06:00 AM: the host owns the clock, calendar and weather in a room (G-10)` and `Not overriding the weather (Dry)`; B stayed at the host's 12:44 PM, Rainy. Speed 10 s and pause on B: back to the host's 60 s and running the next frame (the pause only took B's vote away). TOTS_Control's own answer still lists the change as made, with `before` equal to `now` |
| B's debug "next day" (`POST /time/next-day`) | refused: no night on either game (`Not starting a night (bed, passing out or next day): … (G-19)`); TOTS_Control answered 500 "the game did not start a day transition" |
| Season and speed on A | `season: Autumn` on A: B Autumn (overridden) within 1.5 s; `off` (season and weather): both back to Summer, Dry. Speed 30 s a game hour on A: B took it; 0.46 game minutes apart at double speed (the same network delay) |
| B leaves the room | both games back on their own clock: `Out of the shared clock: this game's own clock again (running, Default)` on each |

**Found and fixed in the run (no BUG number):** closing A's pause menu logged `Default pauses this game again`: for the frame between the state change and the game's own time-scale update, the per-frame check put `timeScale` back to 0 (the game set it to 1 at the end of that frame). It now leaves the time scale alone when the pause ends that frame (`GameStateManager.m_NextTimeState`). Run 2: opening and closing A's menu, `timeScale` 1 throughout, no such line.

No exception in either log in either run. Not seen: midnight and the night (G-19), a client's cutscene, festival or day-jumping quest (their clock and weather changes are refused: A-09, A-10, A-01), a test bot (it does not vote), more than one client, the Steam transport.

**After the run:** no save was written (`save_discard_new` found none); both games quit cleanly; all 17 save files match the backup. Transport config restored byte-identical.

## 2026-11-19 — item ID ranges per player (G-09), Photon, one machine

Backlog G-09: every game makes item IDs in a range of its own, `slot × 2^32 + number`, the host's slot 0 and each joiner's given by the host at the join (`systems/09-world-sync-and-save-data.md`, section 3). Driven by an agent through TOTS_Control on both copies, with this mod's new `multiplayer_item_ids` (the check: items by slot, every place holding an item, a save file's `ItemManager` block) and two TOTS_Control additions (TOTS_MCP): `/inventory {ids: true}` gives each entry's item IDs, and `debug_give` answers with the new items' IDs.

**Setup:** Multiplayer 0.1.0, the build committed except two later changes to the check tool (`newest`, added between the two halves of the run, and names for untranslated item types, after it). Photon region USA, East. Saves backed up first (`20261119-112753-before-g09`). A hosted from Continue (`MrPlayer Tunnelly 04th Summer 1390, 09_30 AM`: 1966 items, IDs 0 to 1972); B joined with the Multiplayer button.

| Check | Seen |
|---|---|
| A before the join | slot 0, counter 1973: the game's own value (highest ID plus one), unchanged by this mod. A's save file: 1966 items, 1966 distinct IDs |
| B's join | A's log: `Player2 (a500…) makes item IDs in slot 1: 4294967296 to 8589934591`. B's log: the host gave slot 1 (before any world was loaded), then after B's world read `the next is 4294967296 (slot 1 #0) (was 1973)` |
| **A and B each `debug_give {item: Carrot}`** | A's new Carrot **1973**, B's **4294967296** (slot 1 #0); `/inventory {inventory: Backpack, ids: true}` on each shows it. `multiplayer_item_ids` on both: no ID in two places, none missing |
| B warps to Day Dreamer's Orchard | B made 4294967297 (slot 1); A, loading the orchard for B's hobbit, made 1974 and 1975: forage spawner refreshes, `Forageable_WildBeef` (named after the reload). The same refresh came out differently on the two games: G-12's problem, not an ID clash |
| **A saves** | B left the room first (it goes on in slot 1 in its copy). A's `MrPlayer Tunnelly 04th Summer 1390, 12_15 PM`: its `ItemManager` block holds 1969 items, 1969 distinct IDs, all slot 0 (B's items stay on B until G-14). By mistake `save_checkpoint` first ran on B (the selected copy) and wrote B's offline copy as `Balbo Smallburrow 04th Summer 1390, 11_45 AM`: 1968 items, 1968 distinct IDs (1966 in slot 0, 2 in slot 1). Both saves were discarded afterwards |
| **Both reload** | Both games quit. A: Continue loaded the 12_15 save and hosted; counter 1976, its Carrot 1973 in the backpack, 1974 and 1975 the Wild Beef in `World_1_2` / `World_1_3`. B relaunched and joined: slot 1 again, counter 4294967296; its world 1969 items, all slot 0. **Neither game has an ID in two places** (`multiplayer_item_ids`: `sharedCount` 0, `missingCount` 0) |
| The orchard again | B warped there: both games loaded A's buffers, made nothing new and show the same Wild Beef, 1974 and 1975 |
| A test bot | `multiplayer_bot_spawn` on A: Bot_1 got slot 2 (8589934592 on); A's counter did not move |
| B leaves and rejoins from inside the world | slot 1 again (A's table still lists Bot_1's slot 2: a slot is never given twice in a room). A Carrot on B: 4294967296 again, the number of B's first Carrot, which never reached A's world |

Seen on the way, for G-14: B's backpack is A's, read from A's save, items and IDs included (A's Carrot 1973 was in it after the reload).

Not seen: a scene's initial items made on a client (every tile reached had a buffer in A's save; they use the same counter), more than one real joiner, the Steam transport.

**After the run:** while both games ran, `save_discard_new {backup: 20261119-112753-before-g09}` deleted the two new saves; both games quit cleanly; `save_restore` of that backup put back `UserPrefs.dat`; all 17 files match it. Transport config restored byte-identical.

## 2026-11-19 — the wardrobe keeps a joiner's hair (BUG-60, G-08), Photon, one machine

BUG-60, found in the run below: after a wardrobe visit B's hobbit had no hair. Driven by an agent through TOTS_Control on both copies; `multiplayer_status` gained `look.wardrobeSlots` (the game's wardrobe slots against what the hobbit wears) for this.

**Setup:** Multiplayer 0.1.0, the build committed (only a log line's wording changed after the run). Photon region USA, East. Saves backed up first (`20261119-111122-before-bug60`); both clocks paused. A hosted from Continue; B joined with the Multiplayer button, its look from `[AutoSave]Balbo Smallburrow` (ginger hair, plain undergarments: that save has no shirt or breeches).

**The cause, confirmed:**

- B's log at the join: the game's `UpdatePlayerFromSave` ran with "hobbit not made yet", so it skipped its block, which ends with `CharacterCustomisationManager.InitialiseSavedRecipes`; this mod then made and dressed the hobbit.
- `wardrobeSlots` on B after the join: `filled: false`, every slot empty while the hobbit wore `WdrHbt_Hair_MidLongLooseTie_Base_Mesh_Recipe`, eyebrows, foot hair, skin and face recipes. On A, the host with its own save: also `filled: false` (the mod makes the host's hobbit after that read too), its hair `WdrHbt_Hair_Short_Mesh_Recipe`, shirt and breeches unheld.
- The game code: opening a wardrobe (`EnterCustomisation` → `GetCurrentOutfit` → `ClearPreviews`) marks every slot changed, and the rebuild half a second later takes every empty slot off the hobbit and puts the default underwear on for an empty shirt or breeches slot. That is what the first run's first wardrobe screenshot showed: default underwear, no hair.

**The fix, seen:**

- B used the home's wardrobe: the log said the slots were never filled and were filled before it opened; `wardrobeSlots` then `filled: true`, nothing differing. The wardrobe showed B with its hair. B chose a top and pressed Randomise Clothing (Fisher's Shirt, creased breeches, a cape, round spectacles), then Back and Save Changes & Exit.
- After: B's hobbit still wears its hair (`Hair=WdrHbt_Hair_MidLongLooseTie_Base_Mesh_Recipe`; the look's recipes 7822 characters, against 5910 when it went bald); its look was sent again and A redressed B's hobbit (equal hashes, `c1c38f19`). Screenshots on both games show B's hobbit with its ginger hair and the grey cape beside A's white-haired one.
- A (the host) used the wardrobe too: its slots were filled at the opening, A's hair and clothes stayed, and closing without a change left A's look unchanged on both games.
- No exception in either log.

**After the run:** while both games ran, `save_discard_new` deleted the two autosaves the wardrobes wrote (`[AutoSave]Balbo Smallburrow 04th Summer …` from B, `[AutoSave]MrPlayer Tunnelly …` from A); both games quit cleanly; `save_restore` put back the two old autosaves the writes had rotated out (one of them B's appearance save) and `UserPrefs.dat`; all 17 files match the backup. Transport config restored byte-identical. A client writing saves is G-20's.

## 2026-11-19 — G-06's open items: barks, memory, GPU, a paused host; G-07 and G-08 checks, Photon, one machine

G-06 left four things unseen (barks and quest signs, memory with both games running, GPU time, a paused host), G-07 two (NPCs stepping round a remote hobbit, camera volumes), G-08 one (a wardrobe change sent again). Driven by an agent through TOTS_Control, with three new tools of this mod (`13-control-tools.md`): `multiplayer_test_triggers` (what the game's "is the player here" triggers counted, which barks started, camera view changes), `multiplayer_perf` (memory and frame timing read inside the game) and `multiplayer_test_npc_walk` (an NPC sent walking through a hobbit). Scratch scripts (not in the repo) sampled both games.

**Setup:** Multiplayer 0.1.0, two builds of this task (the second adds process memory read from Windows, the two GPU sources apart, the bark manager's playing layers; otherwise the build committed). Photon region USA, East. Saves backed up first (`20261119-104258-before-g06-open`). Run 1: A alone with a test bot. Run 2: A hosting from Continue at the Ivy Bush, B joined with the Multiplayer button (its look from `[AutoSave]Balbo Smallburrow`); both clocks paused.

### Barks and quest signs (G-06)

- **What the game has.** With the bot taken round the world, 35 of the 36 world tiles were loaded on A in turn: no `BarkTrigger` anywhere, and the only `QuestPlaceHolderCanvasFade`s are two inactive developer test objects (`DEV_TJM/TJM_TestForceDialogue/…` in the `Tales` scene). No game code creates either. So the patches G-06 added for them guard nothing a player meets; they stay, harmless. What does make barks happen near the player: the bark areas (`BarksLocationArea`, through the area visitors G-07 already keeps remote hobbits out of), and the player prefab's own `BarkerProximityTrigger` (a 5 m sphere, child `BarkTrigger`), which makes the barkers it touches "player proximity barkers", the NPCs the location barks pick from.
- **Found: BUG-59** (fixed here). A remote hobbit is the player prefab, so it carried that proximity trigger: the NPCs near another player's hobbit became proximity barkers in this game. `BarkerProximityTrigger_Patches` now skips a remote hobbit's trigger, and a remote hobbit's barker touching any such trigger.
- **Found: BUG-58** (fixed here). The prefab's `PlayerBarker` has the local player's speaker ID, and the bark manager adds by speaker ID with `TryAdd` but removes by speaker ID unconditionally. Reproduced on A with the bot's `PlayerBarker` switched back on (`multiplayer_test_remote_hobbit {component: PlayerBarker, enabled: true}`): it joined A's proximity barkers; switched off (as when a remote hobbit goes), A's own `PlayerBarker` lost its lookup (`lookupOwner: none`): from then on the barks the player speaks in quests (`ActivateBarksAction`) find no barker on the host. `RemotePlayer` now switches the remote hobbit's `PlayerBarker` off before it wakes; seen: the bot's and B's `PlayerBarker` off, A's lookup A's own throughout.
- **Bot, run 1:** walking from 47 m away into the Ivy Bush yard, the bot's proximity trigger touched eight NPCs and A's hobbit: every event `skipped`, none of those NPCs in A's proximity list; A's own trigger touching the bot's hobbit: `skipped`.
- **B, run 2 (the done-means test).** A stood 32 m from the Ivy Bush with one NPC near; B stood, then walked for 30 s, among the Ivy Bush NPCs.
  - On A: 16 proximity events and 14 camera-volume events from B's hobbit, all `skipped`; A's proximity barkers stayed A's own hobbit and its one neighbour; no bark started; `IvyBushBarks` not playing; A's camera view unchanged (2 changes, the last 306 s before).
  - On B, the same walk: 16 proximity events counted (the NPCs it passed), 5 barks started by an NPC 3 to 7 m from B, `IvyBushBarks` playing, B's view changed 6 times.
  - Then A walked into the yard: on A, proximity counted for five NPCs, a bark started 2.5 m from A three times, `IvyBushBarks` playing, the view changed 3 times.
- Not explained: after walking out of the yard, one NPC (`Hbt_Tertiary14`) stayed in A's proximity list 21.9 m away although A's trigger counted its enter and its exit once each. Remote hobbits played no part in it (no skipped event for it). Possibly the game's own speaker-ID keying (`RefCountedBarkers.Remove` checks the barker's speaker ID in the lookup); not looked into.

### Memory with both games running (G-06)

Read inside A by `multiplayer_perf`: Unity's allocator (`Profiler.GetTotalAllocatedMemoryLong` / `Reserved`), `GC.GetTotalMemory`, and the process's private bytes and working set from `K32GetProcessMemoryInfo` (Mono's `Process` gives 0 for them on Windows). Free RAM 0.6 GB with A alone and 1.6 to 2.1 GB with both (Unity editor and Rider were also running); Windows had trimmed A's working set from 3.7 to 2.4 GB, which is why G-06 could not use it. Samples are 10 s each, taken 15 to 20 s after B moved.

| A's state | A's tiles | A: Unity allocated / reserved | A: GC heap | A: private bytes | A: working set |
|---|---|---|---|---|---|
| A alone (before B joined) | 4 | 4287 / 4978 MB | 374 MB | 10,595 MB | 3,706 MB |
| B beside A | 4 | 4321 / 5044 MB | 353 MB | 10,921 MB | 2,382 MB |
| B at Day Dreamer's Orchard (two readings) | 10 (+6: `World_0_2` to `World_1_4`) | 4347 / 5060 MB | 364-371 MB | 10,965 MB | 2,422 MB |
| B beside A again | 4 | 4330 / 5060 MB | 395 MB | 10,956 MB | 2,438 MB |

So B's six far tiles cost A about +27 MB of Unity allocation and +44 MB of private bytes, given back (−18 MB allocated) when B came back; reserved and private memory are not returned. B joining (its hobbit, its look, the room) cost A about +34 MB allocated, +326 MB private. B itself: 4.2-4.3 GB allocated, 10.8-10.9 GB private, 4 tiles near A, 6 at the orchard (a client streams only for itself).

### GPU time (G-06)

Readable in this build: `FrameTimingManager.GetLatestTimings` gives `gpuFrameTime` on Direct3D 11 although `FrameTimingManager.IsFeatureEnabled()` says false, and Unity's `GPU Frame Time` counter (`ProfilerRecorder`) gives the same numbers. RTX 4070, 1921 × 1080, vsync on at 60 Hz: every reading was 60 fps (frame p95 16.65-16.8 ms), so the frame rate is capped and the GPU and CPU times are the measure.

| A's state | A: GPU ms (mean / p95) | A: CPU main thread ms | B: GPU ms (mean / p95) |
|---|---|---|---|
| A alone | 9.0 / 9.8 | 10.6 | — |
| B beside A | 12.7 / 14.1, then 9.0 / 11.2 | 14.1, then 12.8 | 13.6 / 14.8, then 8.6 / 9.9 |
| B at the orchard (A has 10 tiles) | 9.9 / 11.9 and 10.3 / 11.2 | 12.6 | 13.0 / 13.8 |

The two games share one GPU, so the numbers move with what the other draws; the spread between the two "beside" readings (12.7 and 9.0 ms) is larger than any difference between near and far. Six more tiles loaded on the host showed no GPU cost that stands out from that.

### A paused host (G-06, case 1 of the owner rule)

B stood beside A. A opened its pause screen (gamepad Start: the Lorebook, game state `Pause`, `timeScale` 0); B warped to Day Dreamer's Orchard and walked 6 m; A stayed paused for about 70 s, sampled every second; then A closed the screen (gamepad B).

- During the pause B's hobbit on A moved at once: the warp, then the walk at 10 packets a second (the playback runs on real time). A kept sending its own position once a second (its send timing is real time too).
- A's scene list did not change for the whole pause: 4 tiles, and B's hobbit stayed counted in the 8 streaming zones around the Ivy Bush (no physics step, so no trigger exit or enter). So for as long as a host is paused, a player can stand in an area the host has not loaded: the owner rule's case (G-11).
- After resuming: within 0.4 s the hobbit was in 12 zones, at 1.0 s A had 7 tiles, at 1.6 s 10 (B's six orchard tiles).
- Nothing broke on either side: no exception in either log during the run.

### G-07: NPCs step round a remote hobbit

`multiplayer_test_npc_walk` warped a villager to 7 m from the remote hobbit on a flat strip west of the Ivy Bush (x −11, z 4 to 16) and sent it walking through the hobbit to 5 m beyond, with the game's own movement request. With the bot's hobbit: obstacle on, the villager bent its path from about 3 m before and passed at 0.40 m (its radius 0.2 + the obstacle's 0.2), twice; with the obstacle switched off (`multiplayer_test_remote_hobbit {component: NavMeshObstacle, enabled: false}`), it walked straight through (0.01 m). With B's hobbit on A: 0.40 m on, 0.02 m off. Two other runs were cancelled by the villager's own schedule right after the warp.

### G-07: camera volumes

The bot walked through the Ivy Bush's four camera volumes (`Box Col 1` to `3`, `Inside`): 22 enters and exits, all `skipped`; A's camera view did not change (2 changes before and after). A's own hobbit along the same path: counted, 4 view changes. With B in run 2, the same (above).

### G-08: a wardrobe change is sent again

B walked into the home and used the wardrobe (`player_interact_with`), chose a top, pressed Randomise Clothing, then Back and Save Changes & Exit. B's `look.sent` went from 1 to 2 (`changed clothes` in its log) with the wardrobe hash `b28bb9c8` → `2cdf83e0`; A's `look.received` 1 → 2, and A redressed B's hobbit: its `wearing` hashes equal to B's own hobbit's. A screenshot on A shows B's hobbit in the new white shirt and grey breeches.

- **Found: BUG-60** (fixed the same day: the section above): after the wardrobe, B's hobbit has no hair, on B's own screen and so on A's (in G-08's screenshots it had). The wardrobe's preview was already bald before anything was changed.
- **Seen, for G-20:** "Save Changes & Exit" made B write an autosave of the host's world into the shared save folder (`[AutoSave]Balbo Smallburrow 04th Summer 1390, 09_45 AM`), which rotated one of the folder's old autosaves out. Discarded and restored afterwards.

### After the run

`save_discard_new` deleted B's autosave; both games quit cleanly; `save_restore` put back the rotated-out autosave; all 17 files match the backup. The transport config was restored byte-identical. No exception from this mod in either log.

## 2026-11-19 — appearance and name tags (G-08), Photon, one machine

Backlog G-08: a joiner wears the look of one of its own saves, each game shows the other players' hobbits in their owners' looks, and each remote hobbit has a name tag. Driven by an agent through TOTS_Control on both copies, with a scratch script (not in the repo) that printed `multiplayer_status` `look` and `remoteHobbits[].look` / `nameTag` from both. A look is compared by its recipe hashes (`dna` / `wardrobe` / `color`, `13-control-tools.md`). The screenshots named below are in the session notes folder (`g08_*.jpg`).

**Setup:** Multiplayer 0.1.0, two builds of this task (run 1: the first; runs 2 and 3: the joiner's look applied from both places, status diagnostics for the name tags; run 3 also sets the joiner's hobbit name: the build committed). TOTS_Control and ModdingTools as installed. Photon region USA, East. Saves backed up first (`20261119-101253-before-g08`); A's clock paused. A hosted from Continue (`MrPlayer Tunnelly 04th Summer 1390, 09_30 AM`). B: `multiplayer_configure {appearanceSave: "Elgantine Greenhand 08th Summer 1390, 09_30 AM"}` in the main menu (the tool read the save: personality `Personality_Basic`, recipes 3680/2344/1394 chars), then joined with the Multiplayer button.

**What was done:**

| What | Evidence |
|---|---|
| Reading a look from a save in the main menu | `configure` answered with the save's hobbit (`CUSTOMISATION_PLAYERFIRSTNAME_OPTION_54 …`, `Personality_Basic`); the game's private save types (`PersistentDataV2`, `SaveFileWin32`) read through the publicised reference without error. `list_saves` still named A's save as the one Continue loads |
| **Run 1: BUG-44 still there** | B's own hobbit wore A's look (`wearing` `dd64ba3d/31bb9c04/10ca68a9`, A's hashes); `joinerLook` null. The prefix on `UpdatePlayerFromSave` never acted: on a join the game's post-read runs when `PlayerManager` registers, before this mod's save system has made the hobbit |
| Run 1, the rest already worked | on A, B's look arrived (`received: 1`) and B's hobbit was dressed in what B sent; on B, A's hobbit was dressed from the snapshot (`source: host's save`, A's hashes); both name tags created (`Player2` on A, `Player` on B) |
| **Run 2: B wears its own look** | B's log: `Joined a world, the game dresses its hobbit: hobbit not made yet, save record has the host's look.`, `This player's hobbit wears its own look, not the host's: save Elgantine Greenhand …`, `Joined a world, this mod made the hobbit: hobbit made, save record already has this player's look.`, `Sending this player's look (joined): … 1176 bytes`. B's `localHobbit.wearing` `dd64ba3d/e240cb7b/c0127e78` = the save's (`joinerLook`) |
| **On A, B's hobbit has B's look** | `remoteHobbits[Player2].look.dressedIn` source `save Elgantine Greenhand …`, `wearing` `dd64ba3d/e240cb7b/c0127e78`, the same as B's own hobbit. Screenshot `g08_A_sees_B_elgantine.jpg`: B's hobbit (curly ginger hair, brown waistcoat and skirt) beside A's white-haired hobbit, with `Player2` over its head |
| **On B, A's hobbit has A's look** | `dressedIn` source `host's save`, `wearing` `dd64ba3d/31bb9c04/10ca68a9` = A's own. Screenshot `g08_B_view_elgantine.jpg`: B's hobbit in the middle, A's white-haired hobbit with `Player` over it |
| B's look against the default | a test bot (`multiplayer_bot_spawn` on A) is never dressed: its hobbit (`wearing` `d4245bad/6eefd08b/f72d5845` once built) looks much like Elgantine's (ginger hair, brown dress). `g08_A_B_vs_default_bot.jpg`: both, tagged `Bot_1` and `Player2` |
| **A rejoin with another save** | B: `appearanceSave` `[AutoSave]Balbo Smallburrow 01st Summer 1390, 10_30 AM`, `multiplayer_leave`, `multiplayer_join {force: true}` (the host's world replaced B's). B's hobbit and A's copy of it both `dd64ba3d/b28bb9c8/12cd6e40` (the save's); on screen a ginger hobbit in a light shirt and trousers, unlike the bot's dress (`g08_A_sees_B_balbo.jpg`, `g08_B_view_balbo.jpg`). The bot's hobbit on B was dressed from the host's record of it (`source: this world's save`) |
| **Run 3 (the build committed)** | B joined with the Balbo save: same hashes on both games; B's hobbit name now the save's, `Balbo Smallburrow` (run 2: `Player2`, its name in the room, from its record in the host's save). Screenshots `g08_final_A_view.jpg` (B's hobbit tagged `Player2`) and `g08_final_B_view.jpg` (A's hobbit tagged `Player`, B's own in the middle) |
| Name tags | every remote hobbit, bots included, tagged with the player's room name in the game's font (`Fallohide SDF`), cream on a dark outline, just above the head; `hiddenBecause` `behind the camera` / `off screen` when out of view. Screen 1921 × 1080; the tag canvas (order -100) is drawn under the game's (`UniStorm Canvas` and `Canvas` 0, `Canvas` 999) |
| **No exceptions in run 3** | neither log has an exception, including B's quit with dressed hobbits on both sides |
| Saves and config untouched | `save_discard_new` (each run): nothing written; `save_restore`: already matches, 17 identical. Transport restored; A's config file gained only the new empty `Appearance Save` entry |

### Problems seen

- **The first screenshot after a warp missed B's hobbit** (and its tag): playback is a network delay plus 0.15 s behind, so it was still at the old place. A second screenshot showed both.
- **Run 2, A's own load** (before anyone joined): one `NullReferenceException` in `BarkPlayer.Init` (from `BarkManager.Start`) and five in `ViewConeFadeManager.DialogueFocusPosition` (`Player.Instance` not set yet). Not seen in run 3; nothing of this task's runs then.
- **Run 2, B's forced rejoin**: the game's `NavigationBird.TooFarAwayForFlyIn` and, as the old world unloaded, `PinnedTaskTrackerUI.UpdateTrackedVisuals` threw `NullReferenceException` (added to BUG-50: a second world load in a session).
- The avatar's getters lag a just-applied look: right after a remote hobbit was dressed, `wearing` differed from `dressedIn`; a few seconds later they matched.

### Not exercised

- Changing clothes at a wardrobe (the look is sent again 1 s after the wardrobe closes; compiled only).
- A player with no saves (default hobbit), a save name that does not exist at join time (configure refuses it), the Steam transport, a third player.
- Tags while the game is paused, at a distance, or behind walls.

## 2026-11-19 — remote hobbit animation and component audit (G-07), Photon, one machine

Backlog G-07: each player's hobbit animation and held tool shown on the other's game, and what else the player prefab does on a remote hobbit. Driven by an agent through TOTS_Control on both copies and two scratch scripts (not in the repo): one polled `multiplayer_status` (`remoteHobbits[].animation`) and `multiplayer_test_remote_hobbit` (`animation`, `mainCamera.viewport`) on A, the other took `GET /screenshot` on A whenever B's hobbit was on A's screen. The screenshots named below are in the session notes folder (`g07_*.jpg`).

**Setup:** Multiplayer 0.1.0, three builds of this task (run 1: animation; run 2: plus the audit fixes; run 3: plus the audio listener fix and the BUG-54 diagnostics, the build committed). TOTS_Control and ModdingTools as installed. Photon region USA, East. Saves backed up first (`20261119-092855-before-g07`); both clocks paused (`debug_time {pause: true}`). A hosted from Continue, B joined with the Multiplayer button. The watering can was unlocked on each game for the run (`debug_unlock`, not saved).

**What was done:**

| What | Evidence |
|---|---|
| B's hobbit idle on A | `animator`: `activated: true`, `locomotion: Idle`, `Root Locomotion=GenHobbit_Locomotion_Idle01a_FN`, an idle fidget (`Rig_Fidget_HandInspect`) on `OVR Action`; art at local zero with no rotation (the G-05 "tilted pose" is gone) |
| **B walks** (`player_walk_to`, 17 m and 7 m) | on A: speed 3.0, `locomotion: Locomotion`, `GroundVelocity 2.0`, the game's `Locomotion_Run01a_FN` / `Walk01a_FN` blend, `Start01a_Walk` and `Stop01a_March` additive layers at start and stop, lean layers in turns. Screenshots: B mid-stride with arms swinging (`g07_walk_1.jpg`, `g07_walk_2.jpg`) |
| **B skips** (`run: true`) | `moveMode: Skip`, `locomotion: Skip`, `LocomotionState 3`, `Locomotion_Skip_02a/03a_FN` clips; screenshot `g07_skip_3.jpg` (can in hand) |
| **B holds the can** (`tool_equip`) | state `hold: Hold_WateringCan`, `tool: WateringCanStarterItemType`; animator `OVR UpperBody=GenHobbit_Rig_Hold_WaterCan_01a`; log `Remote hobbit Player2: shows the WateringCanStarterItemType in its Both hand (4 renderers)`. Walking: `Hold_WaterCan_Walk_01a`, skipping: `Hold_WaterCan_Run_01a` (`g07_holdwalk_2.jpg`) |
| **B waters** (`garden_water {bed: 4, all: true}`: watered 1 of 1) | while B pours: `moveMode: Strafe`, `pouring: true`, `toolActive` 0 → 1.0, `OVR UpperBody=Hold_WaterCan_01b`; screenshot: B tipping the can over the bed with water coming out (`g07_water_3.jpg`, run 1; `g07_water_run2.jpg`, run 2). After: `toolActive 0`, `Hold_WaterCan_01a` |
| **A pressing Use does not animate B's hobbit** | A with its own can held Use 3.5 s (`gamepad/hold Interaction/Use`): A's own animator `Hold_WaterCan_01b`, `toolActive 1.0`, A sending `pouring: true`; B's hobbit on A throughout `Hold_WaterCan_01a`, `toolActive 0.0`, `use: null`. The other way: B's copy of A's hobbit showed A pouring (`Hold_WaterCan_01b`, `toolActive 1.0`) |
| A generic animation: B gathers a Sperage (`gather`) | on A: the can put away (`tool: null`), `generic: 1`, `OVR Action=GenHobbit_Gardening_HarvestHand_LN_01a`, then the can back; screenshot B bending to the ground (`g07_gather_4.jpg`) |
| Audit, run 2: A in its home area, B's hobbit walks into Ivy Bush on A | A's `player_info` location stays `Player's Home`; A's toasts empty (before the fix a remote hobbit entering a map location's area showed this game's player the location toast and could unlock it: game code, `MapLocation.EnterMapLocation`) |
| Audit, runs 2 and 3: components on B's hobbit on A | `GrassShaderGlobalPostion`, `PlayerAudioListener`, `WeatherAmbianceController` off; in run 2 the hobbit's own `AudioListener` was **on** (nothing switched it off once the AudioManager no longer heard of it): fixed for run 3, where it is off; `NavMeshObstacle` on `RemoteHobbitAvoidance`; the tool copy has only `MeshRenderer`s and `ParticleSystemRenderer`s (the can's canvas taken out in run 2) |
| **No exceptions from remote hobbits** | run 1: 12 minutes from B's join; A's log has no error after the remote hobbit was created, B's has one game `NullReferenceException` in `NavigationBird` (BUG-50's guide bird, after harness warps) and `BoxCollider does not support negative scale` warnings from streamed scenes. Run 2: 5 minutes, none on either game. Run 3: none until the quits |
| **BUG-54 reproduced and caught** | at every quit of B (3 of 3): `RemotePlayer Player: OnDestroy`, then `A remote hobbit's CharacterAnimator (instance -136236) is destroyed and takes itself out of the ScriptsUpdater (updater -26848)`, then `BUG-54: a destroyed CharacterAnimator (instance -136236, a remote hobbit's) was still in the game's ScriptsUpdater (updater -26848); taken out`, and no exception. The animator's own unregister ran, on the same updater, yet the updater reached it in the same loop: the hobbit is destroyed (`DestroyImmediate`) from inside a script update during the quit (inferred from the log order) |
| A dropping B's hobbit when B left | `Player Player2 left the room.`, `left 10 streaming zone(s) as it went`, `OnDestroy`, nothing after |
| Saves and config untouched | `save_discard_new`: nothing written; `save_restore`: already matches, 17 identical. Transport config restored byte-identical |

### Problems seen

- **The hobbit's `AudioListener` left on** once `PlayerAudioListener` was switched off (run 2); fixed in run 3.
- B logged the game's `NavigationBird` `NullReferenceException` (`NodeNavigationStatus.get_TurnDirection`) once after harness warps, as in G-05 (BUG-50's area).
- A camera-volume check was inconclusive: A walking into a `SeparatedTransitionVolume` changed its camera distance (1.4 → 2.0 m), but standing outside twice gave 1.4 and 1.1 m, so the volume's effect could not be told from noise; B walking through it was not tried.

### Not exercised

- NPCs avoiding a remote hobbit (the obstacle is there; the villagers on the Ivy Bush square barely moved in 40 s).
- Emotes, the tool's hand rig (`DynamicRig`), carried things that are not tools, other tools (only the watering can).
- The Steam transport; a third player.

## 2026-11-19 — remote hobbits and streaming on the host (G-06), Photon, one machine

Backlog G-06: what a far-away remote hobbit makes the host load, what it costs, and the decision that followed: the host keeps streaming for remote hobbits, clients stop (`systems/14-authority-and-areas.md`, Streaming). A sampling script (in the session's scratchpad, not in the repo) read an instance's `GET /state` four times a second (frame count, `realtimeSinceStartup`, loaded scenes) together with the process's working set, private bytes and CPU time, and fired the moves at set times through the mod's and TOTS_Control's routes.

**Setup:** Multiplayer 0.1.0: the build of 855a226 for the "before" runs, this task's build for the rest (deployed twice; the second deploy only added `hostStreamsForRemoteHobbits` to `multiplayer_configure`). TOTS_Control and ModdingTools as installed. Photon region USA, East. Saves backed up first (`20261119-052001-before-g06`). The machine has 32 GB: 8.8 GB free with no game running, 2.3-4.5 GB with A alone, 0.1-0.6 GB with A and B. On the later starts both clocks were paused (`debug_time {pause: true}`); on the first, both games reached midnight during a run.

**What was done:**

- Before (855a226), A alone at the Ivy Bush: 30 s idle; `multiplayer_bot_spawn`; the bot to Day Dreamer's Orchard at 40 m/s, standing there, warped back beside A; the bot warped to eight far points (corners and edges, 150-250 m out); two more bots, all three beside A, then warped to three corners; all three removed. Then B joined (`game_launch {instance: 2}`, `game_quickstart {join_multiplayer: true}`) and was warped to the orchard (`POST /player/warp`) while both games were sampled.
- After (this task's build), A alone again: 20 s idle; a bot spawned (it stands at the pond), walked to the orchard at 40 m/s and was removed there. Then B joined: B warped to the orchard, A warped to Old Noakes' Smial, B left the room (`multiplayer_leave`) at the orchard, both games sampled. Last, on the final build, A alone: `multiplayer_configure {hostStreamsForRemoteHobbits: false}`, a bot spawned and walked to the orchard; switched back on, a second bot did the same; both removed.
- Then `save_discard_new` (nothing to delete), `game_quit`, `save_restore`, `game_transport {restore: true}`.

### Seen working

| What | Evidence |
|---|---|
| **A far remote hobbit loading tiles on the host** (before) | A alone: `World_2_2`, `World_2_3`, `World_3_2`, `World_3_3`. The bot passing to the orchard: `World_1_2` 1.3 s after the move to `World_0_4` and `World_1_4` at 4.3 s, 10 tiles. Warped back beside A: those six unloaded within 0.75 s. B's warp to the orchard loaded the four orchard tiles A did not already have within 1.1 s |
| Cost of one far hobbit (before) | 52 fps before and after (51.6 / 52.1, 52.2 / 51.9); worst 0.25 s interval 47.8 fps; CPU 3.7-4.1 cores either way; working set 5.93 GB with the bot at the orchard, 5.92 GB with it beside A |
| **Cost of three far hobbits** (before) | from beside A to three corners: 4 → 16 tiles in 1.85 s (0.15-0.25 s a tile); fps 52.1 → 51.4 (2 s windows 50-52), worst 0.25 s interval 45.1 fps, during the loads; CPU 4.41 → 4.31 cores; working set 6057 → 6135 MB, private 11425 → 11613 MB |
| The grid | the bot at eight far points: tiles `World_0_0` to `World_5_5` (6 × 6); a hobbit holds 2 × 2 of them at a corner, 2 × 3 elsewhere |
| **BUG-57 found** (before) | after the three bots were removed in the corners, A still had `World_0_0`, `0_1`, `0_4`, `0_5`, `1_0`, `1_1`, `1_4`, `1_5`, `4_0`, `4_1`, `5_0`, `5_1` loaded minutes later (read when B joined) |
| **BUG-57 fixed** (after) | the bot removed at the orchard: A unloaded its six tiles within 0.64 s; log `Remote hobbit Bot_1: left 12 streaming zone(s) as it went, so their scenes can unload`. B leaving the room at the orchard: the six unloaded on A within 0.7 s (`Remote hobbit Player2: left 12 streaming zone(s) …`) |
| **The host streaming for a real B** (after) | `multiplayer_status` on A: B's hobbit `streaming: {streams: true, zonesInside: 14}` at the pond, log `RemotePlayer Player2: streams areas (this game hosts)`. B's warp to the orchard: A loaded `World_0_4` 0.5 s later and the last of the six (`World_0_2`, `World_1_4`) 1.84 s later, and dropped the pond's `World_2_1`, `World_3_1` and `HouseInterior` |
| **A client streaming for no one** (after) | on B, A's hobbit `streaming: {streams: false, zonesInside: 0}`, log `RemotePlayer Player: streams no areas`. B at the orchard held only the six orchard tiles while A's hobbit stood at the Ivy Bush, and nothing changed on B when A warped to Old Noakes' Smial (where A loaded `World_4_2`, `World_4_3`) |
| Frame rate and CPU with both games (after) | A 49 fps (46-48 in the 2 s windows with loads), B 52 fps (47 in the window of its own warp); A 2.8-4.6 cores, B 2.4-3.3 |
| The test aid (final build) | `hostStreamsForRemoteHobbits: false`: Bot_1 at the pond and then at the orchard loaded nothing on A (38 s); `true`: Bot_2 loaded the pond's three scenes and then the six orchard tiles; both removed: unloaded within 0.63 s. The config read `true` again afterwards |
| Logs | no exception in either log on the after runs |
| Saves untouched | nothing written; `save_restore`: 17 files identical; `game_transport {restore: true}` put back `Transport = Steam` and `Spawn Test Bot = true`; the file differs from before only by the new `Host Streams For Remote Hobbits = true` entry |

### Problems seen

- **Memory with two games:** 0.1-0.6 GB free (6 MB at one moment in the before run). Windows trimmed A's working set from 5.9 to 3.7-4.2 GB, so memory per tile could only be read with A alone. The frame rate held (49 fps on A).
- **Both games passed out at midnight during the first real-B run** (the clocks run separately until G-10, about a minute a game hour): both hobbits were put to bed at home seconds after B's warp, which made that run's scene lists hard to read. Only its first second (four tiles loaded on A) is used above. The later starts paused both clocks.

### Not exercised

- The bark and quest-sign patches: compiled; nothing in the harness shows which barks are registered.
- The fallback cases of `14-authority-and-areas.md`: a paused host, a scene loaded by a client's camera or for a cutscene.
- GPU time; whether 52 fps is a frame cap.
- A remote hobbit switched off and on again (`RemoteHobbitStreaming.OnDisable` without destruction).
- The Steam transport.

## 2026-11-19 — a moving test bot (H-02), Photon, one instance

Backlog H-02: `multiplayer_bot_move` makes a test bot send G-05's movement packets along a path, so a moving remote hobbit can be checked with one game. Instance A only, through the harness (`mod_call` and straight HTTP calls to A's `/mods/multiplayer/*`). Positions were sampled by a script (in the session's scratchpad, not in the repo) that read A's `POST /mods/multiplayer/status` twice a second: the bot's own `bots[].movement.position` and its hobbit on A, `remoteHobbits[].position`. Screenshots were taken through `GET /screenshot` when `multiplayer_test_remote_hobbit` put the hobbit on A's screen.

**Setup:** Multiplayer 0.1.0 (this task's build), TOTS_Control and ModdingTools as installed. Photon region USA, East (ping about 210 ms). Saves backed up first (`20261119-044836-before-h02`). A was started four times: the first build (whose heights came from the navigation mesh nearest the path), two builds that changed only how the bot finds the ground (below), and the build that was committed (a refusal message moved). Packets and paths were the same on all four.

**What was done:** `game_transport {transport: Photon, bot: false}`, `game_quickstart` on A (Continue hosted `E9E4B322`), `multiplayer_bot_spawn`. Then `multiplayer_bot_move` with: `{circle: {radius: 10}}` (walked from the bot's spawn at the pond onto the circle round A), `{circle: {radius: 10}, warp: true}`, `{stop: true}`, `{warp: {x: 30, z: 13}}`, `{points: [Day Dreamer's Orchard], speed: 40}`, a looping relative square, `{circle: {radius: 10, laps: 0.25}}`, eight wrong calls, and `multiplayer_bot_remove` while it walked. For the screenshots A was warped to the Great East Road (`player_warp`), and the bot circled A there. Then `save_discard_new`, `game_quit`, `save_restore`, `game_transport {restore: true}`.

### Seen working

| What | Evidence |
|---|---|
| **A bot walking a 10 m circle round A's hobbit, its hobbit on A moving** | 44 samples over 22 s: the hobbit on A 10.0 m from A in every sample on the circle (43; the first was before the first packet), going round once in 20.8 s (3 m/s); the shown spot 1.14 m behind the bot's own (median; 0.38 s at 3 m/s, G-05's trail), more only where it climbed (max 2.6 m, the height counted) |
| Send rate | the bot sent 10.0 packets a second while walking (214 in 21.4 s), A applied 214; once a second standing (after `stop`, and after the quarter lap) |
| **Screenshots on A with the bot's hobbit** | `h02_bot_circle_on_A.png` in the session notes folder, from `bot_circle_1.jpg` (t = 15.3 s, the hobbit on the grass right of the road, 11 m away) and `bot_circle_2.jpg` (3.6 s later, its red head behind a planter by the stone wall, where the first shot has no one). The hobbit has the prefab's default look: red hair, brown dress |
| Walking onto the circle first | from the pond, 49 m away: straight to the nearest point of the circle (39 m in 13 s), then round |
| **A far point, straight there** | `points: [(-141.75, 10.4, 35.6)], speed: 40`: 172 m from the road in about 4.3 s, the hobbit on A 15 m behind at 40 m/s and 0.0 m off once it stood. A then had `World_0_2` to `World_0_4` and `World_1_2` to `World_1_4` loaded, as with B in G-05 (G-06) |
| **A warp** | `warp: {x: 30, z: 13}` from 19 m away: shown there within 0.5 s, `motion.warps` up by one, nothing in between |
| `stop`, `laps` | standing where it stopped (0.0 m off on A a second later); the quarter lap ended standing 10.0 m from A |
| A looping path, `relative` | a 8 m square round A, corners in order, facing each leg (`rotationY` 180, 270, 0, 90), round again |
| Wrong calls refused | 400 for no movement, two at once, `warp: true` alone, speed 500, a point without z, radius 0.1, a loop of one point; 409 for an unknown bot name |
| Removal while walking | `multiplayer_bot_remove`: the bot left, its hobbit went (`remoteHobbits` empty), A's `receivedByOwner` `{Bot_1: 4979}` |
| Logs | no exception from the mod; one `Control tool: Bot_1 …` line per move |
| Saves untouched | nothing written; `save_restore`: 17 files identical; the transport config restored byte-identical |

### Problems seen

- **Heights.** The bot walks straight, through walls and over drops. On the first build its height came from the navigation mesh nearest the path, which under the Ivy Bush's pergola bed is a level 3 m below the square (y 0.52): the hobbit went under the ground there and could not be seen. Taking the height from the colliders under the bot first (a short ray from 1.5 m above its last height) fixed that; it now climbs onto whatever it crosses (up to 8.2 m, on something by the inn).
- **Framing a screenshot was most of the run.** A's camera is close; on the Ivy Bush square the circle runs through the inn, the pergola and a hill, so the hobbit was hidden in every shot there. On the road it was seen. `multiplayer_test_remote_hobbit` (`mainCamera.viewport`, `renderers.visible`) found the moments it was on screen.
- The remote hobbit still stands in G-05's tilted pose while it moves (no animation, G-07).

### Not exercised

- A bot as the host (bots only join), or moving a bot on a client (the bot's packets would go to that room's host and be relayed; the bot runs where it was spawned).
- Several bots moving at once.

## 2026-11-19 — remote hobbit movement (G-05), Photon, one machine

Backlog G-05: each player's hobbit moved on the other's screen. Two instances through the harness (`TESTING.md`). Timings come from a sampling script (in the session's scratchpad, not in the repo) that read B's `GET /player` and A's `POST /mods/multiplayer/status` (`remoteHobbits`) as fast as both answered (about 19 ms a call) on one clock while one game walked, and then found, for each sample of the watcher, how long ago the mover had been at the spot shown (the trail).

**Setup:** Multiplayer 0.1.0 (this task's build), TOTS_Control and ModdingTools as installed. Photon region USA, East: `ping` about 210 ms for both players. Both games at 59 fps. Saves backed up first (`20261119-041116-before-g05`). Both games were started four times: on the first build, on two builds with more diagnostics (below), and on the build that was committed. The movement code was the same on all four; the numbers here are from the last start and match the first within 0.01 s.

**What was done:** `game_transport {transport: Photon, bot: false}`, `game_quickstart` on A (hosts), `game_launch {instance: 2}`, `game_quickstart {join_multiplayer: true}` on B. Then: a `player_warp` of B from the pond to the Ivy Bush square; B walking 42.6 m (`POST /player/walk` to (31, 5.5, 3)) with A watching; A walking 39.8 m to (34, 4.4, 13) with B watching; a test bot on A as a third player while B walked; B placed beside A and walked across A's view for screenshots; B warped to Day Dreamer's Orchard while A's scene list was read. Then `bot_remove`, `save_discard_new`, `game_quit` B and A, `save_restore`, `game_transport {restore: true}`.

### Seen working

| What | Evidence |
|---|---|
| **B walking, its hobbit on A trailing by under 0.5 s and ending on B** | 711 samples while B moved (3.0 m/s over 42.6 m): trail median 0.375 s, 90th percentile 0.38 s, max 0.40 s; distance between B and its hobbit on A while walking median 1.13 m (0.375 s at 3 m/s). After the walk both at (30.575, 5.51, 2.741): 0.0 m apart. The shown spot always lay on B's own track (worst 0.11 m off it) |
| **A walking, its hobbit on B the same** | 661 samples (3.0 m/s over 39.8 m): trail median 0.375 s, max 0.395 s; ended 0.0 m apart at (33.91, 4.656, 12.55) |
| **A warp moving the hobbit at once** | B jumped 56 m; A showed it at the new spot 0.26 s later (0.30 and 0.24 s on earlier starts), and none of A's samples in between was anywhere but the old or new spot. A's `motion.warps` went up by one |
| Playback | while either walked, the watcher's `extrapolating` was false in every sample (it carried the hobbit past the newest packet in none); median 0.09 s of packets buffered beyond the moment shown |
| Send rate | 9.9 packets a second while walking (136 in 13.7 s), 1.0 a second standing still, then 10 a second again within a frame of starting |
| **The host relaying** | with `Bot_1` (a test bot in A's process) as a third player and B walking: A `movement.relayed` 62, the bot's `hobbitMovesReceived` `{Player2: 58, Player: 8}`, so the relayed packets arrived attributed to B (the transports honour the original sender only on packets from the host). The bot joined with its own `SimulatedHobbitMovementService` part of the snapshot: `Synced with the host, 0.986 s after joining` |
| A joiner dropping movement while it loads | B `movement.droppedWhileJoining` 16 (not parked); A's hobbit on B placed by the first packet after B's world loaded |
| **Screenshots on A with B's hobbit** | `C:\Users\james\AppData\Local\Temp\tots-screenshots\tots-20261119-043626-313.jpg` (B beside A before walking), `tots-20261119-043633-462.jpg` (B on the route, passing below A), `tots-20261119-042716-361.jpg` (B 2 m to A's right, facing left as warped with `rotationY: 270`). B's hobbit has the player prefab's default look: red hair, brown dress (BUG-44, G-08) |
| Logs | movement adds no per-packet lines: 2 to 5 lines in each log mention it, all at joins. No exception from the mod in either log on the last start |
| Saves untouched | nothing written; `save_restore`: 17 files identical; the transport config restored byte-identical |

### Problems seen

- **B's hobbit looked invisible for most of an hour.** It was there all along: with the prefab's default look (red hair, a dress) it was taken for a villager. Found with the new `multiplayer_test_remote_hobbit`, whose `mainCamera.viewport` put B's hobbit exactly on that "villager". The tool stays as a test aid (G-07's component audit).
- **The remote hobbit stands in a tilted pose** (screenshot `043626`): no animation is sent yet (G-07).
- **A moving remote hobbit streams scenes on the host** (G-06): B's warp 165 m away made A load `World_0_2` to `World_1_4` (six tiles) within 8 s; they were still loaded 10 s later.
- B's log, on an earlier start, after several warps: a `NullReferenceException` in the game's `NavigationBird` (`NodeNavigationStatus.get_TurnDirection`), from the game's guidance bird on B's own hobbit. Not from remote hobbits; the warps are the harness's test aid.

### Not exercised

- The Steam layer's unreliable send (compiled only).
- Two real clients seeing each other through the host's relay (seen with a bot as the third player, which only counts what it receives).
- A lost packet: none was lost on one machine. The hobbit carries on at the last velocity for at most 0.2 s, and a stop is repeated for 0.5 s.
- Collisions between a local hobbit and a remote one, and NPCs walking into a remote hobbit (its `NavMeshAgent` is off).

## 2026-11-19 — room bookkeeping (G-04), Photon, one machine

Backlog G-04 (BUG-46, 51, 52, 53, and BUG-56): the room's player count, how a join fails, the connection state after a failed request, overlapping connects, and the weather system after a remote hobbit goes. Two instances through the harness (`TESTING.md`), driven with the agent's `tots` tools and, for timings, straight HTTP calls to B's `POST /mods/multiplayer/join` (the time is the whole HTTP round trip).

**Setup:** Multiplayer 0.1.0 (this task's build), TOTS_Control and ModdingTools as installed. Saves backed up first (`20261119-034825-before-g04`). A's config has ModdingTools' Auto Continue on; B's (`BepInEx_P2`) has it off.

**What was done:** `game_transport {transport: Photon, bot: false}`. `game_launch {instance: 2}` and, as soon as B's mod tools answered, `multiplayer_join {room: "G04-nobody-1", force: true}` while B's boot connect was still running; then three timed joins of `G04-nobody-2`. `game_quickstart` on A (Auto Continue hosted the latest save), `game_quickstart {join_multiplayer: true}` on B, `multiplayer_status` on both, `multiplayer_leave` on B from inside the world. Then `save_discard_new`, `game_quit` B and A, `save_restore`, `game_transport {restore: true}`. The whole run was done twice: the first build's shared connect threw (below), so it was fixed, redeployed and everything above repeated on the build that was committed.

### Seen working

| What | Evidence |
|---|---|
| **`room.playerCount` 2 on both with B joined** (BUG-51) | `multiplayer_status`: A `playerCount: 2`, players `Player`, `Player2`, `sync: Host`; B `playerCount: 2`, `sync: Synced`. After B left, A `playerCount: 1` |
| **A join of a room nobody hosts failing fast, once** (BUG-52) | three joins of `G04-nobody-2` on a connected B: HTTP 409 in 0.326, 0.325 and 0.306 s (0.341, 0.329, 0.354 s on the first build). B's log, for each join: one `Joining room: …`, `Failed to join room. Return code: 32758, Message: Game does not exist`, `Request failed (permanent, not retried)` |
| **The state back to `Connected` after the failed join** (BUG-53) | B: `State changed from JoiningRoom to Connected`; `multiplayer_status` `connection: {state: Connected, connected: true}`, `inRoom: false`, `joining: false` |
| **One Photon connect at boot on A with Auto Continue** (BUG-46) | A's log: one `Connecting with user ID …` / `Connecting to server.` (line 47), `Connected to Photon Master server.` (line 49), then `[AutoContinueSave] Boot menu reached …` (line 696), `Creating room : E9E4B322`, `Created room: E9E4B322`. The connect had finished long before the menu, so this run could not overlap on A |
| **A request during a running connect waiting for it** (BUG-46, forced on B) | B: `Connecting to server.`, `Multiplayer: joining room 'G04-nobody-1'`, `Not connected to server. Connecting first...`, `A connect is already running. Waiting for it instead of starting another.`, `Connected to Photon Master server.`, then `Joining room: G04-nobody-1` and the 32758 failure. One `Connecting to server.` in the log |
| **UniStorm kept off the remote hobbit** (BUG-56) | B, while the host's world loaded: `UniStorm followed 'Collider' of remote hobbit 'Player'. Moving it to 'Collider' of the local hobbit.` (the first build said `… remote hobbit 'Collider'. Moving it to the local hobbit 'Player(Clone)'`, which proved the cause). Then `multiplayer_leave` from inside B's world: `RemotePlayer Player: OnDestroy` and no `NullReferenceException` in the next 8 s (G-03's run: about 300). A, which removed B's hobbit: none either |
| The leave's states | B: `JoinedRoom` → `LeavingRoom` → `Connected` (the first build showed `Disconnected` for a moment while Photon went back to its master server; fixed) |
| No exceptions | neither log has an exception line, apart from BepInEx's `DemystifyExceptions` patcher being loaded |
| Saves untouched | `save_discard_new`: nothing written; `save_restore`: 17 files identical; the transport config restored byte-identical |

### Problems seen

- **The first build's shared connect threw:** `InvalidOperationException: Already continuation registered, can not await twice` when the join awaited the boot connect that `NetworkManager` was also awaiting. A preserved `UniTask` takes only one awaiter until it completes; the connect is now shared through a `UniTaskCompletionSource`, which takes several. Seen fixed on the second run (above).
- The first join on B, sent during its boot connect, took 5.78 s in all: the time is B's connect to Photon, which the join waited for.

### Not exercised

- The Steam layer's changes (failures marked permanent): compiled only.
- A join refused as full or closed, a rejoin as an inactive player, a create that loses a race for its name: each is one more step in `PhotonService.JoinRoom`, never sent here.
- The overlap at boot with Auto Continue on A: Photon was always connected before the main menu.
- Automatic recovery after a dropped connection with the new shared connect.

## 2026-11-19 — chunked, compressed world transfer (G-03), Photon, one machine

Backlog G-03: the host packs every service's part of the join snapshot into one block, deflates it and sends it in pieces of up to 16 KB; the joiner applies nothing until every piece is in and the whole matches the announced length and SHA-256. Two instances through the harness (`TESTING.md`), driven with the agent's `tots` tools; the new `multiplayer_test_snapshot_fault` tool was reached with `mod_call`.

**Setup:** Multiplayer 0.1.0 (this task's build), TOTS_Control and ModdingTools as installed. Saves backed up first (`20261119-032947-before-g03`). A hosted the largest save on the machine, "Elgantine Greenhand 08th Summer 1390, 09_30 AM" (569,749 bytes on disk).

**What was done:** `game_transport {transport: Photon, bot: false}`; `game_launch {instance: 1}` (Auto Continue loaded and hosted the latest save), then `save_load {name: "Elgantine Greenhand…", host: true}`; `game_launch {instance: 2}` and `game_quickstart {join_multiplayer: true}` on B. Then B quit and restarted to its main menu; A `multiplayer_test_snapshot_fault {mode: "drop"}`, B `multiplayer_join`; A `{mode: "delay", delaySeconds: 30}`, B `multiplayer_join`; then B `game_quickstart {join_multiplayer: true}` with no fault. Last, B `multiplayer_leave`, A `multiplayer_chat {send: "g03", count: 40, interval: 0.25}` and B `multiplayer_join {force: true}` from inside its world. Then `save_discard_new`, `game_quit` B and A, `save_restore`, `game_transport {restore: true}`.

### Seen working

| What | Evidence |
|---|---|
| **The host compressing the whole snapshot and sending it in pieces** | A: `Saved the world into 583716 bytes for the snapshot`; `Sending the snapshot to Player2 as transfer 1: 4 services, 583,764 bytes, deflated to 83,111 bytes (14%) in 18 ms; 6 piece(s) of up to 16 KB, one a frame; SHA-256 f19279bc1497b12f…`; six `Sending custom packet with code: SnapshotChunk to actor ID: 2`; `Sent the snapshot … 0.512 s after the request` |
| **B logging each piece with its progress** | `The host's snapshot is coming as transfer 1: 6 piece(s), 83,111 bytes deflated from 583,764, SHA-256 f19279bc1497b12f…; first piece 0.902 s after asking`, then `Snapshot piece 1/6: 16,384 of 83,111 bytes (19%)` … `Snapshot piece 6/6: 83,111 of 83,111 bytes (100%)` |
| **The same byte counts and hash on B as on A** | `Received the whole snapshot in 0.244 s: 6 piece(s), 83,111 bytes, 583,764 bytes unpacked, SHA-256 f19279bc1497b12f… matches; 4 service(s)`; `[SaveGameManagerService] Received a world of 583716 bytes (save version 5) from the host` (A: `583716`) |
| **B loading the world** | `Every service has the host's snapshot, 1.172 s after asking` (the uncompressed 485 KB snapshot took 4.3-4.6 s in G-02's run); `The world sent by the host has finished loading`; `Synced with the host, 18.471 s after joining`; B in the world on A's day (`08th Summer 1390`), able to move. `multiplayer_status` `sync.transfer`: 6/6 pieces, 83,111 of 83,111 bytes, 583,764 raw, 100 % |
| The world applied last | B: `HostPacketService`, `MessagingPacketService`, `SyncPacketService` each `Applied the host's snapshot`, then `SaveGameManagerService` |
| **A lost piece failing the join cleanly** | A: `TEST: not sending piece 4 of 6 of transfer 2`. B: piece 3/6 at 59 %, then `The join failed: the host's snapshot did not arrive whole: piece 4 of 6 never arrived (piece 5 came after piece 3). Leaving the room.`; `Ignoring piece 6 of 6 of snapshot transfer 2: not waiting for a snapshot (Failed)`; `Multiplayer: left the room before the host's world arrived. No world is loading.` No `SaveGameManagerService` line on B: nothing was loaded. Status: `phase: Failed` with the reason, `world: FrontEnd`, `joining: false`, `inRoom: false` |
| **A late piece failing the join cleanly** | A held piece 4 of 6 for 30 s. B: `The join failed: piece 4 of 6 of the host's snapshot did not come within 15 s (49,152 of 83,122 bytes in). Leaving the room.`; B stayed at the main menu (`game_wait {until: loading}` timed out after 40 s). A after its 30 s: `Not sending (the rest of) the snapshot to Player2: they have left.` |
| The fault switch clearing itself after one snapshot | the join after the delayed one, with no new switch, got every piece |
| **Joining again after a failed join** | B pressed Multiplayer at the main menu: transfer 4, 6 pieces, `Every service has the host's snapshot, 0.828 s after asking`, `Synced with the host, 15.882 s after joining` |
| The join handshake's replay still right | rejoin from inside B's world with A sending 40 messages across it: transfer 5 complete in 0.249 s; `Synced … 17.157 s after joining. Replayed 22 parked packet(s) …; skipped 2 the snapshot already had`; B's history `g03 1` … `g03 40`, all 40 in order |
| Saves untouched | `save_discard_new`: nothing written; `save_restore`: 17 files verified (`UserPrefs.dat` put back); the transport config restored byte-identical |

### Problems seen

- **BUG-56 (new):** on B, after `multiplayer_leave` from inside the world, the game's weather system (`UniStorm.UniStormSystem.UpdateColors`) threw a `NullReferenceException` every frame (about 300) until the rejoin reloaded the world, starting right after the host's hobbit was destroyed. Not from this task's code.
- A's log: `NavigationBird.Initialise` threw after the second save load of the session (BUG-50).
- `save_load {host: true}` sent before A's main menu was up answered 500 (`NullReferenceException` in TOTS_Control's `Saves.Load`); it worked once the menu was up. Harness only.

### Not exercised

- The Steam transport (its frames carry the pieces like any other packet; pieces are never split by its 256 KB rule).
- A snapshot that does not deflate (sent uncompressed), and a host running an older version (refused by name: `ServiceSync`).
- Two joiners at once, and a bot joining with this build.

## 2026-11-19 — join handshake: park, snapshot, replay (G-02), Photon, one machine

Backlog G-02 (BUG-43): a joiner asks for the snapshot as soon as it is in the room, parks every incoming packet, and after its world has loaded replays in arrival order those the snapshot does not contain. Two instances through the harness (`TESTING.md`), driven with the agent's `tots` tools; the new `multiplayer_chat` tool was reached with `mod_call`.

**Setup:** Multiplayer 0.1.0 (this task's build), TOTS_Control and ModdingTools as installed. Save "MrPlayer Tunnelly 04th Summer 1390, 09_30 AM", backed up first (`20261119-031506-g02-handshake`).

**What was done:** `game_transport {transport: Photon, bot: false}`; `game_quickstart` (A hosts); `game_launch {instance: 2}` and wait for B's main menu. Then, back to back: `multiplayer_chat {send: "A msg", count: 20, interval: 1}` on A and `multiplayer_join` on B. When B could move: `multiplayer_chat` on both, `send` from B and from A. Then B `multiplayer_leave`, A `multiplayer_chat {send: "A again", count: 10}` and B `multiplayer_join {force: true}` (from inside its world). Then `save_discard_new`, `game_quit` B and A, `save_restore`, `game_transport {restore: true}`.

### Seen working

| What | Evidence |
|---|---|
| **B asking for the snapshot as soon as it is in the room** (not after 5 s) | B: `Asking the host (Player) for the snapshot, 0.001 s after joining the room`; `multiplayer_status` `sync.requestAfterJoinSeconds: 0.001` (0.000 on the rejoin). BepInEx log lines carry no timestamps, so the delay is logged instead |
| The host taking the snapshot at once, every service in the save's write step | A: `Snapshot of MessagingPacketService: 53 bytes, actor 1 next #4`, `Snapshot of SaveGameManagerService: 484853 bytes`, then `Saved the world into 484844 bytes for the snapshot`, `Sent the snapshot (4 services, 484916 bytes) to Player2, 0.373 s after the request` (0.086 s on the rejoin) |
| **B parking from the join** | `Parked ChatMessage #3 from actor 1 until the sync is done (1 parked)`, before the snapshot arrived; #4 to #18 parked while the world loaded |
| The client keeping the snapshot's sequence table | `Applied the host's snapshot (actor 1 next #4). 1 packet(s) parked so far.`; `Every service has the host's snapshot, 4.612 s after asking; 1 packet(s) parked. Waiting for the world to load.` |
| **The replay after the world load, skipping what the snapshot had** | `Skipping ChatMessage #3 from the host: already applied (expected #4)`, then `Processing packet: ChatMessage` #4 to #18 in order; `Synced with the host, 16.479 s after joining. Replayed 15 parked packet(s) in arrival order; skipped 1 the snapshot already had.`; #19 and #20 handled on arrival |
| **All 20 messages on B, in order** | B's `multiplayer_chat`: `count: 20`, `A msg 1` … `A msg 20` in order, from `Player` (A's user ID); A's history the same |
| **Chat both ways afterwards** | `send: "hello from B"` on B and `"hello from A"` on A: both histories end `A msg 20`, `hello from A`, `hello from B` (B's goes through the host, so it lands after A's) |
| A rejoin from inside B's world losing nothing | after `leave` and `join {force: true}`: snapshot `actor 1 next #25` (A had sent `A again 1`-`2`), `A again 3`-`10` parked as #25-#32 and replayed (`replayed: 8`); B's history 32 messages, all in order, including `hello from B` from the snapshot |
| The game's own load-complete event ending the wait, also for an in-world reload | `The world sent by the host has finished loading.` on both joins |
| Saves untouched | `save_discard_new`: nothing written (the snapshot save goes to memory only); `save_restore`: 17/17 identical; the transport config restored byte-identical |

### Problems seen

- None from the mod: no exception and no error line from it in either log.

### Not exercised

- `Sender`- and `None`-sequenced packets during a join: no such packet is registered yet. G-05 (movement, `None`) is the first.
- A failed handshake (a refused world, a host that never answers): the client now leaves the room, unseen.
- A second joiner arriving while a first is still loading, and a bot joining with this build.
- The Steam transport.

## 2026-11-19 — stable player identity (G-01), Photon, one machine

Backlog G-01 (BUG-42): each install connects to Photon with its own `Multiplayer` / `Player Id`. Two instances through the harness (`TESTING.md`); the duplicate-ID case and B's relaunch were driven over stdio with a build of the new bridge, everything else with the agent's own `tots` tools and TOTS_Control's HTTP routes.

**Setup:** Multiplayer 0.1.0 (this task's build), TOTS_Control and ModdingTools as installed. Save "MrPlayer Tunnelly 04th Summer 1390, 09_30 AM", backed up first (`20261119-024620-before-g01`). Neither config had a `Player Id` before the run. `BepInEx_P2` was left from H-01.

**What was done:** `game_transport {transport: Photon, bot: false}`; `game_quickstart` (A). A's `Player Id` written into B's config by hand (what a fresh `BepInEx_P2` copied from A would carry); B launched with the old bridge and joined. B quit; B launched with the new bridge, then `game_quickstart {join_multiplayer: true}`. B `leave` and `join {force: true}`. Both quit; `PhotonService` fixed (below), deployed; both started again; the checks repeated: B joins, B leaves and joins again, B leaves, A `leave` then `host`, B joins. A `bot_spawn` and `bot_remove` on A. Then `save_discard_new`, `game_quit` B and A, `save_restore`, `game_transport {restore: true}`.

### Seen working

| What | Evidence |
|---|---|
| A generating its ID on first start and connecting with it | config `Player Id = b6d756d4166c47a7bdb0335e4dc8fa69`; log `Connecting with user ID b6d756d4…`; `multiplayer_status` `localPlayer.userId` = `config.playerId` |
| **Photon refusing a second actor with the same user ID**, and the new error | B (A's ID) failed to join three times: `Return code: 32746, Message: Join failed: UserId 'b6d756d4…' already joined the specified game`, each followed by `Someone in this room already uses the user ID b6d756d4…. Either two installs share a Multiplayer / Player Id …` |
| **The bridge emptying a copied ID** | `game_launch {instance: 2}` (new bridge): `Player Id was instance 1's (b6d756d4…): emptied, the mod makes a new one at start`; B then generated `a500b49bf9704eb4a89d6a21be19a812` |
| **A hosts, B joins: the configured IDs on both** | both `multiplayer_status`: A `b6d756d4…` actor 1, B `a500b49b…` actor 2, each `localPlayer.userId` equal to its `config.playerId`; each lists the other under the same IDs, and each has a remote hobbit under the other's ID |
| The IDs surviving a restart of both games | the same two IDs after the redeploy |
| **B leaves and joins again: same ID** | B `a500b49b…` as actor 3; A lists `Player2 a500b49b… 3`; B received the world again (`received a world of 484844 bytes`) and `joining` went false within 10 s; no `unknown actor` lines |
| **A leaves and hosts again: same ID** | A after `leave`: `Connected`, `b6d756d4…`; after `host`: `JoinedRoom`, `b6d756d4…` actor 1. B joined the new room as actor 2 with `a500b49b…`; unique IDs 1 and 2 (`Setting unique ID 1 for player Player`, `2 for player Player2`) |
| A bot's derived ID | `Bot_1` as `b6d756d4…-bot1`, actor 3, in the room with both players, listed on A and B, with a hobbit on both; `bot_remove` took it out |
| Saves untouched | `save_discard_new`: nothing written; `save_restore`: 17/17 identical |

### Problems seen

- **The first rejoin never loaded the host's world:** A logged `Ignoring custom event with code: RequestSyncServices from unknown actor 3` and B stayed `joining: true`. With stable user IDs, `PhotonService.GetOrCreatePhotonPlayer` found B's record from its first stay (actor 2) and reused it without pointing it at B's new Photon player. Fixed in this task (`02-transport-layer.md`) and seen working after the redeploy (above). Two related spots were fixed with it, not seen failing: the user ID to unique ID map outlived `OnLeftRoom`, and a reused `UID` property did not advance the next unique ID.
- Right after the rejoin's world load, B listed no remote hobbit for A for a few seconds; it was there at the next look (the save system recreates it after the load).
- B's duplicate join was tried three times (BUG-52); `room.playerCount` was 1 on A with two players (BUG-51).
- A's config gained its `Player Id` entry, so `game_transport {restore: true}` reported the file as different from before the run; `Transport = Steam` and `Spawn Test Bot = true` are back. The hand edit of B's config also left it with mixed line endings for one launch, which made the old bridge report B's entries as `unset`; BepInEx rewrote the file cleanly at start.

### Not exercised

- The Steam transport (its user ID is the Steam ID; nothing changed there).
- A `BepInEx_P2` created from nothing (the copied ID was written into B's existing config instead).
- Per-player save data with stable IDs: no save was written, and an absent player's record is still dropped (BUG-55, G-21).
- A killed process rejoining while Photon still has its old actor (it should fail with 32746 until Photon times the actor out; G-21).

## 2026-11-19 — the harness launches both copies (H-01), Photon, one machine

Backlog H-01: the TOTS_MCP bridge launching, tracking and quitting two copies of the game itself, the manual recipe of the run below turned into tools. Driven over stdio by a test driver running a build of the new bridge (the agent's own `tots` tools were the old bridge).

**Setup:** Multiplayer 0.1.0 (the build of commit 869926b), TOTS_Control and ModdingTools as installed. Save "MrPlayer Tunnelly 04th Summer 1390, 09_30 AM", backed up first (`20261119-023331-before-h01`). `BepInEx_P2` was left from the run below. No game running at the start.

**What was done:** `game_transport {transport: Photon, bot: false}`; `game_quickstart` (A); `game_launch {instance: 2}`; `game_quickstart {join_multiplayer: true}` (on B, the selected instance); `multiplayer_status` on B and `mod_call {tool: multiplayer_status, instance: 1}` on A; `game_status`; `read_log` on B and on A; in a new bridge process `game_select_instance {instance: 2}`, `read_log`, `game_quit`; then `save_discard_new`, `game_quit {instance: 1}`, `save_restore`, `save_backups {verify}`, `game_transport {restore: true}`.

### Seen working

| What | Evidence |
|---|---|
| Switching A to Photon for the run, and back | `Transport = Photon (was Steam)`, `Spawn Test Bot = false (was true)`; at the end `Restored ... Transport = Steam, Spawn Test Bot = true (the file is byte-identical to before the change)` |
| A started through Steam and hosting | `game_quickstart`: launched through Steam, Continue, player can move after 39 s; `multiplayer_status` on A: room `E9E4B322`, `localIsHost: true` |
| **`game_launch {instance: 2}`** refreshing B's config and starting B beside A | `config: Port = 8766, Auto Continue Save = false, Transport = Photon, Spawn Test Bot = false, Player Name = Player2, Room Name = E9E4B322`; `launched instance 2 with Steam's launch environment (pid 47780)`; control server up at 8766 after 2.2 s. The pid from the start was B's game process: the stub ran the game in place |
| **`game_quickstart {join_multiplayer: true}`** on B, through the Multiplayer button | `pressed Multiplayer`, in the world with the player able to move after 56 s; B's log: `[SyncPacketService] I joined the room. Requesting sync.`, `received a world of 484852 bytes (save version 5) from the host`, `[SaveGameManagerService] Service is now synced with the host.` |
| Each copy listing the other | B: `localIsHost: false`, players `Player` (host) and `Player2`, a remote hobbit `Player`; A: players `Player` and `Player2`, a remote hobbit `Player2` |
| Telling the processes apart | `game_status`: instance 1 pid 52608, instance 2 pid 47780, both servers up, instance 2 selected |
| **`read_log` per instance** | on B (selected): B's join lines above; with `instance: 1`: A's `Created and Joined room: E9E4B322`, `Player Player2 Joined` |
| **`game_quit` on B only** | `Instance 2 quit (pid 47780). Still running: instance 1 (port 8765, pid 52608).` in 6.2 s; A's `game_status` still `InWorld` |
| A dropping B's hobbit when B left | A's log: `Player Player2 left the room.`, `RemotePlayer Player2: OnDisable`, `OnDestroy` |
| `game_quit` on A with its exit code | `The game (instance 1) quit (pid 52608, exit code 0). No copy of the game is running now.` |
| Saves untouched | `save_discard_new`: nothing written since the backup; `save_restore`: already matches; verify: 17/17 identical |

### Problems seen

- **An exception on B as it quit:** `NullReferenceException` in `CharacterAnimator.get_RunUpdate` (from `ScriptsUpdater.Update`), right after `RemotePlayer Player: OnDestroy` (BUG-54). Once, at quit only.
- **BUG-48 seen in the game:** A logged `Player Player2 is now inactive.` then `Player status changed: Player2 status: Joined` and `Player Player2 Joined` just before B left.
- **`room.playerCount` was 1 on A** with two players again (BUG-51).
- **Both hobbits at the pond spawn on B** (its own and its copy of A's), as in the run below (G-05, G-21).
- The first `game_quit` reported no exit code for B (the bridge did not keep a process handle); fixed before A's quit, which reported `exit code 0`.

### Not exercised

- Creating `BepInEx_P2` from nothing in the game folder (it existed; junction creation and the config edits were checked against a scratch folder with `TOTS_PATH`).
- Starting A while B runs (the bridge then starts A with Steam's launch environment), `game_launch {arguments}`, a third instance, and `TOTS_CONTROL_PORT` in the launch environment (added after the run).
- The installed bridge in a new Claude session (it was rebuilt after the run and answered `tools/list` over stdio).

## 2026-11-19 — two game instances, a real client joins, Photon, one machine

The first time a second copy of the game ran beside the first, and the first real client join. Driven by an agent through TOTS_Control on both copies (ports 8765 and 8766) and the installed TOTS_MCP bridge (`game_api`, `game_select_instance`). How it is done is in `TESTING.md`.

**Setup:** Multiplayer 0.1.0 (the build of commit 869926b), TOTS_Control and ModdingTools 0.4.0 as installed. Instance A: the normal `BepInEx` folder, its `Transport` switched from `Steam` to `Photon` and `Spawn Test Bot` from `true` to `false` for the run (both put back afterwards, the config files byte-identical to before). Instance B: `BepInEx_P2` (junctions to `core`, `plugins`, `patchers`; its own `config`: port 8766, Auto Continue off, `Player Name = Player2`, Photon, no bot), started with Steam's launch environment and `--doorstop-target-assembly`. Save "MrPlayer Tunnelly 04th Summer 1390, 09_30 AM"; saves backed up first (`20261119-020609-before-two-instances`), nothing was written during the run, 17/17 identical afterwards.

**What was done:** A: `game_quickstart` (Continue hosted `E9E4B322`). B: three launch attempts (below), then main menu, `POST /mods/multiplayer/join {room: E9E4B322}`, wait until the player can move. B walked 9 m. Both quit.

### Seen working

| What | Evidence |
|---|---|
| A second copy of the game on one machine, with its own BepInEx folder, log and control server | B's `BepInEx_P2\LogOutput.log`; `Control server listening on http://127.0.0.1:8766/`; both copies' `/state` answered |
| Both copies on Photon at once, each with its own connection | `Connected to Photon Master server.` in both logs |
| **A real client joining a hosted room** (F-03's code path, through `multiplayer_join`) | `joined: E9E4B322`, `localIsHost: false`, actor 2, both players listed on both copies |
| The late-join sync with a real client, all four services | `Service is now synced with the host.` four times on B |
| **A client receiving and loading the host's world** (F-12) | A: `SaveGameManagerService saved the world into 484854 bytes`; B: `received a world of 484854 bytes (save version 5) from the host`, `Multiplayer loading world`, then in the world with the player able to move, about 30 s after the join |
| The save system on the client: the host's player data read, a hobbit for the host | B: `[NetworkPlayerSaveDataManagerDone] ReadSaveGame`, `Remote Hobbit created`; B's `remoteHobbits` lists `Player` |
| A hobbit for the client on the host | A: `Player Player2 doesn't have data yet. So creating it.`, `Hobbit initialized: Player2` |
| The same quest, HUD and world on the client as on the host | B's screenshot: "Finding Your Feet", the same scenes loaded on both (`World_2_1` to `World_3_3`, `HouseInterior`, the additive scenes) |
| No exceptions on the client from the join and load | B's log: warnings only (the game's own collider and node-group warnings) |

### Problems seen

- **The game's Steam DRM stub stops a plain second launch.** `TotS.exe` started directly (as the bridge does) hands the launch to Steam, which starts the game without its command line (A's parent was `steam.exe`, its command line just the exe) and refuses a second copy while one runs: the second attempt exited with code 53 after 0.3 s, before Unity wrote a log; the first had gone the same way. Starting it with Steam's launch environment variables works (`TESTING.md`). The bridge's `game_launch {arguments}` therefore never reaches the game.
- **The clocks are not shared.** Read within a second of each other after the join, A showed 12:54 PM and B 12:33 PM: B started from the time in the snapshot and both then ran on their own, 21 game minutes apart (backlog G-10).
- **Remote hobbits stand where they appeared.** B walked 9 m; A still had B's hobbit at the spawn point (-1.49, 4.49, -30.62). Expected: there is no movement sync (G-05).
- **Both local hobbits started at the same spot.** B's own hobbit and its copy of A's hobbit both appeared at the spawn point by the pond, while A's real hobbit stood at the Ivy Bush. Where a joiner's and the remote hobbits' first positions come from is part of G-05 and G-21.
- **`room.playerCount` was 1 on A** with two players (BUG-51); 2 on B, which joined after both were there.
- **Harness:** `game_quit` on B said the game was still running after 20 s although B had quit (it counts every `TotS.exe`; A was still up). `read_log` only reads A's log.
- **Memory:** A used 5.1 GB, B 4.3 GB; 1.3 GB of 32 GB was left free with the user's other programs open.

### Not exercised

- The Multiplayer button itself (the join tool calls the same `JoinRoom`).
- Chat, a second join, leaving with the world loaded on the client, the client quitting to the main menu.
- Anything done by one player reaching the other: no world events are synced yet.
- The Steam transport (both copies are the same Steam user).

## 2026-11-19 — control tools, host and bots, Photon, one machine

The first run of the control tools (`systems/13-control-tools.md`), driven by an agent through TOTS_Control and a scratch build of the TOTS_MCP bridge over stdio.

**Setup:** Multiplayer 0.1.0 (this date's build), `Transport` switched from `Steam` to `Photon` for the run and back afterwards, `Spawn Test Bot = true` (already set), ModdingTools with Auto Continue Save on, TOTS_Control with mod tools. Save "MrPlayer Tunnelly 04th Summer 1390, 09_30 AM". Two game starts; the saves were backed up first and are byte-identical afterwards (17/17).

**What was done:** the game started, ModdingTools pressed Continue, the mod hosted `E9E4B322` and the config's bot `Bot_1` joined. Then, through the tools: remove `Bot_1`; leave; try to join in the world; host `MCPT1119A`; rename the player; spawn a bot; read the status; try bad arguments; leave with the bot still in the room; remove the bot. After the fix below, a second start: leave with `Bot_1` in the room, remove it; force a join of a room that does not exist.

### Seen working

| What | Evidence |
|---|---|
| TOTS_Control finding and registering the tools | `Mod tools: Multiplayer 0.1.0 added 7 under /mods/multiplayer/: status, host, join, leave, configure, bot_spawn, bot_remove` |
| `multiplayer_status`, and TOTS_Control's `/state` using it | room, host flag, both players with user and actor ids, `bot: true` on the bot, the bot's state, its hobbit's position; `game_status` showed the same with `source: multiplayer_status` |
| Removing a bot while in the room, and its hobbit going (F-14 removal) | `removed: [Bot_1]` in 0.3 s; the next status had no remote hobbit |
| Leaving a room with the world loaded | `left: E9E4B322`, state `Connected` |
| Hosting a room from inside a world (`multiplayer_host`) | `hosted: MCPT1119A`, `localIsHost: true` |
| Sending a new player name to the room | `multiplayer_configure {playerName: AgentHost}`: the player list showed `AgentHost` |
| Spawning a bot into the hosted room | `bot: Bot_2, joined: true` in 3 s; 5 s later its hobbit was in the world |
| Refusals | join while in the world: 409; host while in a room: 409; `maxPlayers: 999`: 400; GET on a tool that changes things: 405 |
| The other players' hobbits going when we leave (after the fix below) | `left: E9E4B322` with `Bot_1` still in the room: `remoteHobbits: []` in the same answer |
| A join of a room nobody hosts failing cleanly (the Multiplayer button's code path) | 409 `couldn't join room 'NOSUCHROOM-7f3a91c2e8': 32758: ... Game does not exist` |

### Problems seen

- **Leaving the room left the remote hobbits in the world.** The first leave with `Bot_2` in the room kept its hobbit after the leave and after the bot was removed: nothing re-checked the hobbits when the room was left. Fixed the same day (`NetworkPlayerSaveDataManager` listens for the room being left) and seen working on the second start.
- **`room.playerCount` stayed 1 with two players in the room** (BUG-51).
- **A failed join tries three times and leaves the state at `JoiningRoom`** (BUG-52, BUG-53).
- **The local player's user ID changed** when it left `E9E4B322` and hosted `MCPT1119A` (`847da480…` to `e4bd4b89…`): BUG-42 within one session.

### Not exercised

- A join that succeeds, and the joiner loading the host's world: it needs a second client hosting (another machine, or a second game instance on Photon).
- The Steam transport.
- The mod with TOTS_Control absent. Nothing references it (`Multiplayer.dll`'s references were listed), so nothing changes there.

## 2026-11-15 — host and one bot, Photon, one machine

The first time the mod was run after the 41 review fixes and the Steam transport were written.

**Setup:** Multiplayer 0.1.0 (this date's build, `SteamServiceLayer.dll` deployed), `Multiplayer` / `Transport` = `Photon`, ModdingTools 0.4.0, a few JSON content mods, a save that had never been written by this mod.

**What was done:** start the game → load the save (bot off) → quit to the main menu → open Settings → Mods and turn on `Spawn Test Bot` → load the save again.

### Seen working

| What | Evidence |
|---|---|
| Deploy target, and the game loading all five DLLs | `Loading [Multiplayer 0.1.0]`, `Loaded TOTS Multiplayer!` |
| Connect to Photon at startup (F-01) | `Connected to Photon server successfully.` |
| Hosting a room when a save is loaded, twice in one session (F-02) | `Created room: E9E4B322`, then the world loaded |
| Leaving the room on quit to the main menu (F-04) | `Leaving room...` / `Left room successfully.` |
| The save system registering on world load, and the local player being made from the game's own data on a save without mod data | `ReadEmptySaveGame`, `Making the local player from the game's own save data`, `TotS.Player changed from  to Player(Clone)` |
| The settings in the Mods tab, with `Transport` as a dropdown | `Config entry: Transport (Multiplayer.Configs+TransportType)`, `Setting dropdown value for Transport to 0` |
| The bot: second Photon connection, join by room name (F-90) | `[Bot_1] [Bot] Joined room: E9E4B322` |
| Player list and unique ID for a joiner (F-06) | `Setting unique ID 1 for player Bot_1`, `Player status changed: Bot_1 status: Joined` |
| A hobbit spawned for a remote player (F-14) | `Remote Hobbit created: Player(Clone)`, `Hobbit initialized: Bot_1`; on screen next to the local hobbit, default look, standing still |
| The late-join sync handshake, all four services (F-09) | `RequestSyncServices` received by the host; `Service is now synced with the host.` four times on the bot |
| The host serialising the whole world and sending it (host half of F-12) | `SaveGameManagerService saved the world into 484882 bytes`; the `ServiceSync` carrying it arrived at the bot as one Photon event |
| The on-screen overlay (F-91) | visible, listing `Player` and `Bot_1` |

### Not exercised

- A real second client: the Multiplayer button, receiving and **loading** the host's world (the bot discards it by design), the joiner's own hobbit.
- The Steam transport. Nothing of it has run.
- Chat, kick, reconnect, playing offline when the network is unreachable.
- The remote hobbit being removed when its player leaves.
- A save written with the mod's data in it being read back.

### Problems seen

- **19 `NullReferenceException`s from the game's guide-bird code** (`TotS.Navigation.NavigationBird.Initialise` → `Animator.SetInteger`), all with the same stack. Recorded as BUG-50; the cause is not established.
- **The overlay covers the quest tracker** in the top-left corner. It is always on (`BACKLOG.md` 0.5).

### Numbers

- This save serialises to 484,882 bytes. That went through Photon as a single event here. It is just under Steam's 512 KB per-message limit, which the Steam layer does not depend on (it splits frames over 256 KB).
