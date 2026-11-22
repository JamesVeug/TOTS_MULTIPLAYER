# Bugs

The 41 defects from the original code review (BUG-01 to BUG-41) were fixed on branch `fix/bugs`, one commit each (`git log --grep "Fix BUG-"`). **The fixes compile, and only the paths listed in `TEST-RUNS.md` have been seen working in the game** (first run 2026-11-15: hosting, a bot joining, a remote hobbit, the host's half of the world sync). Treat every other fix as unverified until it has been seen working.

The entries below were found while making those fixes and are still open. Like the originals they come from reading the code: "Confirmed" means the defect is evident from the code alone; "Verified against game code" means it was checked against the decompiled game source in `Decompiled/Assembly-CSharp/`.

Bugs fixed since are removed from this page; the backlog task that fixed each one says what was seen in the game (BUG-42: G-01, BUG-43: G-02, BUG-46, 51, 52, 53 and 56: G-04, BUG-57: G-06, BUG-54: G-07, BUG-44: G-08, BUG-58 and 59: G-06's follow-up, BUG-60: G-08, BUG-61: G-19, BUG-62: G-20, BUG-48, 55 and 64: G-21, BUG-65: G-22, BUG-63: A-04, BUG-69: A-05). BUG-72: a client's screen stayed black after it rang a shop counter's service bell (the user's manual run, `TEST-RUNS.md` 2026-11-21): the bell adds a calendar event to its shopkeeper's schedule and fades the screen out at the ring, then waits for that event to bring the villager to the counter; on a client the villager was the host's puppet (A-02), which runs nothing, so the wait never ended, and the bell's availability check threw `NullReferenceException` on the puppet's missing scenario. A ring is now a talk the host decides (one talker per villager, refused at once with the failed sound and no fade), the ringing game drives the villager from the ring to the end of its dialogue, a ring with no dialogue 20 s later is given up with the screen shown again, and a puppet keeps its driver's shop, so a client's bell is its shopkeeper's Talk and a client's talk to a shopkeeper offers the shop again (`17-npcs.md`, Shop counters and service bells; seen fixed, `TEST-RUNS.md` 2026-11-21, BUG-72). BUG-71: changing a look in game turned hobbits into the default hobbit (the user's manual run, `TEST-RUNS.md` 2026-11-21). Three causes, seen in the game: the host's own hobbit was never dressed from its save (the game's post-read, which dresses it, ran before this mod made the hobbit; it wore the prefab's look, white hair and plain clothes, and the host's saves wrote that over the player's own), now the post-read runs again once the hobbit exists (`PlayerManager_Patches.ApplyRecordIfMissed`); the game's way of dressing a hobbit (colours, then body, then clothes) starts three UMA builds, the first two of UMA's default wardrobe (the colours load passes no load flags, which UMA takes as a full load of a recipe whose wardrobe is empty), which finish in no set order, so a hobbit could show the default hobbit while its avatar held the right look, now a dress builds once (`PlayerLook.ApplyTo`, and around the game's own `UpdatePlayerFromSave`) and once UMA is idle builds again (`PlayerLook.SettleBuild`); and a joiner coming back to a world took its look from its own save, losing what it changed there, now it wears its record's (the host writes a record with the look its player sent, `DynamicCharacterArt_Patches`). The DNA fingerprint was the same because a hobbit's DNA recipe holds only the race's defaults: weight, gender and face are wardrobe recipes with override DNA (`10-remote-players.md`, Appearance; seen fixed, `TEST-RUNS.md` 2026-11-21, BUG-71). BUG-69: a joiner's wait for the host's world (`FrontEndMainMenuPage_Patches.WaitForHostWorld`) polled the game's save operation every 100 ms, which a load from received bytes holds for a frame or two only, so it could miss the load and, 120 s after the join, leave the room in the middle of play (seen at A-05's first night, `TEST-RUNS.md` 2026-11-21, mail); it now also ends when the join handshake reaches its world-loading phase. BUG-66 (the pantry stopped opening in G-22's world) was not a defect of this mod or the game but of the test harness's approach, fixed in TOTS_MCP (backlog 4.10, `TEST-RUNS.md` 2026-11-21). BUG-67 ("Multiple detector entries attempted" from area triggers) is the game's own, seen with the multiplayer off: a trigger area detector in the home's interior (`HouseInterior/Areas/LocationArea/Colliders/room/sphere`, the location music and audio occlusion areas) has two overlapping trigger boxes, the game counts an entry per box, and a hobbit stepping into the second while in the first throws (`TEST-RUNS.md` 2026-11-21, BUG-67). BUG-68 (`Animator.GotoState: State could not be found` and `Invalid Layer Index '-1'` at every cast) is the game's own, seen on the fisher's own game: as a cast lands (WaitingForBite) `FishingController.StartIdlePullSpectrum` cross-fades the hobbit to "Fishing Action.FishingIdle", a state its animator does not have; the fishing poses carry on through the controller's triggers, so it is harmless. A remote hobbit no longer repeats it: A-07 plays only the cross-fades its animator has (`RemoteHobbitAnimation.CrossFadesSkipped`, `TEST-RUNS.md` 2026-11-21, fishing). The next new bug is BUG-76.

Paths are relative to the repo root. `Example/…` means `TOTS_Multiplayer/Example/…`.

## Summary

| ID | Severity | Area | One-line |
|---|---|---|---|
| BUG-73 | High | Performance | A noticeable lag spike every few seconds in a two-player session |
| BUG-45 | Low | Config | `Multiplayer / Active = false` leaves the save patches on |
| BUG-49 | Low (latent) | Bots | A bot acting as host would send a save with its file header |
| BUG-50 | Unknown | Game / world load | The game's guide-bird code throws after a second save load; cause not established |
| BUG-75 | Medium | Kitchens / villagers / decorating | A kitchen or villager the host was using while alone is given to a player who joins (two cooks, two talkers) |
| BUG-74 | Low | Fishing | The host now and then refuses a client's fishing request at a location it has not loaded |
| BUG-70 | Low | Areas / forage | A client that reloads an area from the host's copy can leave a forageable hidden that the host shows |

---

## High

### BUG-73 — A noticeable lag spike every few seconds in a two-player session
Performance; cause not established · Observed in game on 2026-11-22 (the user's manual trial, `TEST-RUNS.md`), build `22656f3`

The user, playing both copies by hand (A hosting, B joined, Photon, one machine), noticed a lag spike **in both windows, about every 2 seconds** (first estimated at 3 s, then corrected by the user to 2 s).

**The one timer in this mod at 2 s is the clock's heartbeat** (`ClockService.HeartbeatSeconds`: the host sends its clock every 2 s, `HostUpdate`; every client applies it, `Apply` / `ApplyTime`). Every other interval constant in `TOTS_Multiplayer`, `PhotonServiceLayer` and `RealtimeService` differs (area state 5 s, fishing 10 s, the ping 1 s, polls of 0.1-0.25 s). Measured on B over 20 s while both ran: 10 clocks received (one per 2 s), but only 2 corrections (`SetCurrentDateTime` + `DoTick` + `DateOverridenEvent`, which UniStorm's sky listens to) and no jump, so the expensive correction is not every 2 s; the plain apply (running flag, weather and season compared) runs every 2 s. Both windows run on one machine and share its CPU and GPU, so a hitch in one game can show in the other. **First check:** change the heartbeat (for example to 5 s, or off for a minute) and see whether the spikes' period follows. Other causes that would hit both games on their own rhythm:
- **Garbage collection.** A's Mono heap had 373 MB in use of 472 MB (`multiplayer_perf` `memory`); Unity's Mono collector stops the game for a full collection, more often the faster the game allocates. Every frame allocates strings for ModdingTools' `Quest.CompleteInternal: MTV_FIS_FishingRod_Equip` log line, and this mod logs every world-action packet at Info (five lines on the host, three on a client).
- **Memory pressure.** A's process had 11.4 GB private and 6.2 GB in its working set with 2.3 million page faults, two copies on one machine (`TESTING.md`: the machine had about 1.3 GB free with two copies).

Measured while both still ran: What was measured while both still ran (evidence in `%LOCALAPPDATA%\TOTS_MCP\manual-test-20261122\`: both logs, both `multiplayer_perf` readings):
- **The perf tool cannot see a spike.** `multiplayer_perf` reported every frame as 16.65 ms (mean, p50, p95 and max equal) while the same sample's frame count gave 44 fps on A and 52 on B: its per-frame time is not the real frame time (`ControlTools.Inspect.cs`, the sampler's `Frame.Seconds`). Fix the measurement first (real frame intervals, and the longest frame with its time), then find the period.
- **A steady stream of world-action results from the host.** In the last 4 000 lines of A's log, about 600 `WorldActionResult` broadcasts (results of 109, 201 and 247 bytes, about 1 a second on B), each logging five lines on the host and three on the client at Info level, plus 42 `ForageRefresh` announcements; the result's kind is not logged. Candidates for the periodic work: the fishing locations' state (A-07: every 10 s per loaded location), forage refreshes, the clock (every 2 s), the villagers (`NpcState`, 16 packets a second from the host), the per-packet Info logging itself (BepInEx's disk log), and on a client UMA rebuilds (B's log has bursts of the game's `CharacterCustomisationRebuilder` comparisons, logged by ModdingTools; `PlayerLook.SettleBuild` builds once more when UMA is idle, BUG-71).
- **Traffic is small:** the host sent about 1.3 KB/s (NpcState 1.1 KB/s), so bandwidth is unlikely to be the cause.

- **Triage, 2026-11-22 12:30 (the same trial's logs):** of the host's 785 world-action lines, 696 are `ForageRefresh` announcements, and they come in bursts by day as well as at the two nights (lines 22 000-27 000 and 32 000-33 000 of A's log, up to 150 per 1 000 lines), so they, not fishing, are most of the "steady stream" above; why spawners refresh by day is not known. B also re-asks the host for the fishing locations' state (requests 14-25 and 31-32: the same six items again; `Fishing of item … done here` 35 times). Both are candidates to line up with the spikes.
- **Soak, 2026-11-22 12:16-12:56 (`TEST-RUNS.md`):** the host announced 896 forage refreshes in 40 minutes with two nights (275 at the first), and sent `WorldActionResult` about once a second even idle; `NpcState` is 13-15 packets/s (1.2-1.6 KB/s) from the host. The perf tool's frame time now showed a maximum of 50 ms in some samples, still 16.65 ms at p95.

- **2026-11-22 13:35, the perf tool fixed** (`TEST-RUNS.md`): `multiplayer_perf`'s `frameMs` is now the real time between frames, with the long frames listed (time, length, whether a GC ran) and their spacing, and the GC rate; `multiplayer_test_clock_heartbeat` changes the clock's heartbeat for a session. First reading, A alone on the machine: **3.9 fps, every frame about 255 ms, the GPU's frame time about 250 ms, in a room and out of one alike**: the display was presumably off or locked (the user was away, on Remote Control), so the spikes could not be measured. A garbage collection ran about every 1.03 s both hosting and offline, so the GC rate does not come from the multiplayer. **Next:** with the display on and both copies running, read `multiplayer_perf {seconds: 20}` on both (does `longFrames.medianGapSeconds` read about 2 s, do the long frames have `gc: true`), then set `multiplayer_test_clock_heartbeat {seconds: 7}` on A and read again (does the gap follow).

**To check:** measure real frame times and GC collections (`GC.CollectionCount`, Unity's GC profiler markers) on both games over a minute: with the multiplayer on, with one game alone in a room, with the multiplayer off, and with one copy only (no memory pressure); see whether the long frames are collections and whether quieter logging (no per-packet Info lines) stretches their period; find the period of the long frames and line them up with what each game sent, received, logged and rebuilt in the same frames (a per-frame log of the mod's work over a threshold would do it).

---

## Medium

### BUG-75 — A kitchen or villager the host was using while alone is given to a player who joins
`TOTS_Multiplayer/CookingActions.cs` (`CookingSync.Tick`, `CookingHandler.AfterStartCooking`), `TOTS_Multiplayer/NpcSync.cs` (the `!shared && s_WasShared` branch), likely `TOTS_Multiplayer/DecorActions.cs` (`s_Hands.Clear()`) · Observed in game on 2026-11-22 (the scheduled soak, `TEST-RUNS.md`), build `22656f3`; cause confirmed in the code

The holds that make a kitchen one cook's (A-06) and a villager one talker's (A-02) are only recorded while the world is shared, and every table of holds is emptied when it stops being shared (the last client leaves). Nothing records what the host is doing when the next player joins. Seen twice in the soak:
- **Kitchen:** B left; A (the host, alone in the room) started cooking (`CookingManager.StartCooking`: `AfterStartCooking` returns at once because the world is not shared); B joined from the main menu and pressed Use on the same kitchen: the host granted it (`Done here for Player2: Player2 starts cooking at the kitchen`) while A was still on the recipe screen. Two cooks at one kitchen, each able to take pantry ingredients.
- **Villager:** A talked to Rosie Cotton with B in the room (B's request refused, correct); B quit and joined again while A's dialogue was still open: the world stopped being shared at B's leave, `s_Talkers.Clear()` dropped A's own talk, and B's talk to Rosie was granted. Both games drove Rosie at once (the host ignored B's 54 villager packets as from the wrong driver), and Rosie's place on B no longer followed the host's.
- **Decorating (same pattern in the code, not seen in game):** `DecorSync.Tick` empties `s_Hands` outside a shared world, so an item the host holds in decorate mode when a player joins is in no recorded hand.

A host cannot avoid this: it is alone whenever its only client drops or rejoins.

**Fix:** keep the host's own holds while alone (empty only other players' entries when the world stops being shared), or rebuild them from the host's live state when the world becomes shared again (the kitchen `CookingManager` cooks at, the villager `NPCDialogue` the host is in, the decorate hand), before the joiner's first request can be decided; and have the join snapshot carry them so the joiner's prompts are greyed at once. Check the other holds the same way (shared meal runner, fishing holders, gifts held).

---

---

## Low

### BUG-45 — `Multiplayer / Active = false` leaves the save patches on
`Patches/PlayerManager_Patches.cs`, `Patches/InventoryManager_Patches.cs` · Confirmed. The switch turns off the Photon connection, the Multiplayer button and hosting on load, but the transpiler on `PlayerManager.ReadSaveGame` and the extra save system still run, so the mod still takes part in every load and save. **Fix:** return the instructions unchanged from the transpiler, and skip `NetworkPlayerSaveDataManager.Register`, when the switch is off.

### BUG-49 — A bot acting as host would send a save with its file header
`Bot/SimulatedSaveGameManagerService.cs` (`SnapshotWorld`) · Confirmed, latent. It sends the newest save file from disk as is, including the header that `SyncFile` neither writes nor skips, so a client could not read it. Bots only join rooms today.

### BUG-74 — The host now and then refuses a client's fishing request at a location it has not loaded
`TOTS_Multiplayer/FishingActions.cs` (`ValidateRequest`, `FindLocation`) · Observed in the logs of the user's trial on 2026-11-22 (build `22656f3`); cause not established

Of 35 fishing requests B (the client) sent the host, 3 for the same location item (18708877541376 in World_2_2) were refused with `gone: the location is not loaded here` (A's log lines 23529, 24446, 26323), and the same request was granted at other times (23639, 25970, 28574). The host is that area's authority (it has the scene loaded, or the claim would be B's), but `FindLocation` found no `FishingLocation` for it at those moments. B's fish shadows there then miss the host's state or a claim until the next try. A lead, not checked: the location's object may be off on the host while no hobbit, remote ones included, is within the game's 50 m (`FishPerformanceManager`, which A-07 keeps on for remote hobbits), or the scene was mid-reload.

Seen again in the soak (2026-11-22): after the shared night B ran from the home towards the orchard and 4 requests in a row were refused, World_2_2, World_3_2 (twice) and World_3_3, while the host had World_3_2 loaded. `FishingSync.Locations` lists only locations that are `isActiveAndEnabled`, so a location the host has loaded but switched off (no hobbit near it on the host's side, or the game's own culling) counts as not loaded: the lead above is likely.

**To settle it:** log on the host, at each refusal, whether the scene is loaded, the location's `activeInHierarchy` and the nearest hobbit's distance; reproduce with B fishing at the World_2_2 lake while A stays far away.

### BUG-70 — A client that reloads an area from the host's copy can leave a forageable hidden that the host shows
`TOTS_Multiplayer/AreaState.cs` (`ApplyItemRecords`), `Example/Services/AreaStateService.cs` · Observed in game on 2026-11-21 (G-23, `TEST-RUNS.md`); cause not established

After G-23's fourth night (B warped from the orchard into the home, so it loaded World_3_1 and World_3_2 from the host's live copy mid-night), `multiplayer_forage` differed in those two areas, in one spawner each, both `Forageable_Butterfly_Cups` (World_3_1 static 247, item 1127; World_3_2 static 408): the same item ID on both games, shown and harvestable on A (the host, the areas' authority), in the Null context (not shown, so not pickable) on B. Every other spawner of the four areas both had loaded matched, item by item. It is not the night: B warped away and back by day, reloading both areas from the host's copy, and they still differed. After nights 1-3 (B in those areas at the date change, or loading them by the pass-out's wake-up teleport) they matched.

A lead, not checked: `AreaState.ApplyItemRecords` updates an item this game already has only by `ReadAspects` (its context is left as it is), and the area's own streamed data may not put a forageable back into the world when the item exists; B had item 1127 from before it last unloaded the area. Why only Butterfly Cups (each spawner holds one) is not known.

**To settle it:** with B away from the home, compare `multiplayer_forage {scene: World_3_1}` on both games, warp B into the home by day, compare again; then the same with B new to the area (a fresh join). Log the item's context on B before and after `ApplyItemRecords` and after the scene's `LoadEnd`.

---

## Unknown

### BUG-50 — The game's guide-bird code throws after a second save load
Game code: `TotS.Navigation.NavigationBird.Initialise` (`NavigationBird.cs:81`), reached from `NavigationIndicator.TurnOn` through a `GeneralPool` · Observed in game on 2026-11-15 (`TEST-RUNS.md`); cause not established

`Animator.SetInteger` throws `NullReferenceException` on a bird taken from the pool, 19 times with the same stack. What is known:

- It appeared only after the second save load of a session (load, quit to the main menu, load again). The first load of the same session logged no errors.
- It started before the bot's hobbit existed, so the remote hobbit is not what triggers it.
- The exception is thrown inside `Animator.SetInteger`, not at the call, which is what Unity does when the `Animator` has been destroyed. That fits pooled birds outliving the world they were made in.

- Seen again on 2026-11-19 (G-08) on instance B's second world load of a session, a forced join from inside a world (`multiplayer_join {force: true}`, the host's world replacing B's): `NullReferenceException` in `NavigationBird.TooFarAwayForFlyIn` (from `TryTurnOn`), and, while the old world unloaded, one in `PinnedTaskTrackerUI.UpdateTrackedVisuals` (from `NPCManager.OnDisable` releasing its NPCs). B's first join of each run logged neither.
- Seen again on 2026-11-19 (G-11), the same kind of forced join on B: 963 `NullReferenceException`s from game code while B's old world was replaced, all before B was synced: `NPCDialogue.IsInDialogue` from `NPCMovement.LateUpdate` 896 times, `Transform.set_position` from `MysteryFishable.MatchFishingTargetToMysteryFish` 26, `MapLocationRequester.Run` 11, `ChickenAvoidanceState.ChickenAvoidance` 8, and a few from `SimpleOperatable`, `BuySellActivator.DeactivateShop`, `GrowthMedium.get_Medium`, `FootStepEffect`. They stopped before the new world finished loading. B's joins from the main menu in the same session logged none. So it is the in-place world swap (objects of the old world still updating after what they point at is gone), not the area claims, which start only once synced.

- Seen again on 2026-11-19 (G-22) on B's **first** world load of a process (a join from the main menu after a restart): one `NullReferenceException` in `NodeNavigationStatus.get_TurnDirection` from `NavigationBird.ChangeStatus`, about 15 minutes into the session as B walked to the bed. So it is not only a second load.
- Seen again in the user's trial on 2026-11-22 on B (the client), the same `NodeNavigationStatus.get_TurnDirection` from `NavigationBird.ChangeStatus` (B's log line 24135), once.

Not known: whether the game does this without the mod. The second load also differed in having `Spawn Test Bot` on, and other content mods were installed.

**To settle it:** start the game fresh and load once with the bot on. No errors means it is the reload; then repeat the load / quit / load sequence with `Multiplayer` / `Active` off to see whether the game does it alone.
