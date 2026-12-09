# 21 — A headless server (BACKLOG 6.7, 6.9)

**State:** server mode done 2026-12-01 (6.9, seen in game: `TEST-RUNS.md`), on the 6.7 investigation of 2026-11-26 whose findings follow it. A copy of the game started with `-batchmode -nographics --multiplayer-server` loads a save, hosts it on its own and is nobody's player.

## Server mode (6.9)

**Starting one** (the command line; Steam's launch options for the game, or a script with Steam's launch environment, `TESTING.md`):

```
TotS.exe -batchmode -nographics --multiplayer-transport Direct --multiplayer-server
         [--multiplayer-save "<save name>"] [--multiplayer-owner <user ID>]
         [--multiplayer-admins <user ID>,<user ID>] [--multiplayer-save-minutes 10] [--multiplayer-server-fps 30]
```

| Part | What it does | Code |
|---|---|---|
| Start | Skips the studio screens; at the first main menu loads `--multiplayer-save` (the save's file name without .tots), else the latest, whatever ModdingTools' Auto Continue says (its Continue is redirected); hosts the configured room once in the world | `HeadlessServer.OnMainMenu`, `RedirectContinue`, `HostNow`; `HeadlessServer_Patches` |
| Nothing waits for input | Every `SessionNotice` goes to the log (`saves`... `headless.server.noticesLogged`); the night's summary page goes on after 1.5 s; tutorials never show | `SessionNotice.QueueInWorld`, `HeadlessServer_Patches` |
| Not a player | Its part of the join snapshot says it is a server; every client then makes no hobbit, name tag, map marker or Players-tab row for it, and leaves it out of story cutscenes' watchers, letters' recipients, the homes' visitors and the gift tool; it sends no movement or look | `ServerHost`, `SyncPacketService`, `NetworkPlayerSaveDataManager.IsInRoom` |
| The clock and the night | It keeps the room's clock even alone and never votes: the clock runs only while a client roams, so **it stops while nobody is in the room**. The day ends when every client is in bed (A-13's rule, whatever the setting) or at midnight; the night's count leaves it out | `ClockService` (`CurrentRole`, `SharedRule`, `HostCounted`) |
| The story's player | When a quest's starter is unknown or gone, the client with the lowest actor number acts (the same on every game; none: nobody does). A forced dialogue or reward placeholder whose player leaves is handed to that client (`QuestSync` entry `Part`), or waits for one. Who started each quest is saved by user ID in the mod's block | `QuestSync.UnknownActor`, `TakeOverLeftParts`, `PlayHandedPart`, `StartersForSave` |
| The owner's things | Before it first hosts a world, the state the world's own systems hold (backpack, coins, wardrobe, tools, recipes, fishing counters, mail, progress) goes into the record of the world's owner (`--multiplayer-owner`, else the user ID the save says wrote it: every game that is not a server writes its own); the server's own inventories and mailbox are emptied. Once per world (the save remembers it). A game that is not a server and loads such a world as its owner takes it back | `ServerRecords` |
| Saves | Every `--multiplayer-save-minutes` (default 10; 0: none), with G-20's collection from every client; refused while a night runs (it saves itself) | `HeadlessServer.SaveNow` |
| Admins | Chat commands from the user IDs `--multiplayer-admins` lists: `!status`, `!save`, `!remove <name>`, `!block <name>`, `!password <text>`, `!shutdown` (a save, then it leaves and closes), `!help`; answered in everyone's chat as "[Server] ..."; anyone else is refused | `ServerAdmin`, `MessagingPacketService` |
| Headless noise | Besides the spike's skips: the lightmaps' blend (`LightmapSeason.Update`, 13 errors a second) and the keyboard remap of on-screen prompts (`InputManager.RemapInternationalKeyboardKey`) | `HeadlessServer_Patches` |

`multiplayer_status` `headless.server` reports it (on a client, `hostIsServer`).

**Known limits:** the server's own hobbit stays where the save left it (unseen, it streams its tiles); a server on Steam needs a Steam account of its own (section 7); nothing restarts it after a crash (a script's job); gardening and decorating with a server not run (the same world actions as with any host).

