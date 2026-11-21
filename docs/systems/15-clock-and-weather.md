# Clock, calendar and weather

**Status:** shared since G-10 (2026-11-19), seen working with two game instances over Photon (`TEST-RUNS.md`): the clocks agree within half a game minute, the host's changes to time, speed, weather and season reach a client in under half a second, a client's own changes are refused, and in a room no pause menu pauses the game. Since G-19 (2026-11-19, seen the same way) the night is shared too: a player in bed waits for the others, the host starts the night for everyone with one wake-up date and time, and each game plays its own night ("The night" below).

## Key files

- `TOTS_Multiplayer/Example/Services/ClockService.cs` — the shared rule, the host's sending, a client following, the refusals and the pause rule; a test bot has `Bot/SimulatedClockService.cs` (takes the snapshot, does nothing else).
- `TOTS_Multiplayer/Example/Services/ClockService.Night.cs` — the shared night (G-19): waiting in bed, the host's start, each game's own night; `TOTS_Multiplayer/SharedNight.cs` — the plan (`NightPlan`) and the bed page's wait (`NightWaitPage`); `Example/NetworkEvents/NightNetworkEvent.cs` — the `NightReady` and `NightStart` packets.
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

## The night (G-19, 2026-11-19)

**The rule** (the backlog's proposal, as built): the host decides when the night starts, and everyone wakes on the same date at the same time; each game plays its own night; only the host saves.

**Waiting in bed.** In a room with another player, confirming the bed's "Go to sleep?" does not start the night (`DayTransitionController.AdvanceDayTransitionSequence` is held while the question is up): the player waits in bed. The page says "Waiting for the others to go to bed (n of m in bed)..." (the host knows the count; a client's page says "Waiting for the others to go to bed..."), its Confirm button is greyed out, and its Cancel gets the player up (the game's own cancel). A client tells the host (`NightReady`, at each change and every 5 s while it waits). While a player waits their game does not run the clock (the night's states stop it), so it only takes their vote away: the others' clocks keep running. A waiting player is never drowsy, never falls asleep and never passes out by itself (`UpdatePlayerSleepState` skipped). If the room empties, the waiting player sleeps on as in single player.

**The host starts the night** (`NightStart`, a `NightPlan`) when:

- every player waits in bed (the host's own player and every client that votes for the clock; a test bot does not count): the bed's sequence, and the wake-up time by the game's own rule for a bed (`GetWakeUpDateTime`, one day on: dawn, 6:00 AM in the runs);
- its clock reaches the pass-out time (midnight), whoever is in bed: the pass-out sequence, and the wake-up time after the game's sleep hours (9:00 AM in the runs). The host's own game passing out, or the host checking its clock each frame while its player waits in bed, both lead here;
- its own game starts a night of its own: the debug "next day" (`DoDayTransition("Debug", date)`) or a festival's end: that sequence, its date and time.

The plan carries the night's number, the wake-up date and time, the host's sequence and why, and the host's count of outright clock settings at the start.

**Each game's night.** On the plan (the host at once, a client when it arrives):

- a player waiting in bed (or still at the question) goes on with the bed's night;
- a player in the world passes out with the host's sequence (passing out when the host's is the bed's): `DoDayTransition(sequence, wake-up)`;
- a player busy elsewhere (a menu, a dialogue, a shop) passes out as soon as they are back in the world (or goes on with the bed if they use it first).

Every game's night ends on the plan's date and time (the controller is set to that date-time, as the game's own date-time nights are, `PostDayTransitionToDateTime`), so all wake together on the same morning however long each game's cutscenes take; each player presses their own day summary's Continue. A client's own pass-out at its midnight is not a night of its own: it waits (quietly) for the host's plan, a moment away. Seen: nights 0.2-0.4 s apart; a busy host passed out 86 s after the plan, when it left its menu.

**The clock during the night.** The shared clock stops from the plan until the host's own night is over (`the shared night`). A client's clock stops during its own night, and its night changes its date (the night's `OverrideTimeWithoutSleepSequence` is let through): the host's own date change is not repeated there. A client whose night changes its date before the host's does ignores the host's clock until the host's has changed its date too (the host's count of outright settings reaches the plan's + 1); otherwise a clock sent before the host's date change would take it back to midnight and fire its date events again (seen once in G-19's run, and fixed). After its night a client follows the host's clock again (quiet corrections on the same date).

**Saving.** A client in a room never autosaves (`AutoSaveManager.StartAutoSave` refused): not the night's autosave, nor the wardrobe's or a quest's. The host's night autosave is the game's own and holds every present player's record (G-14). Since G-20 a client in a room writes no save at all (`09-world-sync-and-save-data.md` section 5), and the host's night autosave first collects every client's inventory and owned areas.

**What changes with the date** follows each area's authority: gardens since G-17 (`GardenDay`), forage spawners since G-19 (`ForageRefresh`, `16-world-actions.md`): a game that does not decide an area skips its own day for them and takes the authority's. The shops' stock since A-04: only the host restocks, a client skips the game's `ShopStockHandler.OnNewDay` and takes the host's stock (`16-world-actions.md`, Shops; BUG-63). Mail is each player's (A-05): each game delivers its own player's letters at its own date change, and a client's mail is kept in its record on the host (`09-world-sync-and-save-data.md` section 4, Mail). Still each game's own: NPC schedules and quests (A-01, A-02).

## Not done (later tasks)

- **The night (G-19), not seen yet:** a player cancelling the wait, a client waiting at midnight, a client in a dialogue or cutscene when the night starts (it passes out once back in the world; the shared clock stays stopped until the host's night is over), the host's debug "next day" with a client (the client plays the Debug sequence), a joiner arriving during a night, more than one client.
- **Cutscenes (A-09):** a cutscene's time-of-day marker on a client is refused, so a client's cutscene plays at the shared time; a host's cutscene sets the time for everyone, mid-play.
- **Festivals (A-10):** a festival on the host overrides the weather and stops the clock for everyone; on a client its weather and day period are refused.
- **Quests (A-01):** a client's quest that jumps to tomorrow (`QuestWaitNextDay`) or a shared meal's end moves no clock; the client waits for the host's next day.
- A test bot does not vote. More than one client, and the Steam transport, have not run.
