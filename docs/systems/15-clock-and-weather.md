# Clock, calendar and weather

**Status:** shared since G-10 (2026-11-19), seen working with two game instances over Photon (`TEST-RUNS.md`): the clocks agree within half a game minute, the host's changes to time, speed, weather and season reach a client in under half a second, a client's own changes are refused, and in a room no pause menu pauses the game. Since G-19 (2026-11-19, seen the same way) the night is shared too: the host starts the night for everyone with one wake-up date and time, and each game plays its own night ("The night" below). Since G-23 (2026-11-21, seen the same way) **the host's bed ends the day for everyone**: every other player's hobbit is warped beside the host's bed and sleeps there, a client's bed only says that the host ends the day, and at midnight everyone passes out where they stand. G-19's "wait in bed for everyone" is kept in the code, off, for A-13.

## Key files

- `TOTS_Multiplayer/Example/Services/ClockService.cs` — the shared rule, the host's sending, a client following, the refusals and the pause rule; a test bot has `Bot/SimulatedClockService.cs` (takes the snapshot, does nothing else).
- `TOTS_Multiplayer/Example/Services/ClockService.Night.cs` — the shared night (G-19, G-23): the host's bed and the client's, the host's start, each game's own night, G-19's waiting in bed behind `EveryoneToBed` (off); `TOTS_Multiplayer/SharedNight.cs` — the plan (`NightPlan`, with the spots beside the host's bed) and the bed page's message (`NightWaitPage`); `Example/NetworkEvents/NightNetworkEvent.cs` — the `NightReady` and `NightStart` packets.
- `TOTS_Multiplayer/ControlTools.Night.cs` — the `night` section of `multiplayer_status` (the rule, each night's plan, spots, warp and sub-states with wall-clock times).
- `TOTS_Multiplayer/ClockState.cs` — what the host sends: the clock and its settings, with a counter.
- `TOTS_Multiplayer/Example/NetworkEvents/ClockNetworkEvent.cs` — the `Clock` and `ClockVote` packets.
- `TOTS_Multiplayer/Patches/DateTimeManager_Patches.cs` — the game hooks (also `GameStateManager_Patches`, the pause rule, and `DayTransitionController_Patches`, the night).
- `TOTS_Multiplayer/ControlTools.Clock.cs` — the `clock` section of `multiplayer_status`.

## The game's clock (verified against game code)

`DateTimeManager` (`Decompiled/.../TotS/DateTime/DateTimeManager.cs`) is the clock, the calendar and the weather.

- **It runs in `Update`** while `m_DateTimeIsRunning`: real time from `Time.deltaTime` adds a game minute every `GameHourDurationInRealTimeSeconds / 60` seconds (`SetCurrentDateTime(+1 minute)`, then the `DateTimeTickEvent`); a change of hour can raise `DayPeriodChangedEvent`, a change of date `DateChangedEvent` and `PostDateChangedEvent` (about twenty listeners: shops, mail, plants, forage spawners, NPCs, quests). The sky (UniStorm) moves with it every frame. On this install a game hour lasts 60 real seconds (the code's default is 45): a game minute a second, a day from 6 AM to midnight in 18 minutes.
- **What stops it: the game state.** `GameStateManager` asks the active state for its time behaviour (`IStateCapabilityTimeScale`): `DateTimeRunning` only in roaming (`InteractionGameState`'s `Default`) and on an encyclopedia page; every other state (dialogue, shops, storage, cooking, cutscenes, the night) is `Running`, which stops the clock but not the world; `Paused` (the pause menu `PauseGameState`, a `ModalUIGameState` with `PausesGame` — only tutorial pop-ups and the shared-meal prompt use it —, `SaveGameState`, `QuittingGameState`, `DebugGameState`) also sets `Time.timeScale` to 0, which freezes physics, so streaming too (`14-authority-and-areas.md`, Streaming). `DateTimeManager.OnTimeStateChanged` follows it.
- **Story stops:** `OverrideEnableTiming(false)` stops it whatever the state, until `OverrideEnableTiming(true)`: `QuestStopGameTimeWhileQuestPlaying`, `QuestModifyGameFeatures`, a festival (`ApplyFestivalChanges`), falling asleep (5 s), the debug panel's pause.
- **Setting it outright:** `OverrideTimeWithoutSleepSequence(dateTime)` — the debug panel, a cutscene's time marker and its reset, a festival's day period, `QuestWaitNextDay`, the end of a shared meal, the end of every night, and reading a save. It recomputes the day period, season and weather and raises the date events and `DateOverridenEvent` (the sky jumps to it).
- **The night** (bed, passing out at midnight, the debug "next day") starts with `DoDayTransition`, which makes a `DayTransitionController`; the date changes at its end through `OverrideTimeWithoutSleepSequence`. `PlayerSleepController.UpdatePlayerSleepState`, every frame, makes the player drowsy from 9 PM, falls asleep at 11:58 PM and passes out at midnight.
- **Weather** is a function of the date (`WeatherController.GetWeatherConditionForDate`, a pattern table) unless overridden (`SetWeatherConditionOverride`: festivals, the debug panel); **season** is the date's unless `SetSeasonOverride`. Neither override is saved. The weather is only recomputed when the clock is set outright, not at the midnight tick.
- **Saved:** date, time, and how often the player has fallen asleep (the `DateTime` save block). Not saved: the speed, the overrides, a stop.
- `ShireTime.ToString()` rounds the minutes down to the quarter hour; the logs of this mod print exact minutes.

## The decision (G-10, 2026-11-19)

**The host's clock is everyone's.** Clients follow it; they never change the time, date, weather or season themselves.

**What stops the shared clock:** it runs while **at least one player's own game would run it** (that player is roaming, and none of their own quests stops time), and stops for **a story-wide stop on the host** (`OverrideEnableTiming(false)`: quests, festivals, falling asleep, the debug pause) and **the host's night**. So a player in a menu, a shop, a dialogue or a cutscene, host or client, takes only their own "vote" away: time stops only when everybody is busy, as in single player where it stops when the one player is. A client's story stops count only as its vote (the story is per game until A-01).

**Menus do not pause a session.** In a room with another player, no player's pause menu or pausing modal pauses their game: `Time.timeScale` stays 1, the world goes on (physics, streaming, NPCs), and the player only counts as busy for the clock. This answers the question `14-authority-and-areas.md` left open: a host in its pause menu keeps loading the areas around every player (seen: B warped 165 m to the orchard while A was in its pause menu, and A loaded the six orchard tiles), so the paused host is no longer a case for the owner rule. Saving, quitting and the debug state still pause, briefly.

**Why not "the host's states only"** (the backlog's first idea): the client's clock would stop whenever the host opened a shop or talked to someone, and a paused host would freeze streaming for everyone; the vote rule is symmetric and keeps single player's sense of time.

## How it works

**The host** (`ClockService`, hosting a room with at least one other player):

- `DateTimeManager.Update` prefix: `m_DateTimeIsRunning` = the shared rule, every frame, from the host's own state and story stop, its night, and each client's last vote.
- Sends its clock (`Clock` packet, a `ClockState`: date, time to the minute and the seconds into it, speed, running and why, weather and season with their overrides, and how often it has set its clock outright) to everyone: at once when anything but the passing time changes, and every 2 s. Reliable, unsequenced, sent by the service itself (`IRealtimeLayer.BroadcastPacket`); each packet carries a counter and a client keeps only newer ones. About 70 bytes.
- Counts every `OverrideTimeWithoutSleepSequence` (postfix), so a client can set its clock the same way.
- Keeps each client's vote (`ClockVote` packet) by actor; a player who leaves no longer counts.

**A client** (in someone's room, synced):

- Runs its own clock at the host's speed while the host's runs (same prefix), so its own game ticks minutes, day periods and the date as usual.
- On each `Clock` packet: takes the host's speed, running flag, weather and season overrides; if the host set its clock outright since the last one, sets its own with `OverrideTimeWithoutSleepSequence` (the same game events fire); otherwise, if it is more than half a game minute off (or half a real second, at high speeds), sets the time quietly as the game's own minute tick would (`SetCurrentDateTime`, a tick, and the sky's `DateOverridenEvent`), or as an outright jump when the date differs or it is an hour off. Last, the host's weather and season, whatever made them differ.
- Sends its vote to the host (`ClockVote`: whether its game would run the clock, and its state's name) when it changes and every 10 s.
- **Refused** (logged, counted in the status): `OverrideTimeWithoutSleepSequence`, `SetWeatherConditionOverride`, `RemoveWeatherOverride`, `SetSeasonOverride`, `RemoveSeasonOverride` from anything but the service itself (and the shared night's own date change); a night of its own (the debug "next day", a festival's end: the host starts nights, "The night" below). A change of speed or the debug pause on a client is overridden the next frame (the pause only takes its vote away).

**The join:** the clock is the service's part of the join snapshot (with the counter), applied once the joiner's world has loaded (the world's own clock block is the same moment); `Clock` packets that arrive during the load are dropped (the next one is at most 2 s away). Seen: the first packet after the load moved the joiner's clock on by the load time (12 to 14 game minutes).

**Leaving:** out of a room with others, each game's own rule comes back that frame (logged).

**The pause rule** (`KeepSessionRunning`, after the game sets the time scale and every frame): while the game is paused and its active state is `PauseGameState` or a `ModalUIGameState`, in a room with another player, `Time.timeScale` is set back to 1; when the room empties, a still-open menu pauses again. The menu's own state stays `Paused` (the camera holds still, input goes to the menu).

## The night (G-19, 2026-11-19; G-23, 2026-11-21)

**The rule** (G-23, the user's, 2026-11-21): the time of day is the host's (G-10's clock), and so is the end of the day. The host decides when the night starts, everyone wakes on the same date at the same time, each game plays its own night, and only the host saves. G-19's first rule (a player who confirms the bed waits in it until every player does) is kept in the code behind `ClockService.EveryoneToBed`, off; A-13 brings it back as a room option.

**The host's bed.** When the host confirms its bed's "Go to sleep?", the night starts for everyone at once (`DayTransitionController.AdvanceDayTransitionSequence` prefix: the plan goes out, then the host's own night goes on). The plan names a spot beside that bed for every other player: the bed's own bedside spots (`BedSpawnPointProvider`'s colliders, where the game wakes a sleeper), the one farthest from where the host stands first, on the NavMesh, facing the bed; with more players than spots, a step further out each time round. Each client warps its hobbit there (`PlayerManager.WarpActivePlayer`, which other games show at once, G-05) and plays the bed's own night from that spot (`DoDayTransition("DayTransitionTrigger", wake-up, spot)`, its question skipped as it shows), so the going-to-sleep and night cutscenes start on every game together, and it wakes at that spot (the night's teleport location). The host's question page alone does not stop the shared clock (it only takes the host's vote away). Seen (2026-11-21): B at the orchard, 174 m away, was warped 224-272 ms after A's plan, A's game showed B at the bed within 0.76 s, the night cutscenes started 225 and 321 ms apart, both woke at 6:00 AM on the same date at the home.

**A client's bed.** A client's bed starts no night and joins none: its page says "In multiplayer the host ends the day: you will sleep when the host goes to bed.", its Confirm button is greyed out (and a confirm that gets through anyway is refused), its Cancel gets the player up. The clocks run on. If the host goes to bed while a client's page is up, that client goes on from its page into the host's night (seen: 238 ms after the plan). Alone again (the room empty or left), the bed is the game's own.

**Passing out.** When the host's clock reaches the pass-out time (midnight) the host starts the night with the pass-out sequence: every game passes out where its player stands, with no warp, and all wake on the plan's date and time where the game's own pass-out rule puts them (`PlayerSleepController.GetWakeUpLocation`: beside a bed of the home, or the map's spawn point by it). A client's own clock reaching midnight starts nothing (it waits, quietly, for the host's plan, a moment away). Seen: A at home and B at the orchard passed out 0.24 s apart (B's hobbit did not move on A's game) and woke at 9:00 AM on the same date, both at the home. The same holds under G-19's rule.

**The host also starts the night** when its own game starts a night of its own: the debug "next day" (`DoDayTransition("Debug", date)`) or a festival's end: that sequence, its date and time; every other game plays it where its player stands.

The plan (`NightStart`, a `NightPlan`, layout 2) carries the night's number, the wake-up date and time (by the game's own rule: one day on to dawn for the bed, the game's sleep hours for passing out), the host's sequence and why, the host's count of outright clock settings at the start, and the spots beside the bed (only for the host's bed under G-23).

**Each game's night.** On the plan (the host at once, a client when it arrives):

- the host goes on with its bed's night (or passes out, or plays its own sequence);
- a client in the world: to its spot beside the host's bed for a bed night (above), else passing out with the host's sequence;
- a client at its own bed's page goes on from there (to its spot for a bed night);
- a player busy elsewhere (a menu, a dialogue, a shop, a cutscene) goes into it as soon as they are back in the world: G-23 leaves it so (decided 2026-11-21: closing a dialogue or a cutscene from outside can break a quest's state, and a menu is a moment).

Every game's night ends on the plan's date and time (the controller is set to that date-time, as the game's own date-time nights are, `PostDayTransitionToDateTime`), so all wake together on the same morning however long each game's cutscenes take; each player presses their own day summary's Continue. Each game logs its night's sub-states with the wall-clock time (`[Night] ... -> NightCutScene at ... UTC`), and `multiplayer_status`'s `night` shows them, to compare two games on one machine.

**G-19's waiting in bed (off, for A-13).** With `EveryoneToBed` on, confirming the bed does not start the night: the player waits in bed, the page says "Waiting for the others to go to bed (n of m in bed)..." (a client's "Waiting for the others to go to bed..."), its Confirm greyed out, Cancel gets up; a client tells the host (`NightReady`, at each change and every 5 s while it waits); the host starts the bed's night when every player waits. A waiting player is never drowsy and never passes out by itself; if the room empties, they sleep on as in single player. Seen in G-19's run (2026-11-19): nights 0.2-0.4 s apart; a busy host passed out 86 s after the plan, when it left its menu.

**The clock during the night.** The shared clock stops from the plan until the host's own night is over (`the shared night`). A client's clock stops during its own night, and its night changes its date (the night's `OverrideTimeWithoutSleepSequence` is let through): the host's own date change is not repeated there. A client whose night changes its date before the host's does ignores the host's clock until the host's has changed its date too (the host's count of outright settings reaches the plan's + 1); otherwise a clock sent before the host's date change would take it back to midnight and fire its date events again (seen once in G-19's run, and fixed). After its night a client follows the host's clock again (quiet corrections on the same date).

**Saving.** A client in a room never autosaves (`AutoSaveManager.StartAutoSave` refused): not the night's autosave, nor the wardrobe's or a quest's. The host's night autosave is the game's own and holds every present player's record (G-14). Since G-20 a client in a room writes no save at all (`09-world-sync-and-save-data.md` section 5), and the host's night autosave first collects every client's inventory and owned areas.

**What changes with the date** follows each area's authority: gardens since G-17 (`GardenDay`), forage spawners since G-19 (`ForageRefresh`, `16-world-actions.md`): a game that does not decide an area skips its own day for them and takes the authority's. The shops' stock since A-04: only the host restocks, a client skips the game's `ShopStockHandler.OnNewDay` and takes the host's stock (`16-world-actions.md`, Shops; BUG-63). Mail is each player's (A-05): each game delivers its own player's letters at its own date change, and a client's mail is kept in its record on the host (`09-world-sync-and-save-data.md` section 4, Mail). Still each game's own: NPC schedules and quests (A-01, A-02).

## Cutscenes (A-09)

In a shared world no cutscene sets the shared clock (`18-cutscenes.md`): a cutscene manager scene's time markers (`DateTimeOverrideMarker`) and its reset at the end (`CutsceneResetDateTimeOverrides`) are skipped on every game, the host's included, so it plays at the shared time of day and the others' sky, villagers' schedules and shops carry on (before A-09 a client's were refused and the host's set everyone's clock, mid-play: the long intro scene alone sets it nine times, through a night). A scene whose markers set the clock before the world was shared (the host alone when it started) puts the time back at its end, as the game does. Quest cutscenes set no time. A watcher only takes their own vote away, as in a menu; a quest's time stop around a cutscene (`QuestStopGameTimeWhileQuestPlaying`) stays a story-wide stop on the host until A-01. Seen 2026-11-21: A's scene with a time marker, B roaming, both clocks ran together through it.

## Not done (later tasks)

- **The night (G-19, G-23), not seen yet:** a client in a dialogue, a menu or a cutscene when the night starts (it goes in once back in the world: to the host's bed for a bed night; the shared clock stays stopped until the host's night is over), the host's debug "next day" with a client (the client plays the Debug sequence), a joiner arriving during a night, more than one client (more players than the bed has spots), a bed with no bedside spot free, G-19's waiting since G-23 (off; A-13).
- **BUG-70:** a client that reloads an area from the host's copy can leave a forageable the host shows not shown (Butterfly Cups, seen after G-23's warp to the bed and again on a daytime reload).
- **Festivals (A-10):** a festival on the host overrides the weather and stops the clock for everyone; on a client its weather and day period are refused.
- **Quests (A-01):** a client's quest that jumps to tomorrow (`QuestWaitNextDay`) or a shared meal's end moves no clock; the client waits for the host's next day.
- A test bot does not vote. More than one client, and the Steam transport, have not run.