## The 6.7 investigation (2026-11-26)

**The idea:** a copy of the game nobody plays (a spare PC, a rented machine) hosts the room, keeps the world and writes its saves, so players join and leave whenever they like. Today the host is always a player's game.

## Summary

- **It can be done; nothing found is architectural.** The game runs as a host with no window and no GPU device after three small skips, at 30 frames a second on about 1.5 CPU cores and 4.3 GB of memory, and everything a host does for its clients worked there in the spike: the join snapshot, villagers walking on the NavMesh, streaming, area claims, world actions, the clock and the save.
- **What stands in the way is the code's assumption that the host is a player** (about 25-30 places): the server's hobbit is "a player" everywhere (seen by the others, counted for the clock, the night, story cutscenes, meals and gifts), the default night needs the host's bed, the server would sit on the night's summary page and on any modal for ever, and the story falls back to the host as "the acting player" when the player who started a step is not known or not there.
- **Recommendation (decided by Claude, review):** worth doing, as six sessions (once after 13b's host migration, which needed two of the same changes, every player's state in a record and a rule for the acting player; the user dropped the migration on 2026-11-29, so they are 6.9's alone). On the Direct transport (no service, players type the server's address) or Photon; on Steam only with a Steam account of its own. Follow-up task 6.9 in `BACKLOG.md`.

## The spike's test aid

`HeadlessServer` (`Plugin.Awake` calls `Init`), active only in a copy started with Unity's `-batchmode` or `-nographics` or with its own argument, so a game a player starts is unchanged:

| Part | What it does | Why |
|---|---|---|
| `--multiplayer-host` | Once the first world of this start has loaded and the game counts itself in it (a later load stays offline), hosts the configured room as the pause menu's Host Multiplayer does (`LorebookHostButton.HostHere`). With ModdingTools' `Auto Continue Save` the copy loads its latest save and hosts with nobody at the menu. | Q2: starting unattended. The load's completed event comes before the game's state is in-world, so it waits for `CanHost` (at most 60 s). |
| Frame cap | In batch mode, `vSyncCount` 0 and `Application.targetFrameRate` = `--multiplayer-server-fps N` (default 30), kept after the game's own changes (`GraphicsQualityManager.SetTargetFrameRate` postfix). | With no window there is no vertical sync: 259 frames a second on about five cores. |
| No shader warm-up | With no GPU device, `LoadingWorldGameState.UpdateActive` is let through without warming the loading screen's shader variants. | They never warm up without a device: the load waited for ever ("Warming up shaders..." every frame). |
| No camera shortcuts | In batch mode with no keyboard, `CameraSettings.Update` is skipped. | It reads `Keyboard.current` every frame: a NullReferenceException and its stack every frame, about 1 MB of log a minute. |
| No wind | With no GPU device, `WindGenerator.LateUpdate` is skipped. | Its compute kernel is missing and it throws every frame. |

