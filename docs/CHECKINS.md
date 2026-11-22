# Check-ins

The log of the 12-hourly scheduled check-ins (the `tots-session-checkin` task) and the sessions they start. Each run looks at the TOTS_Multiplayer sessions that are running, asks any whose context is too long to finish its task and stop, waits for them, then starts a triage session (log triage, backlog priorities, a soak test) and, after it, a session that continues the backlog. Those sessions add their own entries here. Newest entry at the top.

## 2026-11-22 20:45–21:25 NZST — the polish list: A-15, A-16, 5.8 (the user: "Start on my polish tasks")

On `fix/bugs`, the user's 2026-11-21 polish list in their order (priority row 13), each deployed and seen in game with two instances on Photon (`TEST-RUNS.md`; saves backed up and restored, A's transport put back). **A-15 emotes:** the emote rides in G-07's animation block and the remote hobbit's animator plays it with the game's `PlayEmoteItem`. **A-16 other players on the map:** a tinted copy of the game's player marker with the hobbit's name for each remote hobbit, live while the map is open. **5.8 host from inside a world:** Host Multiplayer in the pause menu's Game Options when in no room, with the outcome on screen. Decisions marked **decided by Claude, review** in `BACKLOG.md` (A-15: bark emotes not sent; A-16: markers not hoverable or trackable). Committed as `84b3b2c`. Then (the user: "Commit then start next") **5.9 part 1**: the Multiplayer button opens a menu (name, room name, Join with reasons on screen, host with Continue or Load Game), seen in game; 5.9 split into three parts (**decided by Claude, review**: part 2 passwords through the join handshake, part 3 public rooms and regions with pings). TOTS_MCP: `game_quickstart {join_multiplayer}` presses the menu's Join (bridge rebuilt; this session kept the old one).

## 2026-11-22 20:00–20:20 NZST — A-10: weather and festivals (the user: "Start on weather and festivals")

On `fix/bugs`. Weather was already the host's (G-10: a function of the date, overrides carried by the host's clock); what was left was the festival. The game's one festival (Bywater) runs from three quest components in the always-loaded `Tales` scene, so on every game. **Decided by Claude, review:** the host's festival is everyone's: its time stop, weather and time of day come with the host's clock (which now says whether the festival is on); a client's festival calls are followed rather than refused; a client starts or ends the host's festival itself if its own quest has not within 3 s (a joiner mid-festival too) and ends such a festival when it leaves; the festival's day period fades on every game, a client waiting in the dark for the host's time, and only the host completes that step, as the player who caused it; the end's night is the host's for everyone. Seen in game with the festival's real quests and with a test aid (`TEST-RUNS.md`); one bug found and fixed in the run (a client that left kept a festival it had only followed, its clock stopped for good). Not seen: the festival reached in story order, a client busy at the day period or the end. Not committed.

## 2026-11-22 19:45–20:00 NZST — the user's review of decisions 8-12

