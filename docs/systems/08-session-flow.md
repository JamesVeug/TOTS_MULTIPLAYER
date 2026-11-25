# Session flow and game hooks

**Status:** hosting on load and joining a named room from the main menu are wired, with failures and timeouts reported in the log; there is no in-game feedback. Seen in game (`TEST-RUNS.md`): hosting on load, twice in one session, and leaving the room on quit to the main menu. A join that fails (no such room), and a join that succeeds with the client then loading the host's world (a second game instance, `TESTING.md`), were seen through the `multiplayer_join` control tool on 2026-11-19; the Multiplayer button itself, and loading when no room can be made, are untested.

## Key files

- `TOTS_Multiplayer/Plugin.cs`
- `TOTS_Multiplayer/NetworkManager.cs`
- `TOTS_Multiplayer/Patches/FrontEndMainMenuPage_Patches.cs`
- `TOTS_Multiplayer/Patches/LorebookOptionsQuit_Patches.cs`
- `TOTS_Multiplayer/LorebookHostButton.cs` — the pause menu's Host Multiplayer (5.8), and `LorebookOptions_Patches` that adds it.
- `TOTS_Multiplayer/MultiplayerMenu.cs` — the main menu's multiplayer menu (5.9, part 1), opened by the Multiplayer button.
- `TOTS_Multiplayer/NewGameHosting.cs` — a new game's world hosted once the game's opening is over (1.12), and `SaveGameManager_NewGame_Patches` that arms it.
- `TOTS_Multiplayer/Patches/LoadingWorldGameState_Patches.cs`, `GameManager_Patches.cs` — logging only.

## How the game moves between menu and world (from the game source)

- `TotsSystemGameStates` owns four states: Legal, FrontEnd, InWorld, Quitting. `LoadWorld()` disables FrontEnd and enables InWorld; `LoadFrontEnd()` does the reverse.
- Entering InWorld starts the streaming world scene behind a loading screen (`LoadingWorldGameState`). Systems that implement `IWorldLoadingScreenHoldable` (for example `PlayerManager`, while the player is being moved) can hold the loading screen open. `LoadingWorldCompletedEvent` is raised when it finishes; `ExitInWorldGameEvent` when leaving.
- The three menu entry points all pair a save-manager call with `LoadWorld()`:
  - **New Game** — `SaveGameManager.NewGame(reloadWorld: true)` (the opening follows: the quest `IntroCutscene`'s cutscenes and the hobbit's making, Hosting a new game below)
  - **Continue** — `LoadGame(mostRecentFile, reloadWorld: true)`
  - **Load** — `LoadGameButton.OnButtonClicked` → `LoadGame(file, reloadWorld: true)`
- Game-wide events use `TotS.Events.GameEvents<T>` (`Listen` / `Ignore` / `Raise`), the model for this plugin's `NetworkEvents<T>`.

See `docs/reference/GAME-CODE-MAP.md` for more.

## Lifecycle

### Plugin start (`Plugin.Awake`)

1. Bind BepInEx config.
2. `Harmony.CreateAndPatchAll` on the whole assembly.
3. Build the `RealtimeManager` hierarchy in code (order matters; see `CLAUDE.md`).
4. Add `NetworkManager`, `LocalSimulatedPlayerManager`, `NetworkMetre`.
5. Subscribe to `TotS.PlayerManager.PlayerChanged` (logs a stack trace) and `LoadingWorldCompletedEvent`.

`NetworkManager.Start` then connects to Photon.

### Hosting

Both ways of loading a save are intercepted with Harmony prefixes:

- `FrontEndMainMenuPage.OnContinue`
- `LoadGameButton.OnButtonClicked`

Each prefix returns `false` the first time, tries `Connection.CreateRoom(Configs.Photon_RoomName)`, then re-runs the original load (a static `loading` flag lets the second call through). If the room is created the loader is its host.

