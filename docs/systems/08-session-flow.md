# Session flow and game hooks

**Status:** since 1.12 (2026-11-25, seen in game) the main menu's own Continue, New Game and Load Game load offline, as unmodded, and hosting goes through the main menu's **Host Game** (below). Before that: hosting on load and joining a named room from the main menu are wired, with failures and timeouts reported in the log; there is no in-game feedback. Seen in game (`TEST-RUNS.md`): hosting on load, twice in one session, and leaving the room on quit to the main menu. A join that fails (no such room), and a join that succeeds with the client then loading the host's world (a second game instance, `TESTING.md`), were seen through the `multiplayer_join` control tool on 2026-11-19; the Multiplayer button itself, and loading when no room can be made, are untested.

## Key files

- `TOTS_Multiplayer/Plugin.cs`
- `TOTS_Multiplayer/NetworkManager.cs`
- `TOTS_Multiplayer/Patches/FrontEndMainMenuPage_Patches.cs`
- `TOTS_Multiplayer/Patches/LorebookOptionsQuit_Patches.cs`
- `TOTS_Multiplayer/LorebookHostButton.cs` — the pause menu's Host Multiplayer (5.8), and `LorebookOptions_Patches` that adds it.
- `TOTS_Multiplayer/MultiplayerMenu.cs` — the main menu's two menus: the Multiplayer button's (joining, 5.9; a placeholder, the user, 2026-11-25) and Host Game's (1.12), one class with a `Mode`.
- `TOTS_Multiplayer/NewGameHosting.cs` — Host Game's New Game, hosted once the game's opening is over (1.12).
- `TOTS_Multiplayer/HostLoadPageHint.cs` — the band on the Load Game page Host Game opens (1.12).
- `TOTS_Multiplayer/Patches/LoadingWorldGameState_Patches.cs`, `GameManager_Patches.cs` — logging only.

## How the game moves between menu and world (from the game source)

- `TotsSystemGameStates` owns four states: Legal, FrontEnd, InWorld, Quitting. `LoadWorld()` disables FrontEnd and enables InWorld; `LoadFrontEnd()` does the reverse.
- Entering InWorld starts the streaming world scene behind a loading screen (`LoadingWorldGameState`). Systems that implement `IWorldLoadingScreenHoldable` (for example `PlayerManager`, while the player is being moved) can hold the loading screen open. `LoadingWorldCompletedEvent` is raised when it finishes; `ExitInWorldGameEvent` when leaving.
- The three menu entry points all pair a save-manager call with `LoadWorld()`:
  - **New Game** — `SaveGameManager.NewGame(reloadWorld: true)`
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

### Hosting (BACKLOG 1.12: the Host Game menu)

The main menu stays as the game has it: its own **Continue**, **New Game** and **Load Game** load offline (and so does ModdingTools' `AutoContinueSave`, which calls `OnContinue()` as the main menu starts). The mod adds two buttons after Load Game, copies of it (`FrontEndMainMenuPage.Awake` prefix): **Host Game** and **Multiplayer** (joining, a placeholder for now, the user, 2026-11-25). Host Game opens the menu in its host mode (`MultiplayerMenu.Mode.Host`, The menus below), whose three buttons are the only way to host from the main menu (decided by the user, 2026-11-25):

- **Continue**: `FrontEndMainMenuPagePatches.HostNextContinue` marks the next Continue, then the game's `FrontEndMainMenuPage.OnContinue` runs; its prefix sees the mark and hosts (greyed out with no save).
- **Load Game**: `HostNextLoadPage` marks the next Load Game page, then the game's Load Game button opens it; a postfix on `FrontEndLoadGamePage.OnEnable` takes that page (the front end makes and destroys a page at each switch, so the mark belongs to this one page) and shows a band at the top (`HostLoadPageHint`: "Host Game: the save you pick is opened to other players as the room "…"."). The `LoadGameButton.OnButtonClicked` prefix hosts only a save picked on that page; Back to the main menu (whose `Awake` clears every mark) and the main menu's own Load Game page load offline.
- **New Game**: hosted once the game's opening is over (Hosting a new game, below).

Hosting a save (`HostThenLoad`): it tries `Connection.CreateRoom(Configs.Photon_RoomName)`, then runs the game's own load (a static `loading` flag lets the second call of the original through). Loading never depends on Photon: it waits at most 10 seconds for the room; if creation fails the save loads offline, and if it is merely slow the save loads and the attempt continues in the background, so the player becomes host whenever it succeeds. Once the world is loading and the creation has ended, the player is told how it went (`LorebookHostButton.TellOutcome`, shown once free in the world; a notice queued in the main menu would be dropped): "You are hosting this world. Other players can join it with the room name "…"." (and the password, and the listing, when they apply) or "Could not open this world to other players:" with the reason and "You are playing offline. Host Multiplayer in the pause menu's Game Options tries again." (decided by Claude, review: both told, as for 5.8). A room creation that starts before `NetworkManager`'s first connection has finished waits for that connect instead of starting a second one (`03-connection-and-rooms.md`; BUG-46). With `Multiplayer` / `Active` set to `false` no button is added, the prefixes pass straight through and `NetworkManager` does not connect.

### Hosting a new game (BACKLOG 1.12)

Host Game's **New Game** arms `NewGameHosting`, then runs the game's own `FrontEndMainMenuPage.OnNewGame`. The game's opening is the host's alone (the user, 2026-11-25): the intro cutscene, making the hobbit (`CharacterCustomisation`) and a second cutscene, about four minutes, every step a part of the quest `IntroCutscene` (`FFr_1544FD17`), with no moment in between where the player is free; it ends with the player free at the first tale, "A Warm Welcome" (the FTUE, `QuestManager.IsFTUEComplete`, still on: the clock hidden and held). Twice a second `NewGameHosting` waits for the world, that quest complete and the player free (`SessionNotice.PlayerIsFree`) for 1 s (without the quest, another game build: free for 5 s), then hosts as the pause menu's Host Multiplayer does (`LorebookHostButton.HostHere`, next section), the player told "Your new world is now hosted. Other players can join it with the room name "…"." or why not. It gives up when the player leaves the world before the opening is over, when no world comes within 60 s, or when this game is in a room by then (Host Multiplayer pressed during the opening, a control tool's host). Until then the new world is offline: a player who tries to join finds no room, and the join menu's message for that says a new game's room opens once its opening is over. The main menu's own New Game is not armed. The status's `newGame` shows the phase (`Waiting`, `Hosting`, `Hosted`, `Failed`, `Cancelled`), the quest, how long the player has been free, the outcome and a log.