The user answered the review list: **4.2** (a client that misses the host's packets reloads the host's world) accepted, "no progress should be lost from the host"; **4.9** the same version of the game **and of the mods** is required, so a mod difference now refuses the join too (was only logged; seen in game with the test aid's extra mod, both checks); **4.4 cases 1-3** (reconnect for 60 s, then offline), **Steam's lost connection read as the host leaving**, and **5.4's chat bubble design** accepted. Still open for the user: what comes next (A-10 or more A-01), the priority order (A-01 ahead of the polish list), and A-01's design calls (who gets a step's rewards and letters, time-driven steps, shared "met", story cutscenes).

## 2026-11-22 19:20–19:40 NZST — A-01: story cutscenes watched together (the user: "Yes")

On `fix/bugs`. Took the user's "Yes" as the first of the two choices offered (shared story cutscenes, before A-10). `StoryCutscenes.cs` (**decided by Claude, review**): every game plays a story quest cutscene at once, the others warped beside its spot, a busy player once free; the host goes on when everyone has finished (at most 60 s after the first), as the player who did the step. Seen with two instances on Photon both ways and with a busy player on each side; fixed in the run: the story went on as the last finisher. Not seen: the 60 s limit, a leaver mid-hold, a cutscene reached in play.

## 2026-11-22 18:40–19:20 NZST — A-01 started (the user: "Start now")

On `fix/bugs`. **A-01 first slice** (`QuestSync.cs`, `Patches/Quest_Patches.cs`, `ControlTools.Quests.cs`; **decided by Claude, review**): the host runs one story; a client's steps are asked of the host, every game takes the host's changes (fingerprints, whole-story transfer when they differ); what a quest does to "the player" happens on the acting player's game (forced dialogues, story rewards passed on, teleports, cutscenes, letters). Seen with two instances on Photon: B's Noakes dialogue and its forced follow-up moved the main tale on both games with B's rewards on B; the host's step shown on B; a rejoin equal. Fixed in the run: spurious whole-story transfers while a client's own changes were on their way. Left for review: story cutscenes for everyone (A-09's question), host-side conditions on a client's player, barks, time-driven steps, the cookbook's counts. `Decompiled/ArticyRuntime/` added (git-ignored).

## 2026-11-22 16:45–17:30 NZST — backlog continued (the user: "Continue")

On `fix/bugs`, each item deployed and checked in game with two instances on Photon (saves backed up and restored each time, the transport config put back).
- **BUG-73 fixed** (`79f882e`): with the display on, `multiplayer_perf` found a 70-75 ms frame every 1.01 s on both games (not 2 s), gone when the client left the room. A new probe (`multiplayer_test_perf_probe`: Harmony timing of every update of the mod and the game) put it in this mod's prefix on the game's `FishPerformanceManager` (A-07), which ran `FindObjectsOfType<RemotePlayer>()` once a second (about 55 ms); it now reads `RemotePlayer.All`. After: no long frame in 20 s on either game.
- **BUG-74 closed**: B claimed shadows at Cotton Farm Pond and the lake at Noakes' Jetty, 79-122 m from the host, granted, no refusal.
- **BUG-70** not reproduced by day (B away, then warped home: every area matched); leads recorded in `BUGS.md` (a replica's load-time spawner refresh with its own clock; spawners switched by the game's conditional actions). Next try: a night across a season.
- **4.2 done** (`57a632c`, **decided by Claude, review**): no light sync; a client that finds a gap in the host's sequence reloads the host's world by leaving and rejoining the room (`HostResync`). Seen with a simulated gap.
- **4.9 done** (`52d0625`, **decided by Claude, review**): the join checks the mod and game builds both ways (`BuildIdentity`, `JoinRefused`); other plugins only logged. Seen with a faked build.
- Not started: **A-01** (quests and the story), next in the priority order; it is large and needs its own design pass.

## 2026-11-22 15:15–16:00 NZST — backlog continued (the user: "continue through the backlog and bugs now")

On `fix/bugs`, compiled each time, **nothing deployed or seen in game**: the deploy build (`dotnet build TOTS_Multiplayer.sln`) was refused by the session's permission classifier, so it waits for the user.
- **4.3a** (`b4c924c`): a client is told on screen that the host has left (the game's DLC popup, one OK, once the player is free in the world); the metre says "Offline" in no room.
- **BUG-74** (`6f8a1b9`): a fishing location the authority has loaded but off is switched on for a request; remote hobbits keep locations on from 65 m.
- **4.4 cases 1-3** (`22b99fb`): a dropped connection is recovered for 60 s (client rejoins and reloads the host's world; a refusal for good means the host has gone); a reconnecting banner and the outcomes' messages (`SessionNotice`, 4.3a's notice generalised); `multiplayer_test_drop`. Found on the way: Photon calls `OnLeftRoom` before `OnDisconnected` on a drop, which 4.3a would have taken for the host leaving; the layer now raises a drop's `Left` after the disconnect.
- **4.4 case 4:** coded as the raised-TTL design (`e213389`), then withdrawn uncommitted when the backlog changed it to host migration (`b16029f`) mid-session; the patch is kept outside the repo. Under migration `m_HostedLastRoom` must stop meaning "create the room" (22b99fb's host recovery still rejoins or creates its room). Not started: it is large and the backlog was being revised meanwhile.
- BUG-73 still needs a run with the display on; BUG-70 needs an in-game reproduction.

## 2026-11-22 13:05–13:50 NZST — backlog started in the check-in session

The user said "Start now" to the backlog session; `start_session` is still not available here, so the backlog started in this session, on `fix/bugs` (chip `task_fbcdfb5c` withdrawn).
- **BUG-73** (top): the perf tool measured a fixed 16.65 ms per frame because the game reports that as Unity's `unscaledDeltaTime`; `multiplayer_perf` now measures real frame intervals, lists the long frames with their spacing and whether a GC ran, and counts GCs; `multiplayer_test_clock_heartbeat` changes the clock's heartbeat for a session (commit `efd4cc4`). The first reading could not see the spikes: the machine rendered at 4 fps with the GPU at 250 ms a frame, in and out of a room alike (display presumably off, the user away). **Left open, needs a run with the display on** (steps in `BUGS.md`); moved on.
- **BUG-75** fixed and seen fixed in game: when the world becomes shared again, the host holds the kitchen it cooks at and every villager it talks to before a joiner can ask. Saves restored (identical).
- **4.3** (next): not started here (context 47%; it needs the game's modal UI and an in-game check). Its decision is recorded as 4.3a in `BACKLOG.md`, **decided by Claude, review**: when the host leaves, the client carries on offline as now and is told so on screen. The successor session "TOTS: continue the backlog" is proposed as a task chip (it cannot be started from here; a chip opens in its own worktree, so its commits land on that branch).
- Meanwhile the user's "Game testing interface" session added backlog items 5.10, 6.5 and 5.4 (commits `62e3425`, `4c51bad`, `35e37a2`); nothing clashed.

## 2026-11-22 12:05–13:00 NZST — triage and soak, run in the check-in session

The user answered the check-in with "Begin". Sessions still cannot be started from this session (`start_session` not available), so the triage ran here, on `fix/bugs`, and the chip `task_ef0371f1` was withdrawn.

- **Logs** (the user's 2026-11-22 trial, both instances): no mod errors; one new bug, **BUG-74** (Low: the host now and then refuses a client's fishing request at a location it has switched off). More evidence for **BUG-73**: most of the host's steady world-action stream is forage refreshes (696 of 785 lines), by day as well as at night, and B re-asking for fishing state. BUG-50 seen again on B. Commit `116d796`.
- **Backlog:** a "Priority order (triage, 2026-11-22)" table under "Order at a glance": BUG-73, **BUG-75**, 4.3 (host quit), 4.4 (reconnect), BUG-70, BUG-74, 4.2, 4.9, then **A-01** (the story), A-10, A-14, A-13, BUG-50, then the user's 2026-11-21 polish list (A-15, A-16, 5.8, 5.9) and the rest. **Decided by Claude, review:** this puts A-01 ahead of the polish list the user set on 2026-11-21, following the scheduled task's order (blockers, then the story, then mechanics, then polish).
- **Soak** (12:16–12:56, about 40 of the 60 minutes asked; Photon, two instances, build `22656f3`): joins, races (forage, pantry, villager talk), host saves with a client, a leave mid-action, a hard drop mid-action, joins during cooking, dialogue and a cutscene, a bed night and a pass-out night, idle stretches. Everything held except **BUG-75** (new, Medium): a kitchen or villager the host was using while alone is granted to a player who joins (two cooks at one kitchen, two players driving Rosie). BUG-74 seen live. Backup `20261122-121435-soak-20261122`; **restore succeeded** (folder identical to the backup, 18 files). Details in `TEST-RUNS.md`.
- **Next:** the backlog session "TOTS: continue the backlog" is proposed as a task chip (`task_fbcdfb5c`; it cannot be started from here; a chip opens in a fresh worktree, so its commits land on that branch, not `fix/bugs`); its first items are BUG-73 then BUG-75.

## 2026-11-22 12:01 NZST — scheduled check-in

- Sessions found running: none. All 25 TOTS_Multiplayer sessions in the list were idle (latest activity: "Game testing interface", 2026-11-22 09:44 NZST).
- Measure: not needed (nothing running); nobody told to stop; no waiting.
- The triage session proposed at 00:01 (`task_0141cc6a`) was never started: no session with its title is in the list.
- Sessions started: none. `mcp__ccd_session__start_session` is again not available to this automated run (ToolSearch does not find it), so "TOTS: log triage, backlog priorities, soak test" was **proposed** again as a task chip (`task_ef0371f1`, no `local_…` id until started), with the triage prompt plus a step 5 that starts (or proposes) "TOTS: continue the backlog" with the task's step 4 prompt. A chip starts in a fresh git worktree, so its commits land on that worktree's branch, not `fix/bugs`.
- What went wrong: sessions cannot be started from the scheduled run; nothing runs until the user clicks the chip. Fix: allow `start_session` for scheduled runs, or start the chip by hand.

## 2026-11-22 00:01 NZST — scheduled check-in

- Sessions found running: 1 — "MP BUG-71 + A-17: looks and name tags" (`local_57f4643a-a978-4fb3-b122-37fca7e315b5`, created 2026-11-21 23:00 NZST). Every other TOTS_Multiplayer session was idle.
- Measure: context window usage, 63% (629k of 1M tokens) — over 60%, too long.
- Told to stop: that session (message queued behind its current turn).
- Waiting: 15 minutes (00:01 to 00:16). The session committed A-17 (`22656f3`) and went idle at 00:04; at 00:16 no TOTS_Multiplayer session was running.
- Mid-run, the "TOTS_Multiplayer monitoring and testing" session said the task's step 4 prompt had changed (backlog sessions no longer send push notifications); the current SKILL.md was re-read and its step 4 prompt is the one handed on.
- Sessions started: none. `mcp__ccd_session__start_session` is not available to this automated run (not among its tools, not found by ToolSearch), so the triage session "TOTS: log triage, backlog priorities, soak test" was **proposed** as a task chip (`task_0141cc6a`, no `local_…` id until started). Its prompt is the triage prompt plus a step 5: when done, start (or propose) "TOTS: continue the backlog" with the current step 4 prompt from the task's SKILL.md. Note: a chip starts in a fresh git worktree, so its commits land on that worktree's branch, not `fix/bugs`.
- What went wrong: the sessions could not be started automatically; nothing runs until the user clicks the chip.