Loading never depends on Photon. `HostRoomOrContinueOffline` waits at most 10 seconds for the room: if creation fails, the save loads offline with a warning in the log; if it is merely slow, the save loads and the attempt continues in the background, so the player becomes host whenever it succeeds. ModdingTools' `AutoContinueSave` option calls `OnContinue()` as soon as the main menu starts, so hosting can start before `NetworkManager`'s first connection has finished; the room creation then waits for that connect instead of starting a second one (`03-connection-and-rooms.md`; BUG-46, fixed 2026-11-19). With `Multiplayer` / `Active` set to `false` the prefixes pass straight through, no Multiplayer button is added and `NetworkManager` does not connect.

### Hosting a new game (BACKLOG 1.12)

A new game hosts its world too, but only once the game's opening is over (`NewGameHosting`, seen in game 2026-11-25). The game's opening is one player's: the intro cutscene, making the hobbit (`CharacterCustomisation`) and a second cutscene, about four minutes in all, every step a part of the quest `IntroCutscene` (`FFr_1544FD17`), with no moment in between where the player is free; it ends with the player free at the first tale, "A Warm Welcome" (the FTUE, `QuestManager.IsFTUEComplete`, still on: the clock hidden and held). A prefix on `SaveGameManager.NewGame` (`reloadWorld: true`, the save manager idle) arms it for every new game from the front end: the main menu's New Game, the multiplayer menu's **Host: New Game**, the game's own `_TEST_` deep link; not with multiplayer off or while in a room. Twice a second it then waits for the world, that quest complete and the player free (`SessionNotice.PlayerIsFree`) for 1 s (without the quest, another game build: free for 5 s), and hosts as the pause menu's Host Multiplayer does (`LorebookHostButton.HostHere`, next section): the room named in the config, and the player told "Your new world is now hosted. Other players can join it with the room name "…"." or why it could not be made. It gives up when the player leaves the world before the opening is over, when no world comes within 60 s, or when this game is in a room by then (Host Multiplayer pressed during the opening, a control tool's host). Until then the new world is offline: a player who tries to join finds no room, and the multiplayer menu's message for that says a new game's room opens once its opening is over. The status's `newGame` shows the phase (`Waiting`, `Hosting`, `Hosted`, `Failed`, `Cancelled`), the quest, how long the player has been free, the outcome and a log.

### Hosting from inside a world (BACKLOG 5.8)

The pause menu's options page (the Lorebook's Game Options tab, `LorebookOptions`) gets a **Host Multiplayer** button after Save Game (`LorebookHostButton`, added by a postfix on `LorebookOptions.OnEnable`): a copy of the page's Settings button with its option script taken off (its persistent events then call nothing) and its label replaced. It is shown only while this game can host (`LorebookHostButton.CanHost`: multiplayer on, in a world, in no room, not creating one, not joining, not reconnecting), looked at as the page opens and twice a second while it is open (on unscaled time: an offline pause stops time), so it comes up while the page is open when the host leaves. With explicit gamepad navigation on the page's buttons it is wired between Save Game and Exit to Menu while shown.

Pressing it closes the pause menu, as Resume does, and creates the room named in the config (`Connection.CreateRoom(Configs.Photon_RoomName, allowRetrying: false)`), as `multiplayer_host` does from inside a world: every service starts as the host's, and the item counter moves into slot 0 above every slot-0 ID in the world (`ItemIdRanges.OnHosting`, `09-world-sync-and-save-data.md` section 3). The player is told the outcome once free in the world (`SessionNotice.Tell`, the game's popup with OK): "You are hosting this world. Other players can join it with the room name "…"." or "Could not open this world to other players:" with the reason (Photon's 32766: a room of that name is open already, change the room name in the Mods settings; the service full; not connected; else the transport's message).