### Hosting from inside a world (BACKLOG 5.8)

The pause menu's options page (the Lorebook's Game Options tab, `LorebookOptions`) gets a **Host Multiplayer** button after Save Game (`LorebookHostButton`, added by a postfix on `LorebookOptions.OnEnable`): a copy of the page's Settings button with its option script taken off (its persistent events then call nothing) and its label replaced. It is shown only while this game can host (`LorebookHostButton.CanHost`: multiplayer on, in a world, in no room, not creating one, not joining, not reconnecting), looked at as the page opens and twice a second while it is open (on unscaled time: an offline pause stops time), so it comes up while the page is open when the host leaves. With explicit gamepad navigation on the page's buttons it is wired between Save Game and Exit to Menu while shown.

Pressing it closes the pause menu, as Resume does, and creates the room named in the config (`Connection.CreateRoom(Configs.Photon_RoomName, allowRetrying: false)`), as `multiplayer_host` does from inside a world: every service starts as the host's, and the item counter moves into slot 0 above every slot-0 ID in the world (`ItemIdRanges.OnHosting`, `09-world-sync-and-save-data.md` section 3). The player is told the outcome once free in the world (`SessionNotice.Tell`, the game's popup with OK): "You are hosting this world. Other players can join it with the room name "…"." or "Could not open this world to other players:" with the reason (Photon's 32766: a room of that name is open already, change the room name in the Mods settings; the service full; not connected; else the transport's message).

For whom: a player left alone by the host (4.3a, in the host's copy of the world) and one whose load went offline (the room could not be made at the load, or the network came back later). A host's copy of the world keeps the old host's record (G-21: its place and look), so the old host joining it stands where it left; its personal inventories are a new player's there, since a client keeps no mirror of the host's.

### The Players panel (BACKLOG 5.3, 5.5)

While this game is in a room the pause menu's 5.8 button reads **Players** (`LorebookHostButton.Refresh`: `CanHost` gives Host Multiplayer, else `PlayersPanel.CanOpen`: multiplayer on, in a world, in a room) and opens `PlayersPanel` over the pause menu, which stays open beneath (in a room the game is not paused, G-10). The panel is built in code like the multiplayer menu (its paper, ink and builders, `MultiplayerMenu.Text` / `NewButton`), on a screen-space canvas at order 30000 with a veil that takes the clicks meant for the pause menu. While it is open the options page's buttons and the Lorebook's tabs are off (`LorebookOptions.ToggleButtonsEnabled`, `LorebookUIScreen.EnableDisableTabControls`, as the game does while one of its sections is open; prefixes on `OnTabLeft` / `OnTabRight`), its buttons have explicit navigation among themselves, and the pause menu's Back closes the panel first (a prefix on `LorebookOptions.OnBack`). It closes itself when the pause menu closes, the world goes or the room is left.

It shows, refreshed twice a second (texts set only on a change): the room's name and its player count of the maximum; for the host whether the others need the password and whether the room is listed, for a client who hosts it; a row per player (host first, then this player, then by name, up to 10), with the hobbit's name as its name tag shows it (`ChatWindow.SenderLabel`, A-17) and the player's name in the room, marks (host, you, away: dropped within the room's player TTL, leaving: removed and not gone yet, watching a cutscene: A-09's `CutsceneSync`, in bed: A-13's `ClockService.BedState`) and the ping (this game's own from the transport, `ILocalPing`; the others' published, 5.10).