`multiplayer_status` `headless` reports batch mode, the device, the frame cap and `--multiplayer-host`'s outcome. These are server adaptations, not fixes of the game's defects (a player's game always has a window, a keyboard and a device), so they live here and not in UnofficialPatch.

## 1. No screen

Seen (instance 1 on the user's machine, an RTX 4070 and 32 GB; the latest save; Direct):

| Start | Result | Cost |
|---|---|---|
| `-batchmode -nographics` (no test aid) | The game starts, the control server answers, the world's scenes and the player load, then the load waits for ever on the shader warm-up. Every frame: `CameraSettings` (no keyboard), `WindGenerator` (no compute kernel), a Unity lightmap blit ("Invalid pass number (0) for Graphics.Blit", `Internal/BlendLightmapColours`). | 4.0 GB working set, 1.7 cores; log about 2 MB a minute |
| `-batchmode` (no window, a GPU device) | Loads in 27 s, hosts, a client joins and plays as with any host (synced 11.6 s, the host's hobbit with its look and name tag on the client). One error every frame: `CameraSettings` (no keyboard). | 259 fps uncapped, 4.9 cores, 5.8 GB working set, 10.2 GB private, 3.9 GB of GPU memory |
| `-batchmode -nographics` with the test aid | Loads in 29 s, hosts from its command line, a client joins (synced 9.7 s), it writes a save with the client's inventory collected (0.77 s). | 30 fps, main thread 4.9 ms a frame alone and 6.3 ms with one client, 1.5 cores, 4.3 GB working set, 4.5 GB private, no GPU; sends 1.9 KB/s to one client (background villagers and animals 1.2 KB/s, villagers 0.45 KB/s) |

What works without a GPU device: world streaming (17 scenes, the client's area claims), the NavMesh (villagers walked 10-14 m in 20 s on the server, shown on the client as the server's), physics as far as the hobbits and villagers need it, the clock, world actions (fishing shadows decided for the client), the save. What does not:

- **UMA never finishes a hobbit** (`multiplayer_look`: slots built, `meshDirty`, no renderers). Nothing on a server needs a hobbit's mesh: looks are sent and saved as recipes (BUG-71's `ReadRecordLook`). Not checked: anything that needs a built skeleton (a seat at a shared meal's table, a warp's animation).
- **UI input:** with no mouse or keyboard nobody can press a button on the server itself. (The harness's `modal_advance` did not close this mod's hosting notice there, but it does not know that popup in a windowed game either; `ui_click {text: "OK"}` closes it in a windowed game, not tried on the headless copy.) See 3, the modals.
- **Log noise left:** the lightmap blit (about 13 lines a second) and, while a modal is open, `ToolTipImage.Update` (it reads the mouse) every frame. A server mode would skip both or filter them.
- **Not checked:** audio (it played no part), cutscene directors (no cutscene ran), the game's thumbnail for a save (the save was written; its picture was not looked at).

Without `-nographics` (a GPU device and no window) costs about three times the memory and needs a GPU; with the frame cap the CPU would be about the same. **`-nographics` with the skips is the one to use.**

## 2. Starting unattended

- **Seen:** `-batchmode -nographics --multiplayer-transport Direct --multiplayer-host`, with ModdingTools' `Auto Continue Save` on: started through the harness, the copy loaded its latest save and hosted `192.168.68.108:7777` about 30 s after starting, with no one touching it.
- **Steam:** the game's DRM stub hands every start to Steam, which drops the command line (`TESTING.md`); the harness starts it with Steam's launch environment instead. On a server the arguments would go in the game's launch options in the Steam library (Steam passes them, as a Steam Deck's `WINEDLLOVERRIDES` does). Steam must be running and signed in to an account that owns the game (see 7). Not tried: a start from Steam's launch options.
- **Missing:** a named save (`Auto Continue` takes the latest; a `--multiplayer-save <name>` would load that one); a new world (the opening and the hobbit's customisation are played; the game has `SkipIntroCutscene` and `SkipNewGameCustomisation` options, not tried); saves on a schedule (the game's timed autosave needs its dirty flag, not checked; a server would save on a timer and at shutdown, G-20's collection included); a start again after a crash (a script or the system's task scheduler outside the game).

## 3. A host with no player

Read in the code (a read-through, file and line references in the 2026-11-26 notes below), with two things seen:

- **Seen: the mod's own modal holds the server.** `--multiplayer-host` tells "You are hosting this world" in the game's modal (`SessionNotice`, 4.3a's style). Nobody presses it on a server, so the server stayed in `ModalUI` for the whole run: its own clock vote was off (the clock ran because the client was roaming: "Player2 is roaming"), and a night would have waited behind it (`ClockService.Night`: a busy host goes into its night once back in the world). **A server must never show a modal:** every notice to the log instead, and nothing that waits for input.
- **Seen: a joiner places the host's hobbit before its first movement packet** where the world's record for the host's user ID says, or at the spawn point; the first packet (within a second, idle or not) moves it. Harmless, and the same for any host.

The places that take the host to be a player, and what each does on a server:

| Area | Today | On a server | Change |
|---|---|---|---|
| The server's hobbit | Every client makes a remote hobbit for every room member, the host's with a name tag and a map marker; the host sends its movement and look | An idle dummy everyone sees | Leave the server's hobbit out on the clients (no remote hobbit, tag, marker or Players-tab row for it), and send nothing for it |
| Gifts (G-16) | Any other hobbit within 3.5 m can be given to | Items given to the dummy go into the server's backpack, lost to everyone | Refuse the server as a receiver |
| Shared meals (A-08) | Every player inside the venue's circle sits; the guests' friendship is the household's, added once (A-21) | The dummy sits | Leave the server out |
| Clock (G-10) | The host's own state is a vote ("the host is roaming"); with no client in the room the game's own rule applies | Always roaming: the clock never stops for busy clients; with nobody online time and nights go on | The server does not vote; decide whether an empty server stops its clock (probably: stopped with nobody in the room) |
| The night (G-19, G-23, A-13) | By default the host's bed ends the day; with A-13 every player in bed, the host included (`1 + votes`) | The default can never end a day but by the pass-out; A-13 never starts by bed ("n of n+1 in bed") | On a server A-13's rule without the server, plus the pass-out at midnight |
| The night's pages | Each game plays its own night; the day summary waits for its Continue (`DayTransitionSummaryPageUI.Confirm`, a button) | **The server stops on its day summary after every night**, its clock stopped, every client's following | Confirm the server's own night pages at once |
| Story (A-01) | What a quest does "to the player" happens on the acting player's game; when the starter is not known (the map is not saved, cleared at every load) or a time-driven step's starter has left, the host acts (`QuestSync.ActsHere`, `TimeActorOf`) | **Forced dialogues, rewards, teleports, costs, customisation, cutscene triggers and quest letters land on the dummy**; a forced dialogue or wardrobe waits for input there and holds the story and every later night | A new rule: a client in the room acts, else the step waits until one is; save who started each quest |
| Story cutscenes | Every room member watches, the host included; the host holds the quest until all have (at most 60 s) | Each story cutscene holds 60 s if the server is busy; the dummy is warped beside its spot | Leave the server out |
| Villagers (A-02, A-14) | The host drives them and never talks to one but by its player | Works | None |
| Streaming (G-06, G-11) | The host streams around every hobbit, its own included; authority is the host's for every area it has loaded | Works; the dummy's tiles stay loaded for good (a fixed cost) | Optional: park the dummy or switch off its streaming agent |
| Personal state (G-14, A-05, A-11, A-03) | The host's inventories, mail, clubs and tutorials are the game's own systems (friendship is the household's, A-21) | They become the dummy's: its letters, its rewards from host-acted steps (see Story) | Nothing once the dummy acts for nobody; see 4 for the players |
| World actions, saves (G-13, G-20) | The host decides and writes | Works (seen: a save with the client's inventory collected) | Scheduled saves (2) |

## 4. Every player a client

On a server every player has a record (G-21). What a client's record carries (`NetworkPlayerData`): place, look, name, personality (the game's `PlayerManager` block); the personal inventories and coins; the fishing counters; mail; clubs, missions, tutorials, friendship, known info, dialogue rewards and the journal (A-11, A-03, A-01).

Gaps:

1. **A former host's record is almost empty.** The host's own state lives in the game's systems, not in its record: its record (when it has one, from an earlier join) holds only the `PlayerManager` block (seen in the spike: the record for the host's own user ID had no inventory). A player who has hosted a world and then joins its server would find the new-game inventory, an empty mailbox, fresh clubs and friendship. A move of a world onto a server must first fill the host's record from the game (`PlayerInventory.FromGame`, `FishingCounters.FromGame`, `PlayerMail.FromGame`, `PlayerProgress.FromGame` already capture it). 13b's host migration needs the same.
2. **Some personal state was in no record at all:** the emote wheel, saved outfits, pinned quest and some counters, so clients got the host's: **BUG-84**, fixed the same day (eight more blocks, `09-world-sync-and-save-data.md` section 4, which lists every save system by owner).

## 5. Running it without a screen

Today: the BepInEx log (`LogOutput.log`) and its console window; TOTS_Control is a development tool players do not have; the Players tab's Remove (5.5) is on the host's screen only; chat's `!` commands exist but `!kick` is an empty stub. A server needs: status (who is in, the room, the day), save now, remove and block, the password, a safe shutdown (save with every client's state, then quit). **Recommended:** admin chat commands from players whose user IDs the server's config names (no new port, works on every transport, the chat already carries `!` commands), plus the log; a local HTTP interface later if wanted.

## 6. Transports

- **Direct (6.5):** the natural fit, and seen working in the spike: players type the server's address, no service or account; the server forwards its port (no NAT punch-through yet).
- **Photon:** works as with any host; the server is one of the app's concurrent users (6.1); for testing only (6.4).
- **Steam:** a server signed in to a Steam account hosts as a player would (lobby, Steam's relay), so it works with an account of its own (see 7). Steam's game-server APIs (`SteamGameServer`) are for a game with dedicated servers registered with Valve; a mod cannot use them. Not tried.

## 7. Rules

- **One Steam account per running copy.** The copy runs under the Steam account that starts it; Steam Support says a second session of one account makes the first fail ("Invalid Steam UserID Ticket"), and the Subscriber Agreement makes an account strictly personal. So a server running while its owner plays needs a second account that owns the game (a second purchase). Two copies on one machine under one account worked in testing (`TESTING.md`), which is not a way to run a server for others.
- **The game's EULA was not read** for running a copy unattended or as a server; check it, and ask the publisher before offering server hosting to players. Not legal advice.

Sources: [Steam Subscriber Agreement](https://store.steampowered.com/subscriber_agreement/), [Steam Support: one account on several computers](https://help.steampowered.com/en/faqs/view/71EA-CDCE-FB5C-82B3).

## Size and order of the work

Six sessions, in this order (task 6.9 in `BACKLOG.md`):

1. **Server mode:** a setting or switch for it; the spike's skips kept; every notice to the log, no modal; the server's own night pages confirmed at once; tutorials and anything else that waits for input kept off the server; `--multiplayer-save`; the lightmap and tooltip log noise.
2. **The host is not a player:** the server's hobbit left out on every client (no hobbit, tag, marker, Players-tab row), no movement or look sent; no clock vote; out of the bed count, story cutscenes, meal seating and gifts; the dummy parked.
3. **Ending the day:** A-13's rule without the server, the pass-out; whether an empty server stops its clock.
4. **The acting player:** a client in the room acts for the steps the host acts for today, else the step waits; the starter of each quest saved.
5. **Records:** a world's host moved into a record (gap 1, shared with 13b), all of `PlayerProgress`'s blocks included (BUG-84's since 2026-11-26).
6. **Administration:** admin chat commands (status, save, remove and block, password, shutdown), saves on a timer and at shutdown.

Then G-22's goal run with a server on Direct and two clients, a night, the server's save, a restart and both clients' rejoin.

## Notes: the read-through's references

`ClockService.cs:316-319` (the host's vote), `ClockService.Night.cs:250-270` (the host's bed), `:589-591` (the host in the bed count), `:741-751` (pass-out reads the host's clock only: works), `:939-970` and `:962-969` (the host plays its night once free); `DayTransitionSummaryPageUI.Confirm` (the summary's only way on) and `DayTransitionController.cs:193` (the night's autosave after it); `QuestSync.cs:222` (`ActsHere`: the host when the starter is unknown), `:270-274` (`TimeActorOf`: the host when the starter has left), `:126`, `:203`, `:435` (the starter map, not saved, cleared on load); `Patches/Quest_Patches.cs:194-226` (what the acting player's game does); `StoryCutscenes.cs:209-210` (every member watches); `GiftActions.cs:590-593` (any hobbit within 3.5 m); `SharedMealActions.cs:850-876` (seating); `SaveData/NetworkPlayerSaveDataManager.SaveLoad.cs:171, 215` (the host's own state is the game's), `SaveData/NetworkPlayerData.cs:95-157` (a record's layout); `NewGameHosting.cs:183` (a new world hosted after the opening a person plays; the file removed 2026-12-10, the pause menu's `LorebookHostButton.InOpening` now); `Example/Services/MessagingPacketService.cs:140-143` (`ProcessHostCommands`: an empty `!kick`).
