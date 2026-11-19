# Clock, calendar and weather

**Status:** shared since G-10 (2026-11-19), seen working with two game instances over Photon (`TEST-RUNS.md`): the clocks agree within half a game minute, the host's changes to time, speed, weather and season reach a client in under half a second, a client's own changes are refused, and in a room no pause menu pauses the game. The night and the day change are G-19's; nothing here runs a night on a client.

## Key files

- `TOTS_Multiplayer/Example/Services/ClockService.cs` — the shared rule, the host's sending, a client following, the refusals and the pause rule; a test bot has `Bot/SimulatedClockService.cs` (takes the snapshot, does nothing else).
- `TOTS_Multiplayer/ClockState.cs` — what the host sends: the clock and its settings, with a counter.
- `TOTS_Multiplayer/Example/NetworkEvents/ClockNetworkEvent.cs` — the `Clock` and `ClockVote` packets.
- `TOTS_Multiplayer/Patches/DateTimeManager_Patches.cs` — the game hooks (also `GameStateManager_Patches`, the pause rule).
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
- **Refused** (logged, counted in the status): `OverrideTimeWithoutSleepSequence`, `SetWeatherConditionOverride`, `RemoveWeatherOverride`, `SetSeasonOverride`, `RemoveSeasonOverride` from anything but the service itself; making a `DayTransitionController` (so no night: bed, passing out, debug "next day", quest day jumps); `PlayerSleepController.UpdatePlayerSleepState` (never drowsy, never falls asleep). A change of speed or the debug pause on a client is overridden the next frame (the pause only takes its vote away).

**The join:** the clock is the service's part of the join snapshot (with the counter), applied once the joiner's world has loaded (the world's own clock block is the same moment); `Clock` packets that arrive during the load are dropped (the next one is at most 2 s away). Seen: the first packet after the load moved the joiner's clock on by the load time (12 to 14 game minutes).

**Leaving:** out of a room with others, each game's own rule comes back that frame (logged).

**The pause rule** (`KeepSessionRunning`, after the game sets the time scale and every frame): while the game is paused and its active state is `PauseGameState` or a `ModalUIGameState`, in a room with another player, `Time.timeScale` is set back to 1; when the room empties, a still-open menu pauses again. The menu's own state stays `Paused` (the camera holds still, input goes to the menu).

## Not done (later tasks)

- **The night and the day change (G-19):** a client never passes out or goes to bed; when the host's night starts the shared clock stops on every client, and when it ends the client's clock jumps to the host's morning (outright, so its date events fire) with no night of its own. Seen in G-17's run (2026-11-19): four `debug_next_day`s on A each moved B to A's 6 AM, and B's date events fired (its beds' day ran into G-17's skip). What listens to the date on a client is either made to follow the authority (gardens since G-17: `16-world-actions.md`, Gardening) or still runs its own day there (forage spawners, BUG-61). Not seen yet: no run reached midnight.
- **Cutscenes (A-09):** a cutscene's time-of-day marker on a client is refused, so a client's cutscene plays at the shared time; a host's cutscene sets the time for everyone, mid-play.
- **Festivals (A-10):** a festival on the host overrides the weather and stops the clock for everyone; on a client its weather and day period are refused.
- **Quests (A-01):** a client's quest that jumps to tomorrow (`QuestWaitNextDay`) or a shared meal's end moves no clock; the client waits for the host's next day.
- A test bot does not vote. More than one client, and the Steam transport, have not run.