For the host each other active player's row has **Remove**, which asks: Remove (the player's game leaves the room and carries on offline in its copy of the world; the game's popup tells it so once it is free: "The host has removed you from the room. You are now playing offline in a copy of their world."; it may join again), Remove and block (also refused at its next joins until the host's room ends), or Cancel (`06-network-services.md`, HostPacketService). The host's own row and a client's rows have no button. Seen working on 2026-11-26 (`TEST-RUNS.md`). `multiplayer_players` reads and drives it.

### The menus (BACKLOG 5.9, parts 1 to 3; Host Game 1.12)

`MultiplayerMenu` is one class for the main menu's two menus (`Mode`): the **Multiplayer** button's (joining; it used to join the configured room at once) and **Host Game**'s. An overlay built in code over the main menu (a dark veil that takes the clicks, a paper panel with an ink outline, TextMesh Pro's default font, two columns): on the left **Your name**, **Room name** and **Password** fields (`TMP_InputField`; the password shown as asterisks, placeholder "None") and a note saying the transport and, on Photon, that everyone must use the same region (the region line at the bottom right), and that the password is optional; **Back** (or Escape, which first closes the region picker) at the bottom. Each button first saves the fields to the config entries the Mods tab edits (`Photon` / `Player Name`, sent to the server at once when connected, as `multiplayer_configure` does; `Photon` / `Room Name`; `Photon` / `Room Password`, part 2, which may be empty); an empty name or room name is refused with a message. Enter moves from the name to the room name to the password.

- **The Multiplayer button (joining):** then **Join** and a status line on the left (Enter in the password field joins), **Open rooms** (part 3) on the right. Its note says that hosting is Host Game's.
- **Host Game:** then **List my room publicly when I host** and **Everyone goes to bed to end the day**, the three host buttons **New Game**, **Continue**, **Load Game** in a row (Hosting, above) and a status line on the left; on the right **Your room**: how the others join (the Multiplayer button, the room name, the password; the open rooms with the room listed), what each button does, and that the main menu's own buttons play offline, with the region line under it.

- **Join** runs `FrontEndMainMenuPagePatches.JoinRoom` and shows what happens: "Joining…", "Joined. Waiting for the host's world…", "Loading the host's world…" (the menu closes as the front end goes). A failure stays on the screen in words and the player can change a field and try again: no such room (Photon 32758: check the name, that the host is hosting (Host Game on their main menu), the same region; a new game's room opens once its opening is over), full (32765), closed (32764), someone with the same player ID in the room (32746, 32750), not connected, or, after a join, the handshake's own reason when the room is left before the world comes (`SyncPacketService.FailReason`, `LastRefusal`: a different build refused by 4.9, the world not arriving). A refusal for the room's password (part 2, `06-network-services.md`, The room password) has its own words, "The room "…" needs a password. Type the host's password and press Join." or "Wrong password for "…". Check it with the host and try again.", and puts the cursor in the password field with its text selected.

- **Open rooms** (part 3): the public rooms of this game's region (on Steam, from everywhere), kept while the menu is open and the game is in no room (`RoomListings.Browser`, the layer's `IRoomBrowser`; the menu starts it again every 3 s while it is not running, and stops it when it closes by Back or Escape; Host Game does not start it; it is left to a room about to be created, since Photon leaves its lobby as a room is entered and leaving it at the same moment would race the create). Seven rows a page (Previous / Next with "Rooms 1-7 of 12" beyond that), the joinable first: the room's name with its host's name ("(host: …)") and, on the right, its players ("2/10"), ", password", "full", "closed", or "version …" for another build of the mod. Picking a row puts its name in Room name and joins, or, for a room with a password and an empty Password field, says so and puts the cursor there; a full, closed or other-version room is refused with a message. With no rooms the list says why: looking, none in this region (a room shows when its host has "List my room publicly" on), not connected, in a room, switched off, or no room list on this network.
- **List my room publicly when I host** flips `Photon` / `Public Room` (`[x]` / `[  ]`), for the rooms this game hosts from then on and the one it hosts now (`03-connection-and-rooms.md`, Public rooms).
- **Everyone goes to bed to end the day** (A-13) flips `Photon` / `Everyone Goes To Bed` the same way, for the worlds this game hosts: on, the day ends when every player is in bed; off, the host's bed ends it (`15-clock-and-weather.md`, The night). The two toggles are Host Game's.
- **Region** (Photon, part 3): "Region: USA, East (204 ms)" and **Change region**, which shows every region of the `Fixed Region` table in place of the list, two columns, by ping (fastest first; "no answer"; "not offered" for one the Photon app does not have, which cannot be picked), the current one marked and bold, with **Ping again** and **Cancel**. Opening it pings every region if it has not in the last 5 minutes ("Measuring each region's ping…", then "Pings measured just now."; about 5 s). Picking one saves it to `Fixed Region` and moves the connection there with no restart ("Moving to Australia…", then "Region: Australia. Everyone who plays together must use the same region."; `RegionSwitch`, `03-connection-and-rooms.md`, Regions); the list follows the new region.