For whom: a player left alone by the host (4.3a, in the host's copy of the world) and one whose load went offline (the room could not be made at the load, or the network came back later). A host's copy of the world keeps the old host's record (G-21: its place and look), so the old host joining it stands where it left; its personal inventories are a new player's there, since a client keeps no mirror of the host's.

### The multiplayer menu (BACKLOG 5.9, parts 1 to 3)

The main menu's Multiplayer button opens `MultiplayerMenu` (it used to join the configured room at once). An overlay built in code over the main menu (a dark veil that takes the clicks, a paper panel with an ink outline, TextMesh Pro's default font, two columns): on the left **Your name**, **Room name** and **Password** fields (`TMP_InputField`; the password shown as asterisks, placeholder "None"), a note saying the transport and, on Photon, that everyone must use the same region (the region line at the bottom right), and that the password is optional (when hosting, joiners must type the same one; to join, type the host's), then **Join**, **List my room publicly when I host** (part 3), **Host: Continue**, **Host: Load Game** and a status line; on the right **Open rooms** (part 3); **Back** (or Escape, which first closes the region picker) at the bottom. Each button first saves the fields to the config entries the Mods tab edits (`Photon` / `Player Name`, sent to the server at once when connected, as `multiplayer_configure` does; `Photon` / `Room Name`; `Photon` / `Room Password`, part 2, which may be empty); an empty name or room name is refused with a message. Enter moves from the name to the room name to the password, and joins from the password.

- **Join** runs `FrontEndMainMenuPagePatches.JoinRoom` and shows what happens: "Joining…", "Joined. Waiting for the host's world…", "Loading the host's world…" (the menu closes as the front end goes). A failure stays on the screen in words and the player can change a field and try again: no such room (Photon 32758: check the name, that the host has a save loaded, the same region), full (32765), closed (32764), someone with the same player ID in the room (32746, 32750), not connected, or, after a join, the handshake's own reason when the room is left before the world comes (`SyncPacketService.FailReason`, `LastRefusal`: a different build refused by 4.9, the world not arriving). A refusal for the room's password (part 2, `06-network-services.md`, The room password) has its own words, "The room "…" needs a password. Type the host's password and press Join." or "Wrong password for "…". Check it with the host and try again.", and puts the cursor in the password field with its text selected.
- **Host: New Game** (1.12) runs the game's own `FrontEndMainMenuPage.OnNewGame`, hosted once the opening is over (Hosting a new game, above); **Host: Continue** runs the game's own `FrontEndMainMenuPage.OnContinue` (disabled with no save), and **Host: Load Game** the game's Load Game button (its page; loading a save there hosts), both hosting under the room name as before (Hosting, above). The three sit in a row.

- **Open rooms** (part 3): the public rooms of this game's region (on Steam, from everywhere), kept while the menu is open and the game is in no room (`RoomListings.Browser`, the layer's `IRoomBrowser`; the menu starts it again every 3 s while it is not running, and stops it when it closes by Back or Escape; it leaves it to a room about to be created by Host: Continue or Host: Load Game, since Photon leaves its lobby as a room is entered and leaving it at the same moment would race the create). Seven rows a page (Previous / Next with "Rooms 1-7 of 12" beyond that), the joinable first: the room's name with its host's name ("(host: …)") and, on the right, its players ("2/10"), ", password", "full", "closed", or "version …" for another build of the mod. Picking a row puts its name in Room name and joins, or, for a room with a password and an empty Password field, says so and puts the cursor there; a full, closed or other-version room is refused with a message. With no rooms the list says why: looking, none in this region (a room shows when its host has "List my room publicly" on), not connected, in a room, switched off, or no room list on this network.
- **List my room publicly when I host** flips `Photon` / `Public Room` (`[x]` / `[  ]`), for the rooms this game hosts from then on and the one it hosts now (`03-connection-and-rooms.md`, Public rooms).
- **Everyone goes to bed to end the day** (A-13) flips `Photon` / `Everyone Goes To Bed` the same way, for the worlds this game hosts: on, the day ends when every player is in bed; off, the host's bed ends it (`15-clock-and-weather.md`, The night). The host buttons sit below the two toggles.
- **Region** (Photon, part 3): "Region: USA, East (204 ms)" and **Change region**, which shows every region of the `Fixed Region` table in place of the list, two columns, by ping (fastest first; "no answer"; "not offered" for one the Photon app does not have, which cannot be picked), the current one marked and bold, with **Ping again** and **Cancel**. Opening it pings every region if it has not in the last 5 minutes ("Measuring each region's ping…", then "Pings measured just now."; about 5 s). Picking one saves it to `Fixed Region` and moves the connection there with no restart ("Moving to Australia…", then "Region: Australia. Everyone who plays together must use the same region."; `RegionSwitch`, `03-connection-and-rooms.md`, Regions); the list follows the new region.

