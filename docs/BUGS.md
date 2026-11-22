# Bugs

The 41 defects from the original code review (BUG-01 to BUG-41) were fixed on branch `fix/bugs`, one commit each (`git log --grep "Fix BUG-"`). **The fixes compile, and only the paths listed in `TEST-RUNS.md` have been seen working in the game** (first run 2026-11-15: hosting, a bot joining, a remote hobbit, the host's half of the world sync). Treat every other fix as unverified until it has been seen working.

The entries below were found while making those fixes and are still open. Like the originals they come from reading the code: "Confirmed" means the defect is evident from the code alone; "Verified against game code" means it was checked against the decompiled game source in `Decompiled/Assembly-CSharp/`.

Bugs fixed since are removed from this page; the backlog task that fixed each one says what was seen in the game (BUG-42: G-01, BUG-43: G-02, BUG-46, 51, 52, 53 and 56: G-04, BUG-57: G-06, BUG-54: G-07, BUG-44: G-08, BUG-58 and 59: G-06's follow-up, BUG-60: G-08, BUG-61: G-19, BUG-62: G-20, BUG-48, 55 and 64: G-21, BUG-65: G-22, BUG-63: A-04, BUG-69: A-05). BUG-73: a lag spike of about 55 ms once a second in both windows of a two-player session (the user's manual trial, 2026-11-22; first estimated at 2-3 s): with the display on, `multiplayer_perf` found a 70-75 ms frame every 1.01 s on both games, gone as soon as the client left the room, and a probe of every update (`multiplayer_test_perf_probe`, new) put it in the game's `ScriptsUpdater` → `PlatformManager.ScriptUpdate` → `FishPerformanceManager.ManualUpdate`, where this mod's prefix (A-07) lists the hobbits near each fishing location and refreshed its list of remote hobbits with `FindObjectsOfType<RemotePlayer>()` once a second, about 55 ms in the game's scenes; it now reads `RemotePlayer.All`, the list the remote hobbits keep themselves, and so does the backpack screen's "Give to" check (`GiftHandler.NearestPlayer`, at every selection). Seen fixed: no long frame in 20 s on either game, 59 fps, at most 31 ms (`TEST-RUNS.md` 2026-11-22, BUG-73). Not periodic but the same cost (about 55 ms at the moment it runs): the prompt refreshes when a kitchen's or a villager's holder changes (`CookingHandler.RefreshPrompts`, `NpcBells.RefreshTips`), the shop and bell look-ups (`NpcShops.Find`, `BellOf`) and the styling, night and shop-screen look-ups. BUG-74: the host now and then refused a client's fishing request at a location it had loaded but switched off (no hobbit near it on the host's side); a request now switches such a location on for 15 s, and a remote hobbit keeps a location on from 65 m (seen fixed: at B's joins, and with B claiming shadows at Cotton Farm Pond and the lake at Noakes' Jetty, 79-122 m from the host, with no refusal; the 65 m margin alone is not enough, 7 switch-ons for B's state requests, `TEST-RUNS.md` 2026-11-22, BUG-73). BUG-75: a kitchen or villager the host was using while alone in the room (started alone, or kept while the last client left, when the tables of holds are emptied) was granted to a player who joined (the 2026-11-22 soak: two cooks at one kitchen, two players driving Rosie Cotton); when the world becomes shared again the host now holds its kitchen (`CookingHandler.HoldOwnKitchen`) and its villagers in dialogue (`NpcSync.Tick`, `NpcTalkHandler.BeginTalk`) before a joiner can ask (seen fixed, `TEST-RUNS.md` 2026-11-22, BUG-75; a decorate-mode hand needs no change: the host decides every take against its live storage, which the item in hand has left). BUG-72: a client's screen stayed black after it rang a shop counter's service bell (the user's manual run, `TEST-RUNS.md` 2026-11-21): the bell adds a calendar event to its shopkeeper's schedule and fades the screen out at the ring, then waits for that event to bring the villager to the counter; on a client the villager was the host's puppet (A-02), which runs nothing, so the wait never ended, and the bell's availability check threw `NullReferenceException` on the puppet's missing scenario. A ring is now a talk the host decides (one talker per villager, refused at once with the failed sound and no fade), the ringing game drives the villager from the ring to the end of its dialogue, a ring with no dialogue 20 s later is given up with the screen shown again, and a puppet keeps its driver's shop, so a client's bell is its shopkeeper's Talk and a client's talk to a shopkeeper offers the shop again (`17-npcs.md`, Shop counters and service bells; seen fixed, `TEST-RUNS.md` 2026-11-21, BUG-72). BUG-71: changing a look in game turned hobbits into the default hobbit (the user's manual run, `TEST-RUNS.md` 2026-11-21). Three causes, seen in the game: the host's own hobbit was never dressed from its save (the game's post-read, which dresses it, ran before this mod made the hobbit; it wore the prefab's look, white hair and plain clothes, and the host's saves wrote that over the player's own), now the post-read runs again once the hobbit exists (`PlayerManager_Patches.ApplyRecordIfMissed`); the game's way of dressing a hobbit (colours, then body, then clothes) starts three UMA builds, the first two of UMA's default wardrobe (the colours load passes no load flags, which UMA takes as a full load of a recipe whose wardrobe is empty), which finish in no set order, so a hobbit could show the default hobbit while its avatar held the right look, now a dress builds once (`PlayerLook.ApplyTo`, and around the game's own `UpdatePlayerFromSave`) and once UMA is idle builds again (`PlayerLook.SettleBuild`); and a joiner coming back to a world took its look from its own save, losing what it changed there, now it wears its record's (the host writes a record with the look its player sent, `DynamicCharacterArt_Patches`). The DNA fingerprint was the same because a hobbit's DNA recipe holds only the race's defaults: weight, gender and face are wardrobe recipes with override DNA (`10-remote-players.md`, Appearance; seen fixed, `TEST-RUNS.md` 2026-11-21, BUG-71). BUG-69: a joiner's wait for the host's world (`FrontEndMainMenuPage_Patches.WaitForHostWorld`) polled the game's save operation every 100 ms, which a load from received bytes holds for a frame or two only, so it could miss the load and, 120 s after the join, leave the room in the middle of play (seen at A-05's first night, `TEST-RUNS.md` 2026-11-21, mail); it now also ends when the join handshake reaches its world-loading phase. BUG-66 (the pantry stopped opening in G-22's world) was not a defect of this mod or the game but of the test harness's approach, fixed in TOTS_MCP (backlog 4.10, `TEST-RUNS.md` 2026-11-21). BUG-67 ("Multiple detector entries attempted" from area triggers) is the game's own, seen with the multiplayer off: a trigger area detector in the home's interior (`HouseInterior/Areas/LocationArea/Colliders/room/sphere`, the location music and audio occlusion areas) has two overlapping trigger boxes, the game counts an entry per box, and a hobbit stepping into the second while in the first throws (`TEST-RUNS.md` 2026-11-21, BUG-67). BUG-68 (`Animator.GotoState: State could not be found` and `Invalid Layer Index '-1'` at every cast) is the game's own, seen on the fisher's own game: as a cast lands (WaitingForBite) `FishingController.StartIdlePullSpectrum` cross-fades the hobbit to "Fishing Action.FishingIdle", a state its animator does not have; the fishing poses carry on through the controller's triggers, so it is harmless. A remote hobbit no longer repeats it: A-07 plays only the cross-fades its animator has (`RemoteHobbitAnimation.CrossFadesSkipped`, `TEST-RUNS.md` 2026-11-21, fishing). The next new bug is BUG-76.

Paths are relative to the repo root. `Example/…` means `TOTS_Multiplayer/Example/…`.

## Summary

| ID | Severity | Area | One-line |
|---|---|---|---|
| BUG-45 | Low | Config | `Multiplayer / Active = false` leaves the save patches on |
| BUG-49 | Low (latent) | Bots | A bot acting as host would send a save with its file header |
| BUG-50 | Unknown | Game / world load | The game's guide-bird code throws after a second save load; cause not established |
| BUG-70 | Low | Areas / forage | A client that reloads an area from the host's copy can leave a forageable hidden that the host shows |

---

## High

None open.

---

## Medium

None open.

---

---

## Low

### BUG-45 — `Multiplayer / Active = false` leaves the save patches on
`Patches/PlayerManager_Patches.cs`, `Patches/InventoryManager_Patches.cs` · Confirmed. The switch turns off the Photon connection, the Multiplayer button and hosting on load, but the transpiler on `PlayerManager.ReadSaveGame` and the extra save system still run, so the mod still takes part in every load and save. **Fix:** return the instructions unchanged from the transpiler, and skip `NetworkPlayerSaveDataManager.Register`, when the switch is off.

### BUG-49 — A bot acting as host would send a save with its file header
`Bot/SimulatedSaveGameManagerService.cs` (`SnapshotWorld`) · Confirmed, latent. It sends the newest save file from disk as is, including the header that `SyncFile` neither writes nor skips, so a client could not read it. Bots only join rooms today.

### BUG-70 — A client that reloads an area from the host's copy can leave a forageable hidden that the host shows
`TOTS_Multiplayer/AreaState.cs` (`ApplyItemRecords`), `Example/Services/AreaStateService.cs` · Observed in game on 2026-11-21 (G-23, `TEST-RUNS.md`); cause not established

After G-23's fourth night (B warped from the orchard into the home, so it loaded World_3_1 and World_3_2 from the host's live copy mid-night), `multiplayer_forage` differed in those two areas, in one spawner each, both `Forageable_Butterfly_Cups` (World_3_1 static 247, item 1127; World_3_2 static 408): the same item ID on both games, shown and harvestable on A (the host, the areas' authority), in the Null context (not shown, so not pickable) on B. Every other spawner of the four areas both had loaded matched, item by item. It is not the night: B warped away and back by day, reloading both areas from the host's copy, and they still differed. After nights 1-3 (B in those areas at the date change, or loading them by the pass-out's wake-up teleport) they matched.

A lead, not checked: `AreaState.ApplyItemRecords` updates an item this game already has only by `ReadAspects` (its context is left as it is), and the area's own streamed data may not put a forageable back into the world when the item exists; B had item 1127 from before it last unloaded the area. Why only Butterfly Cups (each spawner holds one) is not known.

**To settle it:** with B away from the home, compare `multiplayer_forage {scene: World_3_1}` on both games, warp B into the home by day, compare again; then the same with B new to the area (a fresh join). Log the item's context on B before and after `ApplyItemRecords` and after the scene's `LoadEnd`.

**Not reproduced 2026-11-22 (`TEST-RUNS.md`, BUG-73):** B ran from the home to Cotton Farm Pond and the lake (World_3_1 and World_2_1 unloaded on B), was warped back into the home by day, and World_3_1 matched (fingerprint, and every spawner's shown count, `initialCount`, `lastRefreshDay` and `daysToRefresh`); spawner 247's Butterfly Cups (item 1127) was hidden on both, emptied by a `RemoveAll` (`initialCount` -1). What the code shows:
- An item's context (shown or not) is not in its record: the game makes it from the scene's buffer as the scene loads (`DeferredItemReadData` switches each dynamic item into its context), so the lead above (`ApplyItemRecords` reads only aspects) matters only if the host's buffer does not list the item as shown.
- A replica runs the game's own refresh as a spawner's scene loads (`ItemSpawner_Patches` lets `LoadEnded`'s season call through: `TryRefresh` with this game's season and date, `RemoveAll` when out of season, a refresh when due), unannounced and never reconciled with the authority. A client loading an area mid-night, before its clock has the host's new date or season (G-19), can decide differently from the authority.
- Some spawners are switched on and off by the game's conditional actions (`EnableForageableSpawnerAction` → `SetSpawnedItemsEnabled`: off is a `RemoveAll` that hides the items, on is a `TryRefresh` that shows nothing until the spawner is due). It runs on every game by its own conditions, outside the date and season refresh this mod routes through the authority, and would leave the same item hidden on one game only. The host announced 215 forage refreshes by day in under 20 minutes of play with nobody foraging (`refreshes.announcedAsAuthority`): what sends them by day is not known and may be these switches.
Next try: a night that crosses a season with B warped into the home mid-night, and logging `SetSpawnedItemsEnabled` and the load-time `TryRefresh` per spawner on both games.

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