A world hosted with a password says so when it is hosted from the pause menu (5.8: "…with the room name "…" and your room password."), and a public one that it is listed ("It is listed in the Multiplayer menu's list of open rooms."). Keyboard and mouse: a gamepad reaches the buttons but cannot type. The harness's `game_quickstart {join_multiplayer}` presses the menu's Join after Multiplayer, its `game_quickstart` hosts after Continue with `multiplayer_host`, and its `save_load {host: true}` picks the save on Host Game's Load Game page (TOTS_MCP); `multiplayer_menu` opens either menu (`host: true` for Host Game), fills its fields and presses its buttons.

### Joining

The **Multiplayer** button (a copy of the Load button, Hosting above) opens the join menu, whose Join calls `FrontEndMainMenuPagePatches.JoinRoom(Configs.Photon_RoomName)`, which the `multiplayer_join` control tool also calls with any room name (`13-control-tools.md`). It:

1. Joins the room named by the `Photon` / `Room Name` config entry (`Connection.JoinRoom`, never creating it). If nobody is hosting under that name the join fails and an error is logged.
2. Waits until the world sync kicks off a load: the join handshake reaches its world-loading phase (`SyncPacketService.Phase` `LoadingWorld` or `Synced`, which has its own time limit for the load from then on) or `SaveGameManager.Instance.m_CurrentOperation` is non-null (see `09-world-sync-and-save-data.md`), polled every 100 ms of real time. If no world has arrived after 120 seconds it logs an error and leaves the room. (BUG-69, fixed in A-05: the wait used to look at the save operation only, which a load from received bytes holds for a frame or two, so it could miss the load and leave the room 120 s after the join, in the middle of play.) This wait runs in the background: `JoinRoom` returns the join's result as soon as the room is joined. Presses while a join or the wait is in progress are ignored (`IsJoining`).

### World loaded

`Plugin.OnWorldLoaded` does nothing unless the `Debug` / `Spawn Test Bot` config entry is on and the Photon transport is active. Then, if the client is in a room and no bot exists yet, it creates one simulated player and has it join the current room (see `11-bots.md`).

### Quitting

`TotsGameStates.ExitGame` and `RestartGame` are prefixed to call `Connection.LeaveRoom()` if in a room.

The `multiplayer_host` and `multiplayer_leave` control tools host and leave a room with the world loaded (`13-control-tools.md`). Leaving takes the other players' hobbits down (`10-remote-players.md`).

## Known issues

- When Photon is unreachable, Host Game's Continue and Load Game appear to do nothing for up to 10 seconds before the save loads (then the failure is told in the world).
- BUG-45 — `Multiplayer` / `Active` only switches off the network side. The save-data patches (`PlayerManager_Patches`, the extra save system) still run.
- A new game hosted with Host Game opens its room only once the game's opening is over (1.12): a friend who presses Join at once is told there is no such room and has to try again a few minutes later.
- A private room's name is its invitation: anyone who knows it (and uses the same region and Photon app) can join, unless it has a password (5.9 part 2). A public room is in every room list of its region (5.9 part 3). There is no friend invite. Two players hosting under the same name clash: the second one's room is refused and they play offline.
- The room list shows the mod's version only; another game build or other mods are found by the join's own check (4.9).
- By default every install still shares one Photon app and its concurrent-user allowance (`Photon` / `App Id` lets a group use its own).
- The client loads the received world the way the game's Load button does (`LoadGame(file, reloadWorld: true)` then `LoadWorld()`). That is right for a join from the main menu; a resync while already in a world has not been considered.