A world hosted with a password says so when it is hosted from the pause menu (5.8: "…with the room name "…" and your room password."), and a public one that it is listed ("It is listed in the Multiplayer menu's list of open rooms."). Keyboard and mouse: a gamepad reaches the buttons but cannot type. The harness's `game_quickstart {join_multiplayer}` presses the menu's Join after Multiplayer (TOTS_MCP); `multiplayer_menu` opens it, fills its fields and presses its buttons.

### Joining

`FrontEndMainMenuPage.Awake` is prefixed to clone the Load button into a **Multiplayer** button. Clicking it calls `FrontEndMainMenuPagePatches.JoinRoom(Configs.Photon_RoomName)`, which the `multiplayer_join` control tool also calls with any room name (`13-control-tools.md`). It:

1. Joins the room named by the `Photon` / `Room Name` config entry (`Connection.JoinRoom`, never creating it). If nobody is hosting under that name the join fails and an error is logged.
2. Waits until the world sync kicks off a load: the join handshake reaches its world-loading phase (`SyncPacketService.Phase` `LoadingWorld` or `Synced`, which has its own time limit for the load from then on) or `SaveGameManager.Instance.m_CurrentOperation` is non-null (see `09-world-sync-and-save-data.md`), polled every 100 ms of real time. If no world has arrived after 120 seconds it logs an error and leaves the room. (BUG-69, fixed in A-05: the wait used to look at the save operation only, which a load from received bytes holds for a frame or two, so it could miss the load and leave the room 120 s after the join, in the middle of play.) This wait runs in the background: `JoinRoom` returns the join's result as soon as the room is joined. Presses while a join or the wait is in progress are ignored (`IsJoining`).

### World loaded

`Plugin.OnWorldLoaded` does nothing unless the `Debug` / `Spawn Test Bot` config entry is on and the Photon transport is active. Then, if the client is in a room and no bot exists yet, it creates one simulated player and has it join the current room (see `11-bots.md`).

### Quitting

`TotsGameStates.ExitGame` and `RestartGame` are prefixed to call `Connection.LeaveRoom()` if in a room.

The `multiplayer_host` and `multiplayer_leave` control tools host and leave a room with the world loaded (`13-control-tools.md`). Leaving takes the other players' hobbits down (`10-remote-players.md`).

## Known issues

- Going offline is only reported in the log; there is no in-game message (F-55). When Photon is unreachable, Continue and Load appear to do nothing for up to 10 seconds before the save loads.
- BUG-45 — `Multiplayer` / `Active` only switches off the network side. The save-data patches (`PlayerManager_Patches`, the extra save system) still run.
- A new game's room opens only once the game's opening is over (1.12): a friend who presses Join at once is told there is no such room and has to try again a few minutes later.
- A private room's name is its invitation: anyone who knows it (and uses the same region and Photon app) can join, unless it has a password (5.9 part 2). A public room is in every room list of its region (5.9 part 3). There is no friend invite. Two players hosting under the same name clash: the second one's room is refused and they play offline.
- The room list shows the mod's version only; another game build or other mods are found by the join's own check (4.9).
- By default every install still shares one Photon app and its concurrent-user allowance (`Photon` / `App Id` lets a group use its own).
- The client loads the received world the way the game's Load button does (`LoadGame(file, reloadWorld: true)` then `LoadWorld()`). That is right for a join from the main menu; a resync while already in a world has not been considered.
